using Numa.BookStudio;
using Numa.Core;

namespace Numa.Web.Services;

internal sealed record ReviewEntry(string Actor, string? Target, int Chapter, string Source, string Citation,
    ProfilePoint? Point = null, bool? Located = null, int? Confidence = null, bool Editable = false)
{
    internal string? Trait => Point?.CatalogTrait;
    internal bool Author => Source == "Author";
    internal bool InChapter(int number) => Chapter == number || Chapter < number && Point?.ThroughChapter >= number;

    // The existing author editor is the only write path. An interpretation
    // can become an explicit point only when the author reviews and saves it.
    internal ProfilePoint? Draft() => !Editable || Point is not { } p ? null :
        new(p.ActorId, p.TargetId, p.CatalogTrait, Chapter, p.Minute, p.Value, Step: !Author || p.Step,
            Duration: Author ? p.Duration : ProfileDuration.ChapterOnly);
}

internal sealed record ProfileFinding(int Id, string Category, string Reason, ReviewEntry Current, ReviewEntry? Other);
internal sealed record ProfileRange(ProfileCharacteristic Trait, int Count, int People, int? Low, int? High,
    int Located, int ModelCount, int AuthorCount);

// Authoring evidence only. No private reading, remembered dialogue, predicted
// motive, current player adjustment or generated continuation is an input.
internal sealed partial class ProfileReviewIndex
{
    private const int PointLimit = 65_536;
    private const int CheckLimit = 8_192;
    private const int SceneLimit = 32_768;
    private const int ActionLimit = 131_072;
    private int searchBudget = 128 * 1024 * 1024;
    private readonly List<ReviewEntry> entries = [];
    private readonly List<ProfileFinding> findings = [];
    private readonly Dictionary<string, string> names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ProfileCharacteristic> traits =
        ProfileCharacteristic.Defaults.ToDictionary(t => t.Key, StringComparer.Ordinal);
    internal IReadOnlyList<ReviewEntry> Entries { get; }
    internal IReadOnlyList<ProfileFinding> Findings { get; }
    internal IReadOnlyDictionary<string, string> Names { get; }
    internal IReadOnlyDictionary<string, string> DiscoveryNames { get; }
    internal IReadOnlyDictionary<string, ProfileCharacteristic> Traits { get; }
    internal int[] Chapters { get; }
    internal bool Limited { get; private set; }

