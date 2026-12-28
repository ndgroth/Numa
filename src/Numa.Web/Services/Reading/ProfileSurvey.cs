using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Web.Services;

// Local, edition-wide review. Input contains coordinates, never replacement
// prose. Rebuild each citation from the validated publication before merging.
internal static class ProfileSurvey
{
    private sealed record Journal(int Version, string BookId, string Edition, string Digest,
        string Model, Observation[] Points, Scope[]? Scopes = null, string[]? Withdrawn = null);
    private sealed record Scope(string Actor, string? Target, int Chapter);
    internal sealed record Observation(string Actor, string? Target, string Key, string Level, int Chapter,
        string Scene, int Start, int Length, string TextHash, bool Model);
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false, MaxDepth = 8, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static string Fingerprint(ProfilePoint point) => Convert.ToHexStringLower(SHA256.HashData(
        Encoding.UTF8.GetBytes(string.Join("\n", point.ActorId, point.TargetId, point.Trait,
            FormattableString.Invariant($"{point.Chapter}/{point.Minute}/{point.Value}"), point.Evidence))));

    internal static async Task RunAsync(PublishedBook published, ProfileEditions profiles, LinkedProfileAuthors source,
        string reportPath, string[] journals, CancellationToken token)
    {
        if (journals.Length > 16 || !reportPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
            File.Exists(reportPath))
            throw new InvalidOperationException("Choose a new JSON coverage report and at most 16 survey journals.");
        var editor = await profiles.OpenAsync(published, token);
        var cast = editor.Cast;
        if (cast.People.Count == 0 || !source.IsLinked(published) || editor.AuthorRevision < 0)
            throw new InvalidOperationException("A verified cast register and a matching linked profile project are required.");
        var lookup = cast.People.ToDictionary(p => p.ActorId);
        var book = editor.Edition.Book;
        var accepted = new Dictionary<(string Actor, string? Target, int Chapter, string Trait), ProfilePoint>();
        var scopes = new HashSet<(string ActorId, string? TargetId, int Chapter)>();
        var withdrawn = new HashSet<string>(StringComparer.Ordinal);
        var examined = 0;
        foreach (var path in journals)
        {
            await using var stream = File.OpenRead(path);
            if (stream.Length is < 2 or > 16_777_216 ||
                await JsonSerializer.DeserializeAsync<Journal>(stream, Strict, token) is not
                    { Version: 1, Points.Length: <= 32768, Model.Length: > 0 and <= 96 } journal ||
                journal.BookId != book.Id || journal.Edition != book.Edition || journal.Digest != published.Digest ||
                journal.Model.Any(char.IsControl))
                throw new InvalidDataException("This survey does not match the live edition.");
            if (journal.Withdrawn is { Length: > 32768 } || journal.Scopes is { Length: > 16384 })
                throw new InvalidDataException("Survey is too large.");
            foreach (var fact in journal.Withdrawn ?? [])
                if (fact is not { Length: 64 } || !fact.All(char.IsAsciiHexDigit) || !withdrawn.Add(fact))
                    throw new InvalidDataException("Invalid or repeated rating reference.");
            foreach (var scope in journal.Scopes ?? [])
            {
                var actor = lookup[scope.Actor].Id;
                var partner = scope.Target == null ? null : lookup[scope.Target].Id;
                if (actor == partner) throw new InvalidDataException("Cannot review a relationship with oneself.");
                scopes.Add((actor, partner, scope.Chapter));
            }
            foreach (var observation in journal.Points)
            {
                token.ThrowIfCancellationRequested();
                if (++examined > 65536) throw new InvalidDataException("Too many profile observations.");
                var p = Validate(book, lookup, observation, journal.Model);
                // Private edits never enter the survey. Keep explicit author
                // settings and observations already supported at this date.
                var key = (p.ActorId, p.TargetId, p.Trait);
                if (book.ProfileAuthors[key].Any(a => a.Chapter == p.Chapter && a.Minute == p.Minute) ||
                    book.ProfileBaseline[key].Any(a => a.SceneId == null && (a.Chapter == p.Chapter ||
                        a.Chapter < p.Chapter && a.ThroughChapter >= p.Chapter) &&
                        a.Evidence?.StartsWith("Ollama estimate · ", StringComparison.Ordinal) != true)) continue;
                accepted.TryAdd((p.ActorId, p.TargetId, p.Chapter, p.Trait), p);
            }
        }
        var points = accepted.Values.ToLookup(p => (p.ActorId, p.TargetId, p.Chapter));
        scopes.UnionWith(points.Select(g => g.Key));
        var batches = scopes.Select(g => new ProfileEstimateBatch(g.ActorId, g.TargetId, g.Chapter, points[g].ToArray())).ToArray();
        var changed = await source.StoreSurveyAsync(editor.Edition, "cast-survey-v1", batches, token, withdrawn);
        var verified = await profiles.OpenAsync(published, token);
        foreach (var p in accepted.Values)
            if (!verified.Edition.Book.ProfileBaseline[(p.ActorId, p.TargetId, p.Trait)]
                .Any(v => v.Chapter == p.Chapter && v.Minute == p.Minute))
                throw new InvalidDataException("A saved profile point did not reload.");
        await ReportAsync(verified, source, reportPath, token);
        Console.WriteLine($"Verified {examined} observations, updated {changed} scopes and reloaded {cast.People.Count} cast profiles.");
    }

