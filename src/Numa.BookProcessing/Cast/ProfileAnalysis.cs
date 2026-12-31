using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Analysis is a private, edition-bound projection. The manuscript route and
// the author's dated assessments describe the baseline. An alternate scene
// contributes only to a reading which actually visited it.
public static partial class ProfileAnalysis
{
    private const int PointLimit = 32_768;
    private const int TextLimit = 12_000_000;

    public static IReadOnlyList<ProfilePoint> Analyze(BookEdition book, CancellationToken token = default) =>
        Analyze(book, ProfileCast.Empty, null, token, null);

    public static async Task<IReadOnlyList<ProfilePoint>> AnalyzeAsync(BookEdition book,
        Func<string, CancellationToken, Task<byte[]?>> read, CancellationToken token = default,
        IReadOnlyDictionary<string, CharacterIntro>? introductions = null) =>
        (await LoadAsync(book, read, token, introductions)).Points;

    public static async Task<ProfileAnalysisResult> LoadAsync(BookEdition book,
        Func<string, CancellationToken, Task<byte[]?>> read, CancellationToken token = default,
        IReadOnlyDictionary<string, CharacterIntro>? introductions = null, byte[]? identityEvidence = null)
    {
        token.ThrowIfCancellationRequested();
        var archive = new AuthoredReview(async (path, ct) =>
        {
            if (path is not ("references.json" or "authoring/cast.json" or "authoring/" + BookProjectImporter.ReceiptName or
                "authoring/" + CastRelationshipReport.FileName or "authoring/" + CastIdentityReview.FileName)) return null;
            var bytes = await read(path, ct);
            return bytes is { Length: <= 8 * 1024 * 1024 } ? bytes : null;
        });
        await archive.LoadAsync(book.Edition, book.Id, true, token);
        if (archive.Manifest?.Edition != book.Edition) return WithoutCast();
        var report = await archive.PublishedRelationshipsAsync(book.Edition, token);
        var identities = await archive.PublishedIdentitiesAsync(token);
        if (identities is not { Version: 1, Roles.Count: <= 4096, People.Count: > 0 and <= 4096 }) return WithoutCast();
        var cast = ProfileCast.Create(book, identities, report, archive.Profiles,
            await read("authoring/project-cast-index.json", token), token, identityEvidence);
        return new(cast, Analyze(book, cast, report, token, introductions));

        ProfileAnalysisResult WithoutCast() => new(ProfileCast.Empty, Analyze(book, ProfileCast.Empty, null, token, introductions));
    }

    private static IReadOnlyList<ProfilePoint> Analyze(BookEdition book, ProfileCast cast,
        CastRelationshipReport? report, CancellationToken token, IReadOnlyDictionary<string, CharacterIntro>? introductions)
    {
        token.ThrowIfCancellationRequested();
        var roles = new Roles(book, cast);
        var points = new List<ProfilePoint>();
        var assessments = new List<ProfilePoint>();
        if (report != null) AddAssessments(book, cast, report, roles, assessments, points, token);
        Introductions(book, introductions, roles, points, token);
        int remaining = TextLimit;
        foreach (var scene in book.Scenes.OrderByDescending(s => s.ViewpointId == FullBookCompiler.BaselineId))
        {
            token.ThrowIfCancellationRequested();
            if (points.Count >= PointLimit || remaining <= 0) break;
            if (scene.Chapter < 0 || scene.Passage.Length > remaining) continue;
            remaining -= scene.Passage.Length;
            AddPassage(scene, roles, points, token);
        }

        // Avoid choosing between incompatible simultaneous observations by
        // file order. A dated cast assessment takes precedence over an estimate.
        var rated = assessments.ToLookup(p => (p.ActorId, p.TargetId, p.Trait));
        var estimates = points.Where(p => p.SceneId != null ||
            !rated[(p.ActorId, p.TargetId, p.Trait)].Any(a => a.Chapter <= p.Chapter && a.ThroughChapter >= p.Chapter))
            .GroupBy(p => (p.ActorId, p.TargetId, p.Trait, p.Chapter, p.Minute, p.SceneId))
            .Where(g => g.All(p => p.Value == g.First().Value)).Select(g => g.First());
        return cast.Project(assessments.Concat(estimates).Take(PointLimit).OrderBy(p => p.Chapter).ThenBy(p => p.Minute));
    }