    internal ProfileReviewIndex(BookEdition book, ProfileCast cast, CancellationToken token,
        IReadOnlyList<ApprovedTrait>? discoveries = null)
    {
        token.ThrowIfCancellationRequested();
        Limited = book.Scenes.Count > SceneLimit;
        var scenes = book.Scenes.Take(SceneLimit).Where(s => !PovChoices.IsPicker(book, s)).ToArray();
        Chapters = scenes.Select(s => s.Chapter).Distinct().Order().ToArray();
        foreach (var item in discoveries ?? [])
            traits.TryAdd(item.Key, new(item.Key, item.Label, "Discovered", "Approved from repeated published evidence.",
                item.Occurrences.All(c => c.TargetId != null)));
        foreach (var actor in cast.People)
        {
            names.TryAdd(actor.Id, actor.Name);
            if (actor.Kind == "installation") installations.Add(actor.Id);
        }
        foreach (var actor in book.Characters) Name(actor.Id, actor.Name);
        foreach (var (id, name) in book.ProfileCastNames) Name(id, name);
        foreach (var scene in scenes)
        {
            Name(scene.ViewpointId, scene.ViewpointName);
            foreach (var person in scene.People) Name(person.Id, person.Name);
        }
        void Name(string id, string? name)
        {
            if (id != FullBookCompiler.BaselineId && !string.IsNullOrWhiteSpace(name)) names.TryAdd(id, name);
        }

        var sources = scenes.Where(s => !s.Ending && s.HistoryScope == null).ToLookup(s => s.Chapter);
        var primary = sources.ToDictionary(g => g.Key, g =>
            g.FirstOrDefault(s => s.ViewpointId == FullBookCompiler.BaselineId) ?? (g.Count() == 1 ? g.First() : null));
        var identities = new HashSet<(string Actor, string? Target, string Trait, int Chapter, int Minute, string? Scene, int Value, string? Evidence)>();
        int inspected = 0;
        // An author point belongs to the exact role on which it was set.
        // Generated aliases must not inflate counts or manufacture conflicts.
        foreach (var author in new[] { true, false })
        foreach (var raw in (author ? book.ProfileAuthors : book.ProfileBaseline).SelectMany(g => g))
        {
            token.ThrowIfCancellationRequested();
            if (++inspected > PointLimit * 4 || entries.Count >= PointLimit) { Limited = true; break; }
            string actor = cast.IdFor(raw.ActorId, raw.Chapter);
            string? target = raw.TargetId == null ? null : cast.IdFor(raw.TargetId, raw.Chapter);
            if (target == actor || !names.ContainsKey(actor) || target != null && !names.ContainsKey(target))
                continue;
            if (!author && (raw.ActorId != actor || raw.TargetId != target) &&
                book.ProfileBaseline.Contains((actor, target, raw.CatalogTrait))) continue;
            if (!author && !identities.Add((actor, target, raw.Trait, raw.Chapter, raw.Minute, raw.SceneId, raw.Value, raw.Evidence)))
                continue;
            if (!traits.ContainsKey(raw.CatalogTrait) && ProfileCharacteristic.ValidKey(raw.Trait))
                traits.Add(raw.Trait, InstallationProfiles.Measures.FirstOrDefault(t => t.Key == raw.Trait)
                    ?? ProfileCharacteristic.Custom(raw.Trait));
            if (!traits.TryGetValue(raw.CatalogTrait, out var trait)) continue;
            var point = author ? raw : raw with { ActorId = actor, TargetId = target };
            var passage = point.SceneId == null ? primary.GetValueOrDefault(point.Chapter) : book.FindScene(point.SceneId);
            var entry = Describe(point, actor, target, author, trait, passage);
            entries.Add(entry);
        }
        CheckScenes(book, scenes, cast, token);
        CheckTracks(cast, token);
        EvaluateEvidence(token);
        Names = names.AsReadOnly();
        var excluded = cast.People.Where(c => c.Kind != "person").Select(c => c.Id).ToHashSet();
        DiscoveryNames = names.Where(pair => !excluded.Contains(pair.Key) &&
            !cast.ChapterIdentities.ContainsKey(pair.Key) && cast.IdFor(pair.Key, 0) == pair.Key).ToDictionary();
        Traits = traits.AsReadOnly();
        Entries = entries.OrderBy(e => e.Chapter).ThenBy(e => e.Point?.Minute).ThenBy(e => e.Actor, StringComparer.Ordinal).ToArray();
        Findings = findings.OrderBy(f => f.Category is "Change" ? 1 : 0).ThenBy(f => f.Current.Chapter).ToArray();
        IndexDevelopment(cast, primary, token);
    }

    private ReviewEntry Describe(ProfilePoint point, string actor, string? target, bool author,
        ProfileCharacteristic trait, Scene? passage)
    {
        bool editable = point.SceneId == null && (author || trait.Group == "Discovered" || trait.Directed == (target != null));
        if (author)
            return new(actor, target, point.Chapter, "Author", "Shared author adjustment", point, Editable: editable);
        var evidence = point.Evidence ?? "";
        var parts = evidence.Split(" · ", StringSplitOptions.None);
        string source = parts[0] switch
        {
            "Stated value" => "Stated",
            "Passage estimate" or "Conduct estimate" or "Self-report estimate" => "Text analysis",
            "Editorial interpretation" => "Editorial",
            "Cast assessment" or "Cast estimate" => "Cast register",
            "Introduction estimate" or "Viewpoint estimate" => "Description",
            _ when Numa.BookStudio.LlamaProfileReader.IsEstimate(parts[0]) => "Local model",
            "Approved discovery" => "Discovery",
            "Relationship estimate" => "Derived",
            _ when InstallationProfiles.Measures.Any(t => t.Key == point.Trait) ||
                parts.Length > 1 && parts[1] == "Explicit access decision" => "Operational",
            _ => "Unclassified"
        };
        bool? located = null;
        int? confidence = null;
        string citation = evidence;
        if (source is "Stated" or "Text analysis" or "Editorial" or "Local model" or "Discovery")
        {
            // Validate against the corresponding chapter and route. Search by
            // exact characters, not a normalized paraphrase or another scene.
            int at = source switch
            {
                "Editorial" => 3,
                "Local model" when parts.Length >= 6 && parts[3].EndsWith("% confidence", StringComparison.Ordinal) => 5,
                "Local model" when parts.Length >= 4 => 3,
                _ when parts.Length >= 3 && parts[1] == "estimated timing" => 2,
                _ => 1
            };
            if (source == "Local model" && at == 5 && int.TryParse(parts[3].Split('%')[0], out int rating) &&
                rating is >= 1 and <= 100) confidence = rating;
            citation = string.Join(" · ", parts.Skip(at));
            if (string.IsNullOrWhiteSpace(citation) || passage == null || passage.Chapter != point.Chapter)
                located = false;
            else if ((searchBudget -= passage.Passage.Length) < 0) Limited = true;
            else located = passage.Passage.Contains(citation, StringComparison.Ordinal);
        }
        if (source == "Unclassified" || string.IsNullOrWhiteSpace(citation))
            citation = "No recognized source citation.";
        return new(actor, target, point.Chapter, source, citation, point, located, confidence, editable);
    }

