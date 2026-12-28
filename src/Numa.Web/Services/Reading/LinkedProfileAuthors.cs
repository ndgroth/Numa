using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Web.Services;

// A configured production file is the only author source for that title.
// Never fall back to a second copy if the project is missing or out of date.
internal sealed class LinkedProfileAuthors(IProfileAuthorStore fallback, IConfiguration config,
    IWebHostEnvironment host) : IProfileAuthorStore, IProfileEstimateStore, IProfileDiscoveryStore
{
    private const int MaxBytes = 96 * 1024 * 1024;
    private const int MaxBatches = 16_384;
    private const int MaxWrite = 512;
    private sealed record Source(int Version, string BookId, string Edition, string Digest,
        long Revision, ProfilePoint[] Points, Approval[]? Approved = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        ApprovedTrait[]? Discoveries = null);

    // The analysis version is provenance. Changing models cannot unapprove
    // an existing assessment or replace the first decision for the same scope.
    private sealed record Approval(string Version, string ActorId, string? TargetId, int Chapter, ProfilePoint[] Points)
    {
        internal ProfileEstimateBatch Batch() => new(ActorId, TargetId, Chapter, Array.AsReadOnly(Points));
    }

    // Keep at most one validated linked source. Readers share immutable
    // projections until an atomic replacement or permission change.
    private readonly record struct Stamp(string Path, long Size, DateTime Created, DateTime Written, bool ReadOnly)
    {
        internal static Stamp Of(FileInfo file) =>
            new(file.FullName, file.Length, file.CreationTimeUtc, file.LastWriteTimeUtc, file.IsReadOnly);
    }

    private sealed class Snapshot(Stamp stamp, Source source)
    {
        internal Stamp Stamp { get; } = stamp;
        internal Source Document { get; } = source;
        internal ProfileAuthorSettings Author { get; } =
            new(stamp.ReadOnly ? -1 : source.Revision, Array.AsReadOnly(source.Points))
            { Discoveries = Array.AsReadOnly(source.Discoveries ?? []) };
        internal IReadOnlyList<ProfileEstimateBatch> Batches { get; } =
            Array.AsReadOnly((source.Approved ?? []).Select(a => a.Batch()).ToArray());
    }

    private readonly SemaphoreSlim reading = new(1, 1);
    private volatile Snapshot? cached;

    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true,
        AllowDuplicateProperties = false, MaxDepth = 8, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<ProfileDuration>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    private string? Configured(PublishedBook book) => config[$"Numa:Studio:ProfileSources:{book.Book.Id}"];
    internal bool IsLinked(PublishedBook book) => Configured(book) != null;

    internal async Task<byte[]?> ReadEvidenceAsync(PublishedBook book, string name, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (name is not ("numa-cast-identities.json" or "numa-encounters.json" or "numa-contact-limits.json"
            or Numa.BookStudio.ContinuationRegister.FileName or Numa.BookStudio.ConductEvidence.FileName) ||
            Configured(book) is not { } configured) return null;
        try
        {
            var folder = Path.GetDirectoryName(SourcePath(book, configured))!;
            var path = SourcePath(book, Path.Combine(folder, name));
            const int limit = 4 * 1024 * 1024;
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                16384, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (file.Length is <= 0 or > limit) return null;
            var data = new byte[(int)file.Length];
            await file.ReadExactlyAsync(data, token);
            return data;
        }
        catch (Exception ex) when (SourceError(ex)) { return null; }
    }

    private string SourcePath(PublishedBook book, string configured)
    {
        if (!(host.IsDevelopment() || host.IsEnvironment(HomeReader.EnvironmentName)) ||
            !book.DatabaseBacked || book.UploadStatus != null || string.IsNullOrWhiteSpace(configured))
            throw new InvalidDataException();
        var path = Path.GetFullPath(configured, host.ContentRootPath);
        var file = new FileInfo(NumaDataPaths.Workspace(host.ContentRootPath, "profiles", path, config));
        if (!file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase) ||
            file.Directory is not { Name: "continuity", Parent.Name: "world-details", Exists: true } ||
            file.Exists && (file.LinkTarget != null || file.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            throw new InvalidDataException();
        for (var directory = file.Directory; directory != null; directory = directory.Parent)
            if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                Path.TrimEndingDirectorySeparator(host.ContentRootPath).Equals(directory.FullName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
        return file.FullName;
    }

    private static bool SourceError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        InvalidDataException or JsonException or ArgumentException or NotSupportedException or InvalidOperationException;

    public async Task<ProfileAuthorSettings> LoadAuthorProfilesAsync(PublishedBook book, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Configured(book) is not { } configured) return await fallback.LoadAuthorProfilesAsync(book, token);
        try
        {
            var source = await ReadAsync(book, SourcePath(book, configured), token);
            var settings = source?.Author ?? new(0, []);
            return host.IsDevelopment() ? settings : settings with { Revision = -1 };
        }
        catch (Exception ex) when (SourceError(ex)) { return new(-1, []); }
    }

    public async Task<IReadOnlyList<ProfileEstimateBatch>> LoadEstimatesAsync(PublishedBook book, string version,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Configured(book) is not { } configured)
            return fallback is IProfileEstimateStore store ? await store.LoadEstimatesAsync(book, version, token) : [];
        try
        {
            var source = await ReadAsync(book, SourcePath(book, configured), token);
            return source?.Batches ?? [];
        }
        catch (Exception ex) when (SourceError(ex)) { return []; }
    }

    private static bool ValidVersion(string version) => !string.IsNullOrWhiteSpace(version) &&
        version.Length <= 128 && !version.Any(char.IsControl);

    private async Task<Snapshot?> ReadAsync(PublishedBook book, string path, CancellationToken token)
    {
        await reading.WaitAsync(token);
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            var stamp = Stamp.Of(file);
            if (cached is { } hit && hit.Stamp == stamp && hit.Document.BookId == book.Book.Id &&
                hit.Document.Edition == book.Book.Edition && hit.Document.Digest == book.Digest) return hit;
            var source = await ReadDocumentAsync(book, path, token);
            var snapshot = new Snapshot(stamp, source);
            file.Refresh();
            if (file.Exists && stamp == Stamp.Of(file)) cached = snapshot;
            return snapshot;
        }
        finally { reading.Release(); }
    }

    private static async Task<Source> ReadDocumentAsync(PublishedBook book, string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length is < 2 or > MaxBytes) throw new InvalidDataException();
        if (await JsonSerializer.DeserializeAsync<Source>(stream, Format, token) is not
            { Version: 1 or 2 or 3, Revision: >= 0 and < long.MaxValue } source ||
            source.Version < 3 && source.Discoveries != null ||
            source.Version == 3 && (source.Discoveries == null || source.Revision == 0) ||
            source.Version == 1 && (source.Revision == 0 || source.Approved != null) ||
            source.Revision == 0 && source.Points.Length != 0 || source.Approved is { Length: > MaxBatches } ||
            source.BookId != book.Book.Id || source.Edition != book.Book.Edition || source.Digest != book.Digest)
            throw new InvalidDataException();
        var validator = new ProfilePointValidator(book.Book);
        validator.ValidateAuthorPoints(source.Points);
        validator.ValidateDiscoveries(source.Discoveries ?? []);
        var seen = new HashSet<(string Actor, string? Target, int Chapter)>();
        foreach (var item in source.Approved ?? [])
        {
            token.ThrowIfCancellationRequested();
            if (item == null || !ValidVersion(item.Version) || !seen.Add((item.ActorId, item.TargetId, item.Chapter)))
                throw new InvalidDataException();
            validator.ValidateEstimates(item.Batch());
        }
        return source;
    }

    public async Task<ProfileAuthorSettings> SaveAuthorProfilesAsync(PublishedBook book, long expected,
        IReadOnlyList<ProfilePoint> points, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Configured(book) is not { } configured)
            return await fallback.SaveAuthorProfilesAsync(book, expected, points, token);
        if (expected is < 0 or >= long.MaxValue - 1 || points.Count > ProfilePointValidator.AuthorLimit)
            throw new InvalidOperationException("The linked author profile cannot accept these changes.");
        var snapshot = points.ToArray();
        new ProfilePointValidator(book.Book).ValidateAuthorPoints(snapshot);
        return await UpdateAsync<ProfileAuthorSettings>(book, configured, current =>
        {
            if (current.Revision != expected) throw new InvalidDataException();
            var updated = current with { Revision = expected + 1, Points = snapshot };
            return (updated, new ProfileAuthorSettings(updated.Revision, Array.AsReadOnly(snapshot))
                { Discoveries = Array.AsReadOnly(updated.Discoveries ?? []) });
        }, token);
    }

    public async Task<long> SaveDiscoveriesAsync(PublishedBook book, long expected,
        IReadOnlyList<ApprovedTrait> discoveries, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Configured(book) is not { } configured)
            return fallback is IProfileDiscoveryStore store
                ? await store.SaveDiscoveriesAsync(book, expected, discoveries, token)
                : throw new InvalidOperationException("This author store is read-only for discoveries.");
        if (expected is < 0 or >= long.MaxValue - 1)
            throw new InvalidOperationException("Reopen the author profile before making changes.");
        new ProfilePointValidator(book.Book).ValidateDiscoveries(discoveries);
        var snapshot = discoveries.Select(t => t with { Occurrences = Array.AsReadOnly(t.Occurrences.ToArray()) }).ToArray();
        return await UpdateAsync<long>(book, configured, current =>
        {
            if (current.Revision != expected) throw new InvalidDataException();
            return (current with { Version = 3, Revision = expected + 1, Discoveries = snapshot }, expected + 1);
        }, token);
    }

    public async Task<ProfileEstimateBatch> StoreEstimatesAsync(PublishedBook book, string version,
        ProfileEstimateBatch batch, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Configured(book) is not { } configured)
            return fallback is IProfileEstimateStore store ? await store.StoreEstimatesAsync(book, version, batch, token)
                : throw new InvalidOperationException("This edition has no profile assessment store.");
        var saved = await MergeAsync(book, configured, version, [batch], token);
        return saved.First.Batch();
    }

    internal async Task<int> StoreApprovedAsync(PublishedBook book, string version,
        IReadOnlyList<ProfileEstimateBatch> batches, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Configured(book) is not { } configured)
            throw new InvalidOperationException("Bulk approval requires a linked author source.");
        if (batches.Count == 0) return 0;
        return (await MergeAsync(book, configured, version, batches, token)).Added;
    }

    // A survey can add missing measurements and withdraw specific, reviewed
    // model errors. A concurrent change invalidates the entire withdrawal.
    internal async Task<int> StoreSurveyAsync(PublishedBook book, string version,
        IReadOnlyList<ProfileEstimateBatch> batches, CancellationToken token, IReadOnlySet<string>? withdrawn = null)
    {
        token.ThrowIfCancellationRequested();
        if (Configured(book) is not { } configured)
            throw new InvalidOperationException("A profile survey requires a linked author project.");
        if (batches.Count == 0) return 0;
        return (await MergeAsync(book, configured, version, batches, token, supplement: true, withdrawn)).Added;
    }

    private Task<(int Added, Approval First)> MergeAsync(PublishedBook book, string configured, string version,
        IReadOnlyList<ProfileEstimateBatch> batches, CancellationToken token, bool supplement = false,
        IReadOnlySet<string>? withdrawn = null)
    {
        if (!ValidVersion(version) || batches.Count > (supplement ? MaxBatches : MaxWrite))
            throw new InvalidDataException("Invalid profile analysis version or bulk size.");
        var validator = new ProfilePointValidator(book.Book);
        var incoming = new Approval[batches.Count];
        for (int i = 0; i < incoming.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var batch = batches[i];
            if (batch?.Points is not { Count: <= ProfilePointValidator.EstimateLimit })
                throw new InvalidDataException("Invalid profile analysis size.");
            incoming[i] = new(version, batch.ActorId, batch.TargetId, batch.Chapter, batch.Points.ToArray());
            validator.ValidateEstimates(incoming[i].Batch());
        }
        return UpdateAsync<(int, Approval)>(book, configured, current =>
        {
            var approved = current.Approved ?? [];
            static (string, string?, int) Key(Approval a) => (a.ActorId, a.TargetId, a.Chapter);
            var winners = approved.ToDictionary(Key);
            var changed = 0;
            if (withdrawn is { Count: > 0 })
            {
                var pending = new HashSet<string>(withdrawn);
                foreach (var existing in approved)
                {
                    var remaining = existing.Points.Where(p => p.Evidence?.StartsWith("Ollama estimate · ",
                        StringComparison.Ordinal) != true || !pending.Remove(ProfileSurvey.Fingerprint(p))).ToArray();
                    if (remaining.Length == existing.Points.Length) continue;
                    winners[Key(existing)] = existing with { Points = remaining };
                    changed++;
                }
                if (pending.Count != 0) throw new InvalidDataException("A reviewed estimate changed during the survey.");
            }
            foreach (var item in incoming)
            {
                var key = Key(item);
                if (winners.TryAdd(key, item)) { changed++; continue; }
                if (!supplement) continue;
                var prior = winners[key];
                var points = prior.Points.Concat(item.Points).DistinctBy(p => (p.Trait,p.Minute)).ToArray();
                if (points.Length == prior.Points.Length) continue;
                validator.ValidateEstimates(new(item.ActorId, item.TargetId, item.Chapter, points));
                winners[key] = prior with { Points = points };
                changed++;
            }
            if (winners.Count > MaxBatches) throw new InvalidDataException();
            var next = changed == 0 ? current : current with { Approved = winners.Values.ToArray() };
            return (next, (changed, winners[Key(incoming[0])]));
        }, token);
    }

    private async Task<T> UpdateAsync<T>(PublishedBook book, string configured, Func<Source, (Source Next, T Result)> change,
        CancellationToken token)
    {
        if (!host.IsDevelopment()) throw new InvalidOperationException("The linked profiles are read-only here.");
        try
        {
            string path = SourcePath(book, configured);
            // Merge against the latest source under the same cross-process
            // guard. Automated approvals leave the manual revision unchanged.
            await using var guard = await AcquireAsync(path + ".lock", token);
            var saved = await ReadAsync(book, path, token);
            var current = saved?.Document ?? new Source(2, book.Book.Id, book.Book.Edition, book.Digest, 0, [], []);
            if (saved?.Stamp.ReadOnly == true) throw new InvalidDataException();
            var (next, result) = change(current);
            if (ReferenceEquals(current, next)) return result;
            next = next with { Version = next.Discoveries == null ? 2 : 3, Approved = next.Approved ?? [] };
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await JsonSerializer.SerializeAsync(output, next, Format, token);
                    await output.FlushAsync(token);
                    if (output.Length > MaxBytes) throw new InvalidDataException();
                }
                // Distinguish same-size replacements on coarse file clocks.
                if (saved != null && File.GetLastWriteTimeUtc(temporary) == saved.Stamp.Written)
                    File.SetLastWriteTimeUtc(temporary, saved.Stamp.Written.AddSeconds(2));
                if (saved != null && Stamp.Of(new FileInfo(path)) != saved.Stamp) throw new InvalidDataException();
                token.ThrowIfCancellationRequested();
                File.Move(temporary, path, overwrite: saved != null);
                cached = new(Stamp.Of(new FileInfo(path)), next);
            }
            finally { File.Delete(temporary); }
            return result;
        }
        catch (Exception ex) when (SourceError(ex))
        {
            throw new InvalidOperationException("The linked author profile changed or is unavailable. Reopen it before saving.", ex);
        }
    }

    private static async Task<FileStream> AcquireAsync(string path, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try { return new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (IOException) when (attempt < 50) { await Task.Delay(40, token); }
        }
    }
}
