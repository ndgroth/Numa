using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfileReviewChecks
{
    internal static async Task RunAsync()
    {
        await ProfileDiscoveryChecks.RunAsync();
        const string first = "Ina distrusted Lee.";
        const string next = "Ina trusted Lee with the parcel.";
        const string words = "“Wait here.”";
        const string hidden = "Private rationale must not be presented as a quotation.";
        var points = new ProfilePoint[]
        {
            new("i", "l", "trust", 1, 0, 15, true, "Passage estimate · " + first),
            new("i", "l", "trust", 2, 7, 85, true, "Editorial interpretation · cast review · strong · " + next),
            new("l", "i", "trust", 1, 0, 90, true, "Cast assessment · Ch. 1–2 · High · Chapter 1", ThroughChapter: 2),
            new("i", "l", "affection", 2, 0, 48, true,
                "Ollama estimate · local · action at character 1 · 52% confidence · 48% · " + next),
            new("i", null, "attention", 2, 0, 55, true, "Ollama estimate · local · moderate · A missing sentence."),
            new("i", null, "confidence", 1, 0, 10, true, "Stated value · " + first),
            new("i", null, "confidence", 1, 0, 55, true, "Passage estimate · " + first),
            new("i", null, "looseness", 1, 0, 0, true, hidden),
            new("l", null, "wisdom", 2, 0, 16, true, "Passage estimate · " + next, "s2"),
            new("l", null, "wisdom", 2, 0, 89, true, "Passage estimate · " + next, "other")
        };
        var book = new BookEdition
        {
            Id = "canal", Edition = "1.1", StartScene = "s1",
            Characters = [new() { Id = "i", Name = "Ina" }, new() { Id = "l", Name = "Lee" }],
            Facts = [
                new() { Id = "late", Kind = "knowledge", Label = "The gate opens at five.", KnownTo = ["i"], ReaderVisible = true },
                new() { Id = "prior", Kind = "knowledge", Label = "The path is open.", KnownTo = ["i"], ReaderVisible = true }
            ],
            Scenarios = [new() { Id = "arrival", Scene = "s1", InitialFacts = ["prior"] }],
            Scenes = [
                new() { Id = "s1", ViewpointId = "i", Chapter = 1, Title = "Lock", Passage = first,
                    Actions = [new() { Id = "a", Label = "Wait for the gate", Passage = "Ina arrives at five.",
                        Requires = ["prior", "late"], To = "s2" }] },
                new() { Id = "s2", ViewpointId = "i", Chapter = 2, Title = "Street",
                    Passage = next + "\n" + words,
                    Speech = [new(next.Length + 1, words.Length, "l")],
                    Communication = new() { ["l"] = new() { Speaks = [] } },
                    Actions = [new() { Id = "b", Label = "Read the notice", Passage = "Ina reads the time.",
                        Add = ["late", "prior"] }] },
                new() { Id = "other", ViewpointId = FullBookCompiler.BaselineId, Chapter = 2, Passage = next }
            ]
        }.WithProfileBaseline(points);
        var editor = new ProfileEditions.Editor(new PublishedBook(book, new(), "canal", new Dictionary<string, string>()),
            1, false, ProfileCast.Empty);
        var cache = new CharacterProfileService.ReviewCache();
        var result = await cache.LoadAsync(editor, default);
        var changes = result.Findings.Where(f => f.Category == "Change").ToArray();
        Check.That(result.Entries.Count == points.Length && result.Entries.All(e => !e.Citation.Contains(hidden)) &&
            result.Entries.Single(e => e.Trait == "affection") is { Confidence: 52, Located: true } &&
            result.Entries.Single(e => e.Trait == "attention") is { Confidence: null, Located: false } &&
            result.Findings.Any(f => f.Category == "Confidence") && result.Findings.Any(f => f.Category == "Conflict") &&
            changes is [{ Current: { Actor: "i", Target: "l", Citation: next }, Other.Citation: first }] &&
            result.Findings.All(f => f.Current.Trait != "wisdom"),
            "The review distinguishes primary text, unsupported estimates, confidence, direction, time and separate routes.");
        Check.That(result.Findings.Count(f => f.Category == "Knowledge") == 1 &&
            result.Findings.Single(f => f.Category == "Condition").Current.Citation == words &&
            result.Findings.Where(f => f.Category is "Condition" or "Knowledge").All(f => f.Current.Draft() == null),
            "A later knowledge award or a conflicting speech channel merits a check, never an invented rating.");
        Check.That(result.Entries.Where(e => e.Trait == "confidence").All(e => result.Quality(e) is
                { Classification: "Contradictory", DistinctCitations: 1, OpposingRatings: 1, Low: 10, High: 55 }) &&
            result.Entries.Where(e => e.Trait == "wisdom").All(e => result.Quality(e)?.OpposingRatings == 0) &&
            result.Entries.Where(e => e.Trait == "trust" && e.Actor == "i").All(e =>
                result.Quality(e) is { Chapters: 2, Classification: "Context-dependent" }),
            "Spreads keep conflicting values, deduplicate a repeated excerpt and never combine routes or directions.");
        var disagreement = result.Quality(result.Entries.First(e => e.Trait == "confidence"));
        Check.That(disagreement?.Band(10) == (0, 65) && disagreement?.Band(0) == (10, 55) &&
            result.Quality(result.Entries.First(e => e.Trait == "attention"))?.Band(5) == null,
            "An editorial tolerance preserves the observed disagreement and leaves unmatched evidence unrated.");
        var ranges = result.Ranges(result.Entries);
        Check.That(ProfileCharacteristic.Defaults.All(t => ranges.Any(r => r.Trait.Key == t.Key)) &&
            ranges.Single(r => r.Trait.Key == "trust") is { Count: 3, Low: 15, High: 90, People: 2 } &&
            ranges.Single(r => r.Trait.Key == "greed") is { Count: 0, Low: null, High: null } &&
            ranges.Single(r => r.Trait.Key == "looseness").Low == 0,
            "All built-in traits and additional observed keys are covered, keeping unknown separate from zero.");
        var draft = changes[0].Current.Draft()!;
        Check.That(draft is { Step: true, Minute: 7, Duration: ProfileDuration.ChapterOnly, SceneId: null,
            Evidence: null, ThroughChapter: null } && book.ProfileAuthors.Count == 0 &&
            ReferenceEquals(result, await cache.LoadAsync(editor, default)),
            "Reviewing one point only stages a citation-free draft and reuses the authenticated edition index.");
        var revised = editor with { AuthorRevision = 2, Edition = editor.Edition with { Book = book.WithAuthorProfiles([draft]) } };
        var updated = await cache.LoadAsync(revised, default);
        Check.That(!ReferenceEquals(result, updated) && updated.Findings.All(f => f.Category != "Change") &&
            updated.Entries.Count(e => e.Author) == 1 && updated.Entries.Any(e => e.Citation == next) &&
            result.Findings.Any(f => f.Category == "Change"),
            "A shared author decision resolves that check without rewriting the underlying source or a prior review.");
        await Check.ThrowsAsync<OperationCanceledException>(() => cache.LoadAsync(editor, new(true)),
            "A cancelled review cannot reuse or replace the active index.");
        Development();
        Console.WriteLine("Passed manuscript review, source matching, uncertainty, continuity, roles and cache checks.");
    }

    private static void Development()
    {
        const string words = "“I trust you with the accounts.”";
        const string shared = "In public, Ina said to Lee, " + words;
        const string alone = "In private, Ina refused to trust Lee with the next payment.";
        const string last = "Ina trusted Lee with the journal again.";
        const string analysis = "Ina calculated the weight of the last crate.";
        const string motive = "Ina wanted to lead the expedition.";
        const string concealed = "Ina kept the new route secret.";
        const string admitted = "Ina told the truth about the price.";
        const string other = "Ina distrusted Tess.";
        const string irrelevant = "An alternate version of the crossing.";
        const string uncertain = "Ina decided to sell the boat.";
        static ProfilePoint Row(string key, int chapter, int value, string text, string? to = null) =>
            new("i", to, key, chapter, 0, value, true, "Passage estimate · " + text, null, chapter);
        var book = new BookEdition
        {
            Characters = [new() { Id = "i", Name = "Ina" }, new() { Id = "l", Name = "Lee" }, new() { Id = "t", Name = "Tess" }],
            Scenes = [
                new() { Id = "a", Chapter = 1, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = shared + "\n" + analysis + "\n" + other, Speech = [new(shared.IndexOf(words, StringComparison.Ordinal), words.Length, "i")] },
                new() { Id = "b", Chapter = 3, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = string.Join('\n', alone, motive, concealed, admitted, uncertain) },
                new() { Id = "x", Chapter = 3, ViewpointId = "i", Passage = irrelevant },
                new() { Id = "c", Chapter = 7, ViewpointId = FullBookCompiler.BaselineId, Passage = last }
            ]
        }.WithProfileBaseline([
            Row("trust", 1, 85, shared, "l"), Row("trust", 3, 25, alone, "l"), Row("trust", 7, 75, last, "l"),
            Row("trust", 1, 8, other, "t"), Row("intelligence", 1, 61, analysis), Row("deduction", 1, 83, analysis),
            Row("ambition", 3, 82, motive), Row("honesty", 3, 90, admitted), Row("secrecy", 3, 94, concealed),
            Row("trust", 3, 100, irrelevant, "l") with { SceneId = "x" },
            Row("duty", 3, 88, uncertain) with { Evidence = "Ollama estimate · local · action at character 1 · 42% confidence · 88% · " + uncertain }
        ]).WithAuthorProfiles([new("i", "l", "trust", 7, 0, 0)]);
        var index = new ProfileReviewIndex(book, ProfileCast.Empty, default);
        var development = index.Development("i");
        var pair = index.Development("i", "l");
        var shift = pair.Insights.Single(i => i.Category == "Turning points");
        Check.That(pair is { Records: 3, Chapters: 3, SetAside: 1, AuthorEdits: 1 } &&
            shift.Evidence.Select(e => e.Point!.Value).SequenceEqual([85, 25, 75]) &&
            shift.Summary.Contains("60 points") && pair.Insights.Any(i => i.Category == "Relationships") &&
            pair.Insights.Any(i => i.Category == "Audience" && i.Evidence.Length == 2) &&
            pair.Insights.SelectMany(i => i.Evidence).All(e => e.Target == "l" && e.Citation != irrelevant) &&
            index.Development("l", "i").Records == 0,
            "A turning point retains its before, change and later evidence. Private wording, reversals and alternate routes remain separate.");
        Check.That(development.Insights.Any(i => i.Category == "Motives" && i.Evidence.Contains(
                index.Entries.Single(e => e.Trait == "ambition"))) &&
            development.Insights.Any(i => i.Category == "Tensions" && i.Evidence.Select(e => e.Trait)
                .ToHashSet().SetEquals(["honesty", "secrecy"])) &&
            !development.Insights.SelectMany(i => i.Evidence).Any(e => e.Citation == uncertain) &&
            index.Development("i", "l", through: 3).Insights.SelectMany(i => i.Evidence).All(e => e.Chapter <= 3),
            "Motives and opposing pressures need evidence on overlapping dates. A chapter cutoff excludes subsequent ratings.");
        var comparison = new ProfileReviewIndex(book.WithProfileBaseline([
            Row("greed", 1, 25, analysis), Row("greed", 3, 62, motive), Row("greed", 7, 45, last),
            Row("patience", 1, 85, analysis), Row("patience", 3, 30, motive), Row("patience", 7, 60, last)
        ]), ProfileCast.Empty, default);
        Check.That(comparison.Development("i", selected: "greed").Facets.Single().Aspects.Any(f =>
            f is { Related: "patience", Count: 3, Name: "Moved in opposite directions" }) &&
            comparison.Development("i", selected: "greed", through: 3).Facets.Single().Aspects.All(f => f.Related != "patience"),
            "A book-specific pairing needs repeated, comparable shifts before the selected cutoff.");
        var intellect = index.Development("i", personal: true, selected: "intelligence").Facets.Single();
        Check.That(intellect is { DirectCount: 1 } &&
            intellect.Aspects.Any(f => f.Name == "Numbers and calculation" && f.Low == 61) &&
            intellect.Aspects.Any(f => f.Related == "deduction" && f.Low == 83) &&
            pair.Facets.Single(f => f.Trait.Key == "trust").Aspects.Any(f => f.Name == "Attributed speech") &&
            book.ProfileAuthors[("i", "l", "trust")].Single().Value == 0,
            "Facets retain the direction, source and measure of each supporting observation. No calculation rewrites author scores.");
    }
}