    internal IReadOnlyList<ProfileRange> Ranges(IReadOnlyList<ReviewEntry> selection)
    {
        var groups = selection.ToLookup(e => e.Trait);
        return traits.Values.OrderBy(t => t.Label, StringComparer.CurrentCultureIgnoreCase).Select(t =>
        {
            var rows = groups[t.Key].ToArray();
            return new ProfileRange(t, rows.Length, rows.Select(r => r.Actor).Distinct().Count(),
                rows.Min(r => r.Point?.Value), rows.Max(r => r.Point?.Value),
                rows.Count(r => r.Located == true), rows.Count(r => r.Source == "Local model"), rows.Count(r => r.Author));
        }).ToArray();
    }

    private void Flag(string category, string reason, ReviewEntry row, ReviewEntry? other = null)
    {
        if (findings.Count < CheckLimit) findings.Add(new(findings.Count, category, reason, row, other));
        else Limited = true;
    }

    private void CheckTracks(ProfileCast cast, CancellationToken token)
    {
        var seen = entries.Where(e => e.Author)
            .Select(e => (e.Actor, e.Target, e.Trait, e.Chapter, e.Point!.Minute)).ToHashSet();
        foreach (var group in entries.Where(e => !e.Author)
            .GroupBy(e => (e.Actor, e.Target, e.Trait, e.Point!.SceneId)))
        {
            token.ThrowIfCancellationRequested();
            ReviewEntry? last = null;
            foreach (var row in group.OrderBy(e => e.Chapter).ThenBy(e => e.Point!.Minute))
            {
                var point = row.Point!;
                if (seen.Contains((row.Actor, row.Target, row.Trait, row.Chapter, point.Minute)))
                {
                    last = null;
                    continue;
                }
                if (row.Located == false || row.Source == "Unclassified")
                    Flag("Evidence", "Check the source. The citation could not be matched to the published passage here.", row);
                else if (row.Confidence < 70)
                    Flag("Confidence", "The model reported less than 70% confidence. Verify the interpretation.", row);
                if (last == null || Unbound(row.Actor) || row.Target != null && Unbound(row.Target))
                {
                    last = row;
                    continue;
                }
                var prior = last.Point!;
                int difference = Math.Abs(point.Value - prior.Value);
                bool same = point.Chapter == prior.Chapter && point.Minute == prior.Minute;
                if (same && difference >= 20)
                    Flag("Conflict", $"Two sources differ by {difference} points at the same moment.", row, last);
                else if (!same && difference >= 35 && point.Chapter <= (prior.ThroughChapter ?? prior.Chapter) + 1 &&
                    traits[point.CatalogTrait].Layer != ProfileLayer.Emotion && row.Source != "Operational")
                    Flag("Change", $"A {difference}-point change between nearby ratings. Does the scene explain it?", row, last);
                last = row;

                bool Unbound(string role) => cast.ChapterIdentities.TryGetValue(role, out var dates) &&
                    (!dates.ContainsKey(row.Chapter) || !dates.ContainsKey(last!.Chapter));
            }
        }
    }