    private static void AddAssessments(BookEdition book, ProfileCast cast, CastRelationshipReport report,
        Roles roles, List<ProfilePoint> points, List<ProfilePoint> estimates, CancellationToken token)
    {
        var chapters = book.Scenes.Select(s => s.Chapter).Where(n => n is > 0 and <= 5000).Distinct().Order().ToArray();
        foreach (var record in report.Records)
        {
            token.ThrowIfCancellationRequested();
            if (record.SubjectId is not { } target || record.ActorId == target ||
                cast.ForActor(record.ActorId) is not { } actor || actor.Name != record.Actor ||
                cast.ForActor(target) is not { } subject || subject.Name != record.Subject ||
                record.ConflictingRegisterEntry != null || !record.CitedChapters.Any(n =>
                    Array.BinarySearch(chapters, n) >= 0 && record.Applies(n))) continue;
            var applicable = chapters.Where(n => record.Applies(n) &&
                report.RelationshipAt(record.ActorId, target, n) == record).ToArray();
            if (applicable.Length == 0) continue;
            DatedObservations(record, applicable, subject.Id, roles, estimates);
            var ratings = record.Levels.Select(pair => (Key: Key(pair.Key), Level: pair.Value,
                Score: Rating(pair.Value))).Where(r => r.Score != null && r.Key.Length is > 0 and <= 64 &&
                    r.Key.All(char.IsLetterOrDigit)).ToArray();
            if (ratings.Length == 0) continue;
            for (int i = 0; i < applicable.Length; i++)
            {
                var start = applicable[i];
                while (i + 1 < applicable.Length && applicable[i + 1] == applicable[i] + 1) i++;
                var citation = record.CitedChapters.FirstOrDefault(n => n >= start && n <= applicable[i],
                    record.CitedChapters[0]);
                foreach (var rating in ratings)
                {
                    if (points.Count >= PointLimit) return;
                    points.Add(new(actor.Id, subject.Id, rating.Key, start, 0, rating.Score!.Value, Step: true,
                        Evidence: $"Cast assessment · {record.Period} · {rating.Level} · Chapter {citation}",
                        ThroughChapter: applicable[i]));
                }
            }
        }
    }

    private static string Key(string key) => key switch
    {
        "coercion" => "coerciveness", "fatness" => "bodyFat", "sluttiness" => "promiscuity",
        "honor" => "honour", "scepticism" => "skepticism",
        "femdom" or "femdomInterest" => ProfileCharacteristic.LegacyDomination,
        _ => ProfileCharacteristic.Find(key)?.Key ?? key
    };

    private static int? Rating(string level) => level == "None shown" ? 0 :
        ResponseReview.Strength(level) is > 0 and var rank ? rank * 25 :
        level.EndsWith('%') && int.TryParse(level.AsSpan(0, level.Length - 1), out int n) &&
        n is >= 0 and <= 100 ? n : null;

    // A printed name can refer to several playable roles. Only the edition's
    // reviewed identity bindings can establish that they are the same person.
    private sealed class Roles
    {
        private readonly Dictionary<string, string?> names = new(StringComparer.OrdinalIgnoreCase);
        private readonly ProfileCast cast;
        private readonly HashSet<string> actors = [];

        internal Roles(BookEdition book, ProfileCast cast)
        {
            this.cast = cast;
            foreach (var c in book.Characters) Add(c.Id, c.Name, c.Aliases);
            foreach (var scene in book.Scenes)
            {
                if (scene.ViewpointName is { } name) Add(scene.ViewpointId, name, []);
                foreach (var person in scene.People) Add(person.Id, person.Name, person.Aliases);
            }
            void Add(string id, string name, IEnumerable<string> aliases)
            {
                if (id == FullBookCompiler.BaselineId || !actors.Add(id) || cast.IsScoped(id)) return;
                foreach (var label in aliases.Prepend(name).Take(32))
                {
                    if (label.Length is < 1 or > 100 || !FullBookCompiler.PossibleName(label)) continue;
                    if (!names.TryAdd(label, id) && names[label] != id) names[label] = null;
                }
            }
        }

        internal string? Resolve(string name, int chapter) => cast.RegisteredName(name)
            ? cast.ResolveName(name, chapter) : names.GetValueOrDefault(name);

        internal string? ForRole(string role, int chapter) =>
            actors.Contains(role) ? cast.IdFor(role, chapter) : null;
    }
}