    internal static ProfilePoint Validate(BookEdition book, IReadOnlyDictionary<string, ProfileCastPerson> people,
        Observation item, string model)
    {
        if (item == null || !people.TryGetValue(item.Actor, out var actor) || actor.Kind != "person" ||
            item.Target != null && (!people.ContainsKey(item.Target) || item.Target == item.Actor) ||
            ProfileCharacteristic.Find(item.Key) is not { } trait || trait.Key != item.Key ||
            trait.Directed != (item.Target != null) || item.Model && !OllamaProfileReader.Candidates(item.Target).Contains(item.Key) ||
            book.FindScene(item.Scene) is not { } scene || scene.Chapter != item.Chapter ||
            item.Start < 0 || item.Length is < 15 or > 450 || item.Start > scene.Passage.Length - item.Length)
            throw new InvalidDataException($"Invalid survey observation for {item?.Actor}, {item?.Key}, chapter {item?.Chapter}.");
        var quote = scene.Passage.Substring(item.Start, item.Length);
        if (string.IsNullOrWhiteSpace(quote) || item.TextHash != Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(quote))))
            throw new InvalidDataException($"A citation no longer matches chapter {scene.Chapter}.");
        var who = item.Target == null ? null : people[item.Target].Id;
        int value = item.Level switch
        {
            "low" => 15, "mild" => 35, "moderate" => 50, "strong" => 75, "extreme" => 90,
            _ => throw new InvalidDataException("Unknown evidence scale.")
        };
        var credit = item.Model ? $"Ollama estimate · {model}" : "Editorial interpretation · cast review";
        return new(actor.Id, who, item.Key, item.Chapter, 0, value, true,
            $"{credit} · {item.Level} · {quote}",
            scene.ViewpointId == FullBookCompiler.BaselineId ? null : scene.Id, item.Chapter);
    }

    private static async Task ReportAsync(ProfileEditions.Editor editor, LinkedProfileAuthors source, string path,
        CancellationToken token)
    {
        var cast = editor.Cast;
        var edition = editor.Edition;
        var book = edition.Book;
        var people = cast.People.ToDictionary(p => p.Id);
        var approved = await source.LoadEstimatesAsync(edition, "survey", token);
        var report = new
        {
            version = 1, book.Id, book.Edition, edition.Digest, actors = cast.People.Select(p =>
                new { p.Id, p.ActorId, p.Name, p.Kind, p.Chapters, p.Path }),
            chapters = book.Scenes.Where(s => s.ViewpointId == FullBookCompiler.BaselineId).Select(s => s.Chapter).Distinct().Order(),
            saved = approved.Sum(b => b.Points.Count),
            values = book.ProfileBaseline.SelectMany(group => group)
                .Where(p => people.ContainsKey(p.ActorId) && (p.TargetId == null || people.ContainsKey(p.TargetId)))
                .Select(p => new
                {
                    actor = people[p.ActorId].ActorId, target = p.TargetId == null ? null : people[p.TargetId].ActorId,
                    p.Chapter, p.ThroughChapter, p.Minute, p.Trait, p.Value, route = p.SceneId != null,
                    source = p.Evidence?.Split(" · ", 2)[0]
                })
        };
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        await JsonSerializer.SerializeAsync(output, report, JsonSerializerOptions.Web, token);
    }
}