    private void CheckScenes(BookEdition book, Scene[] scenes, ProfileCast cast, CancellationToken token)
    {
        var facts = book.Facts.Where(f => f.Kind == "knowledge" && f.ReaderVisible).ToDictionary(f => f.Id);
        // Initial grants, global rules and event awards are not ordered by
        // chapter. None of these can establish a premature reference.
        foreach (var id in book.Scenarios.SelectMany(s => s.InitialFacts)
            .Concat(book.EventRules.SelectMany(e => e.Add)).Concat(book.Rules.SelectMany(r => r.Action.Add)))
            facts.Remove(id);
        var firstGrant = new Dictionary<string, (Scene Scene, StoryAction Action)>();
        var requests = new List<(Scene Scene, StoryAction Action, string Fact)>();
        var speech = book.Characters.ToDictionary(c => c.Id, c => c.Communication);
        int actions = 0, spans = 0;
        bool complete = !Limited;
        foreach (var scene in scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene.HistoryScope != null || scene.ReplyReturn != null) continue;
            foreach (var action in scene.Actions)
            {
                if (++actions > ActionLimit || requests.Count >= ActionLimit)
                {
                    Limited = true;
                    complete = false;
                    break;
                }
                foreach (var key in action.Add)
                    if (facts.ContainsKey(key) && (!firstGrant.TryGetValue(key, out var prior) || prior.Scene.Chapter > scene.Chapter))
                        firstGrant[key] = (scene, action);
                foreach (var key in action.Requires)
                    if (facts.TryGetValue(key, out var fact) && FactVisibility.ForViewpoint(fact, scene))
                        requests.Add((scene, action, key));
            }

            var noted = new HashSet<string>();
            foreach (var line in scene.Speech)
            {
                if (++spans > ActionLimit) { Limited = true; break; }
                var id = line.CharacterId;
                var communication = scene.Communication?.GetValueOrDefault(id) ?? speech.GetValueOrDefault(id);
                if (communication is not ({ Speaks.Count: 0 } or { Speaks: null, Signal: not null }) ||
                    scene.World?.Social?.Profiles.Any(p => p.ActorId == id && p.Communication != null) == true ||
                    line.Length is < 3 or > 420 || line.Start < 0 || line.Start > scene.Passage.Length - line.Length ||
                    !names.ContainsKey(id) || noted.Contains(id)) continue;
                string quote = scene.Passage.Substring(line.Start, line.Length);
                if (!SpeechAttribution.IsQuotedLine(quote)) continue;
                noted.Add(id);
                Flag("Condition", "The scene assigns this character a spoken line and no spoken language. Check the timing or whether this is a recollection.",
                    new(cast.IdFor(id, scene.Chapter), null, scene.Chapter, "Attributed speech", quote),
                    new(cast.IdFor(id, scene.Chapter), null, scene.Chapter, "Communication", scene.Title + " · No spoken language"));
            }
        }
        // Never diagnose an ordering problem from a truncated grant index.
        if (!complete) return;
        foreach (var (scene, action, key) in requests)
        {
            token.ThrowIfCancellationRequested();
            if (!firstGrant.TryGetValue(key, out var grant) || grant.Scene.Chapter <= scene.Chapter ||
                !names.ContainsKey(scene.ViewpointId) || !names.ContainsKey(grant.Scene.ViewpointId)) continue;
            string fact = facts[key].Label;
            Flag("Knowledge", $"This choice requires knowledge first awarded by a later chapter action. Check for a revisit or another source. “{fact[..Math.Min(180, fact.Length)]}”",
                Link(scene, action, "Requires knowledge"), Link(grant.Scene, grant.Action, "Grants knowledge"));
        }

        ReviewEntry Link(Scene scene, StoryAction action, string source) =>
            new(cast.IdFor(scene.ViewpointId, scene.Chapter), null, scene.Chapter, source,
                $"{action.Label} · {action.Passage[..Math.Min(260, action.Passage.Length)]}");
    }
}
