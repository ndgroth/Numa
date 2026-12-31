using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Source profiles and unselected photographs belong to the editorial snapshot.
// Only an approved appearance used by a reader-facing role enters assets.
public sealed partial class CastPackage
{
    public const long MaximumUploadBytes = 128L * 1024 * 1024;
    internal const int MaximumAliases = 32;
    private const int MaximumProfileBytes = 128 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
    };
    private sealed record Manifest(int Version, List<Entry> Characters);
    private sealed record Entry(string Profile, string[]? Aliases = null, Portrait[]? Portraits = null,
        string? Introduction = null, Dictionary<string, int[]>? ViewpointNamesByChapter = null,
        ProfileOrigin? Origin = null);
    private sealed record Portrait(string File, int FromChapter = 1, int ToChapter = int.MaxValue);
    private sealed record Person(string Name, Entry Entry, string Text, Portrait[] Portraits);
    private readonly Dictionary<string, Person> names = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Name, int Chapter), Person> localNames = [];
    private readonly Dictionary<string, byte[]> files = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Person> people = [];

    private CastPackage() { }

    internal sealed record RevisionProfile(string Name, string[] Names, string Digest, string? PortraitDigest, int[] CitedChapters);

    internal IReadOnlyDictionary<string, RevisionProfile> RevisionProfiles() => people.ToDictionary(p => StudioSource.Key(p.Name), p =>
    {
        var aliases = (p.Entry.Aliases ?? []).Order(StringComparer.Ordinal).ToArray();
        var scoped = (p.Entry.ViewpointNamesByChapter ?? []).OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new { pair.Key, Chapters = pair.Value.Order().ToArray() }).ToArray();
        // A shared register hash changes for every member when one person changes.
        // Compare only that person's evidence and resolved targets.
        var records = relationships.ForActor(ActorId(p)).ToArray();
        return new RevisionProfile(p.Name, aliases.Prepend(p.Name).Concat(scoped.Select(pair => pair.Key)).ToArray(),
            ManuscriptCast.Hash(new { Text = p.Text.ReplaceLineEndings("\n"), aliases, scoped, p.Entry.Introduction,
                Actor = ActorId(p), Identity = p.Entry.Origin?.Identity, Psychology = p.Entry.Origin?.Psychology,
                relationships = records.Select(r => r with { RegisterSha256 = null, RegisterPath = null, SourcePath = "", SourceSha256 = "" }) }),
            p.Portraits.Length == 0 ? null : ManuscriptCast.Hash(p.Portraits.Select(portrait => new
            {
                portrait.FromChapter, portrait.ToChapter, Content = Convert.ToHexString(SHA256.HashData(files[portrait.File]))
            }).ToArray()), records.SelectMany(r => r.CitedChapters).Distinct().Order().ToArray());
    }, StringComparer.Ordinal);

    internal static async Task<string> StageAsync(IFormFile upload, string directory, CancellationToken token)
    {
        if (upload.Length is <= 0 or > MaximumUploadBytes ||
            !Path.GetExtension(upload.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a cast ZIP up to 128 MiB.");
        var file = Path.Combine(directory, PersonalUploadInput.CastPackage);
        await using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            await upload.CopyToAsync(stream, token);
        return await ValidateAndIndexAsync(file, token);
    }

    internal static async Task<string> UpdateAsync(string previousPath, string previousDigest, string updatePath,
        string updateDigest, CancellationToken token)
    {
        var previous = await LoadAsync(previousPath, previousDigest, token);
        var update = await LoadAsync(updatePath, updateDigest, token);
        var prior = previous.people.ToDictionary(person => StudioSource.Key(person.Name), StringComparer.Ordinal);
        var incoming = update.people.ToDictionary(person => StudioSource.Key(person.Name), StringComparer.Ordinal);
        var staging = updatePath + ".merged";
        try
        {
            using (var zip = ZipFile.Open(staging, ZipArchiveMode.Create))
            {
                var entries = new List<Entry>();
                foreach (var id in prior.Keys.Union(incoming.Keys).Order(StringComparer.Ordinal))
                {
                    token.ThrowIfCancellationRequested();
                    var old = prior.GetValueOrDefault(id);
                    var patch = incoming.GetValueOrDefault(id);
                    var person = patch ?? old!;
                    var useNewPortraits = patch is not null && (patch.Entry.Portraits is not null || patch.Portraits.Length > 0);
                    var portraitOwner = useNewPortraits || old is null ? update : previous;
                    var appearances = useNewPortraits || old is null ? person.Portraits : old.Portraits;
                    var folder = $"character-{entries.Count + 1:D3}/";
                    var profile = folder + "profile.md";
                    await WriteAsync(profile, (patch is null ? previous : update).files[person.Entry.Profile]);
                    var portraits = new List<Portrait>();
                    var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var portrait in appearances)
                    {
                        if (!names.TryGetValue(portrait.File, out var file))
                        {
                            file = folder + $"portrait-{names.Count + 1:D2}" + Path.GetExtension(portrait.File).ToLowerInvariant();
                            await WriteAsync(file, portraitOwner.files[portrait.File]);
                            names.Add(portrait.File, file);
                        }
                        portraits.Add(portrait with { File = file });
                    }
                    // A replacement Markdown profile supersedes the earlier register.
                    // Keep the actor ID and source path independent of ZIP renumbering.
                    var origin = person.Entry.Origin ?? new ProfileOrigin(ActorId(old ?? person), person.Entry.Profile, null, null, [])
                    {
                        Identity = old?.Entry.Origin?.Identity
                    };
                    entries.Add(new(profile, person.Entry.Aliases ?? old?.Entry.Aliases, portraits.ToArray(),
                        person.Entry.Introduction ?? old?.Entry.Introduction, person.Entry.ViewpointNamesByChapter ?? old?.Entry.ViewpointNamesByChapter, origin));
                }
                await WriteAsync("cast.json", JsonSerializer.SerializeToUtf8Bytes(new Manifest(2, entries), Json));

                async Task WriteAsync(string name, byte[] bytes)
                {
                    await using var target = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                    await target.WriteAsync(bytes, token);
                }
            }
            var digest = await ValidateAndIndexAsync(staging, token);
            File.Move(staging, updatePath, overwrite: true);
            return digest;
        }
        finally { File.Delete(staging); }
    }

    internal static async Task<string> ValidateAndIndexAsync(string file, CancellationToken token)
    {
        string digest;
        await using (var saved = File.OpenRead(file))
            digest = Convert.ToHexString(await SHA256.HashDataAsync(saved, token));
        var package = await LoadAsync(file, digest, token);
        await package.WriteRelationshipsAsync(Path.GetDirectoryName(file)!, token);
        return digest;
    }

    public static async Task<CastPackage> LoadAsync(string path, string expectedDigest, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        return await LoadAsync(stream,expectedDigest,token);
    }

    internal static async Task<CastPackage> LoadAsync(Stream stream,string expectedDigest,CancellationToken token)
    {
        stream.Position=0;
        if (stream.Length is <= 0 or > MaximumUploadBytes ||
            !Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).Equals(expectedDigest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The cast archive has changed since import.");
        stream.Position = 0;
        var package = new CastPackage();
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read,leaveOpen:true);
        if (zip.Entries.Count > 4096) throw new InvalidDataException("Too many cast archive entries.");
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var name = entry.FullName;
            if (entry.Name.Length == 0 && entry.Length == 0) continue;
            if (name.Length > 240 || name.Contains('\\') || name.Contains(':') || name.Any(char.IsControl) ||
                name.Split('/').Any(segment => segment is "" or "." or "..") ||
                entry.Length is < 0 or > 8 * 1024 * 1024 || (total += entry.Length) > MaximumUploadBytes)
                throw new InvalidDataException("Invalid cast file path or archive size.");
            var image = Path.GetExtension(name).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png";
            if (!image && name != "cast.json" && !name.EndsWith("/profile.md", StringComparison.OrdinalIgnoreCase))
                continue;
            if (entry.Length == 0 || !image && entry.Length > (name == "cast.json" ? 1024*1024 : MaximumProfileBytes))
                throw new InvalidDataException($"Invalid cast file size for {name}.");
            var bytes = new byte[checked((int)entry.Length)];
            if (!package.files.TryAdd(name, bytes)) throw new InvalidDataException($"Duplicate cast file {name}.");
            await using var input = entry.Open();
            await input.ReadExactlyAsync(bytes, token);
            if (input.ReadByte() != -1) throw new InvalidDataException($"Incorrect length for {name}.");
            if (image) OpenRouterImages.ValidateReference(bytes,
                name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
        }
        try { package.Index(); package.IndexRelationships(token); }
        catch (JsonException ex) { throw new InvalidDataException("Check the version 1 or 2 cast.json manifest.", ex); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("Save character profiles as UTF-8.", ex); }
        return package;
    }

    private void Index()
    {
        var manifest = files.TryGetValue("cast.json", out var json)
            ? JsonSerializer.Deserialize<Manifest>(json, Json) : new Manifest(1, []);
        if (manifest is not { Version: 1 or 2, Characters.Count: <= 512 })
            throw new InvalidDataException("Use cast manifest version 1 or 2 with up to 512 characters.");
        var options = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in manifest.Characters)
            if (entry is null || manifest.Version == 1 && entry.Origin != null ||
                !entry.Profile.EndsWith("/profile.md", StringComparison.OrdinalIgnoreCase) ||
                !files.ContainsKey(entry.Profile) || !options.TryAdd(entry.Profile, entry))
                throw new InvalidDataException("Each cast manifest entry must identify a distinct profile.md.");
        foreach (var path in files.Keys.Where(k => k.EndsWith("/profile.md", StringComparison.OrdinalIgnoreCase)))
        {
            var entry = options.GetValueOrDefault(path) ?? new Entry(path);
            var text = Utf8.GetString(files[path]).TrimStart('\uFEFF');
            var heading = text.Split('\n', 2)[0].Trim();
            if (!heading.StartsWith("# ", StringComparison.Ordinal) || text.Contains('\0') ||
                entry.Aliases is { Length: > MaximumAliases } || entry.Introduction is not null && !StudioSource.Short(entry.Introduction, 600))
                throw new InvalidDataException($"Start {path} with # Character name and supply short aliases and introduction.");
            var name = heading[2..].Trim();
            var prefix = path[..(path.LastIndexOf('/') + 1)];
            var defaults = new[] { "headshot.jpg", "casting-headshot.jpg", "mugshot.jpg", "portrait.jpg", "headshot.png", "portrait.png" };
            var portrait = defaults.Select(file => prefix + file).FirstOrDefault(files.ContainsKey);
            var appearances = entry.Portraits ?? (portrait == null ? [] : [new(portrait)]);
            if (appearances.Length > 64 || appearances.Any(p => p == null || p.FromChapter < 1 || p.FromChapter > p.ToChapter ||
                !files.ContainsKey(p.File) || !p.File.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(p.File).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png")))
                throw new InvalidDataException($"Check the portrait files and chapter ranges for {name}.");
            var ordered = appearances.OrderBy(p => p.FromChapter).ToArray();
            if (ordered.Zip(ordered.Skip(1)).Any(pair => pair.First.ToChapter >= pair.Second.FromChapter))
                throw new InvalidDataException($"Overlapping portrait ranges for {name}.");
            var person = new Person(name, entry, text, ordered);
            foreach (var alias in (entry.Aliases ?? []).Prepend(name))
            {
                if (!StudioSource.Short(alias, 120) || alias.Any(char.IsControl) || StudioSource.Key(alias).Length == 0 ||
                    !names.TryAdd(StudioSource.Key(alias), person))
                    throw new InvalidDataException($"Each name and alias must identify a single cast member. Check {name}.");
            }
            people.Add(person);
        }
        if (people.Count is 0 or > 512) throw new InvalidDataException("Supply 1 to 512 character folders with profile.md.");
        foreach (var person in people)
        foreach (var (label, chapters) in person.Entry.ViewpointNamesByChapter ?? [])
        {
            var key = StudioSource.Key(label);
            if (!StudioSource.Short(label, 120) || key.Length == 0 || names.ContainsKey(key) ||
                chapters is not { Length: > 0 and <= 5000 } ||
                chapters.Any(n => n is < 1 or > 5000 || !localNames.TryAdd((key, n), person)))
                throw new InvalidDataException($"Each chapter-specific viewpoint must be unambiguous. Check {label}.");
        }
    }

    internal void WriteIdentities(string directory, ImportedBook source, CancellationToken token)
    {
        // A profile alone cannot create a playable character. Link a name to its actual source words.
        var evidence = new Dictionary<Person, StudioEvidence>();
        var pattern = new Regex(@"(?<![\p{L}\p{M}\p{Nd}])(?:" +
            string.Join("|", names.Keys.OrderByDescending(n => n.Length).Select(Regex.Escape)) +
            @")(?![\p{L}\p{M}\p{Nd}])", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        foreach (var paragraph in source.Chapters.SelectMany(c => c.Paragraphs))
        {
            token.ThrowIfCancellationRequested();
            foreach (Match match in pattern.Matches(StudioSource.Key(paragraph.Text)))
            {
                var person = names[match.Value];
                if (evidence.ContainsKey(person)) continue;
                foreach (var alias in (person.Entry.Aliases ?? []).Prepend(person.Name))
                {
                    if (StudioSource.Key(alias) != match.Value) continue;
                    var start = paragraph.Text.IndexOf(alias, StringComparison.OrdinalIgnoreCase);
                    if (start >= 0) evidence.TryAdd(person, new(paragraph.Id, paragraph.Text.Substring(start, alias.Length)));
                }
            }
        }
        var register = new SourceCastRegister(source.Sha256, evidence.Select(pair =>
            new SourceCastIdentity(pair.Key.Name, [..pair.Key.Entry.Aliases ?? []], [pair.Value])).ToList());
        var path = Path.Combine(directory, "cast-identities.json");
        var temp = path + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(register, Json));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    internal CastIdentityReview ReviewIdentities(StudioDraft draft) =>
        ReviewIdentities(draft.Cast.Select(p => new Numa.Core.StoryCharacter
            { Id = p.Id, Name = p.Name, Aliases = p.Aliases }));

    public StudioDraft BindProfiles(StudioDraft draft)
    {
        return draft with { CastIdentities = ReviewIdentities(draft),
            ApprovedResponses = draft.ApprovedResponses.Where(a => RelationshipAt(a.ActorId, a.SubjectId, a.Effect.Chapter)
                is { } record && a.EvidenceHash == ResponseReview.Hash(record)).ToArray(),
            Cast = draft.Cast.Select(person =>
        {
            if (person.Id == FullBookCompiler.BaselineId || !names.TryGetValue(StudioSource.Key(person.Name), out var profile))
                return person;
            var motivation = Regex.Match(profile.Text, @"(?im)^## (?:motivat[^\r\n]*|what [^\r\n]* wants[^\r\n]*)\r?\n\s*([^\r\n]+)");
            var profileText = profile.Text.Trim();
            if (profileText.Length > 1800)
                profileText = profileText[..(char.IsHighSurrogate(profileText[1799]) ? 1799 : 1800)];
            return person with
            {
                PrivateProfile = profileText.Contains('\n') ? profileText : person.PrivateProfile,
                Motivation = motivation.Success && motivation.Groups[1].Length <= 700 ? motivation.Groups[1].Value : person.Motivation,
                PublicDescription = profile.Entry.Introduction ?? person.PublicDescription,
                IntroductionReviewed = profile.Entry.Introduction != null || person.IntroductionReviewed
            };
        }).ToList() };
    }


    public async Task ApplyAsync(string directory, CancellationToken token)
    {
        var path = Path.Combine(directory, "book.json");
        var book = JsonNode.Parse(await File.ReadAllTextAsync(path, token))!.AsObject();
        var roles = new Dictionary<string, Person>(StringComparer.Ordinal);
        var roleNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var linked = people.ToDictionary(p => p, _ => new HashSet<string>(StringComparer.Ordinal));
        var assets = Directory.CreateDirectory(Path.Combine(directory, "assets")).FullName;
        var editorial = Directory.CreateDirectory(Path.Combine(directory, "authoring", "cast")).FullName;
        var stored = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (original, bytes) in files)
        {
            if (original == "cast.json") continue;
            var filename = "cast-" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + Path.GetExtension(original).ToLowerInvariant();
            stored[original] = filename;
            await File.WriteAllBytesAsync(Path.Combine(editorial, filename), bytes, token);
        }

        var publicImages = new HashSet<string>(StringComparer.Ordinal);
        void Assign(JsonNode target, string property, Person person, int chapter)
        {
            var portrait = person.Portraits.SingleOrDefault(p => p.FromChapter <= chapter && chapter <= p.ToChapter);
            if (portrait == null) return;
            var file = stored[portrait.File];
            target[property] = file;
            publicImages.Add(file);
        }

        foreach (var actor in book["characters"]!.AsArray().OfType<JsonObject>())
        {
            var id = actor["id"]!.GetValue<string>();
            if (id == FullBookCompiler.BaselineId) continue;
            roleNames[id] = StudioSource.Key(actor["name"]!.GetValue<string>());
            if (!names.TryGetValue(roleNames[id], out var person)) continue;
            roles.Add(id, person);
            linked[person].Add(id);
            if (person.Portraits is [{ FromChapter: 1, ToChapter: int.MaxValue }])
                Assign(actor, "portrait", person, 1);
            else if (person.Portraits.Length > 0) actor.Remove("portrait");
            if (person.Entry.Introduction != null) actor["publicDescription"] = person.Entry.Introduction;
        }
        foreach (var scene in book["scenes"]!.AsArray().OfType<JsonObject>())
        {
            token.ThrowIfCancellationRequested();
            if (scene["historyScope"] != null) continue;
            var chapter = scene["chapter"]!.GetValue<int>();
            var id = scene["viewpointId"]?.ToString() ?? "";
            if (roles.TryGetValue(id, out var viewpoint) ||
                roleNames.TryGetValue(id, out var roleName) && localNames.TryGetValue((roleName, chapter), out viewpoint))
            {
                linked[viewpoint].Add(id);
                Assign(scene, "viewpointPortrait", viewpoint, chapter);
            }
            foreach (var member in (scene["people"]?.AsArray() ?? []).Concat(scene["speakers"]?.AsArray() ?? []).OfType<JsonObject>())
            {
                if (member["masked"]?.GetValue<bool>() == true || !roles.TryGetValue(member["id"]!.ToString(), out var person))
                    continue;
                if (member["name"]?.ToString() is { Length: > 0 } label &&
                    names.GetValueOrDefault(StudioSource.Key(label)) != person) continue;
                Assign(member, "portrait", person, chapter);
            }
        }
        foreach (var file in publicImages)
            File.Copy(Path.Combine(editorial, file), Path.Combine(assets, file), overwrite: true);
        var index = new
        {
            version = 1, files = stored,
            characters = people.Select(person => new
            {
                person.Name, person.Entry.Profile, person.Entry.Aliases, person.Entry.Introduction, person.Portraits,
                person.Entry.ViewpointNamesByChapter, roles = linked[person].ToArray()
            })
        };
        await File.WriteAllBytesAsync(Path.Combine(directory, "authoring", "cast.json"),
            JsonSerializer.SerializeToUtf8Bytes(index, StudioWorkspace.Json), token);
        await WriteRelationshipsAsync(Path.Combine(directory, "authoring"), token);
        await WriteIdentityReviewAsync(Path.Combine(directory, "authoring"), book, token);
        await File.WriteAllTextAsync(path, book.ToJsonString(StudioWorkspace.Json), token);
    }
}
