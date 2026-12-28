using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfilePsychologyChecks
{
    private const string Question = "What about the tessera?";
    private static ProfilePoint Point(string actor, string key, int value) =>
        new(actor, ProfileCharacteristic.Find(key)!.Directed ? (actor == "sol" ? "liv" : "sol") : null,
            key, 1, 0, value, true, EditRevision: 0);
    private static ProfilePoint P(string key, int value = 92) => Point("liv", key, value);

    private static BookEdition Workshop(bool company = false)
    {
        var book = ProfileMemoryChecks.Room(company);
        book.Facts.Add(new() { Id = "w", Kind = "knowledge", Label = "The inscription is legible.", ReaderVisible = true });
        book.Scenes[0].Actions.Add(new() { Id = "k1", Label = "Read the inscription", Passage = "Sol reads it.", Requires = ["w"] });
        book.Validate();
        return book.WithProfileBaseline([]);
    }

    internal static async Task RunAsync()
    {
        var book = Workshop();
        var original = StoryEngine.Start(book);
        var publicBook = Workshop(true);
        var observed = StoryEngine.Start(publicBook);
        Reading Tune(params ProfilePoint[] points) => original with { ProfileEdits = points };
        static SocialChange? Ask(BookEdition b, Reading s) =>
            SocialDynamics.Transcript(CharacterDialogue.Speak(b, s, "liv", Question, null).State);

        var composed = Tune(P("contempt"), P("selfControl"));
        var blunt = Tune(P("contempt"), P("selfControl", 5));
        var polite = Ask(book, composed);
        var open = Ask(book, blunt);
        Check.That(polite is { ProfileReaction.Rule: "composed", Response: "refused" } &&
            open is { ProfileReaction.Rule: "dismiss", Response: "refused" } &&
            polite.Detail != open.Detail && Ask(book, Tune(P("contempt"), P("deception")))?.ProfileReaction?.Rule == "deflect",
            "The same contempt can be masked, restrained or direct without disclosing its source.");
        Check.That(Ask(book, Tune(P("submissiveness"), P("resentment")))?.ProfileReaction?.Rule == "conflicted" &&
            Ask(book, Tune(P("affection"), P("resentment")))?.ProfileReaction?.Rule == "conflict" &&
            Ask(book, Tune(P("fear"), P("courage")))?.ProfileReaction?.Rule == "deliberate",
            "Competing attachment, resolve or deference changes how a question is received.");
        var privateState = Tune(P("secrecy"), P("fear"), P("wisdom"), P("pain"), P("trust"));
        var publicState = observed with { ProfileEdits = privateState.ProfileEdits };
        var snapshot = ProfileTimeline.Psychology(book, privateState, "liv", "sol");
        var inCompany = ProfileTimeline.Psychology(publicBook, publicState, "liv", "sol");
        Check.That(snapshot.Factors.Select(f => ProfileCharacteristic.Find(f.Trait)!.Layer)
                .ToHashSet().SetEquals(Enum.GetValues<ProfileLayer>()) &&
            snapshot.Situation is { Present: true, InCompany: false } && inCompany.Situation.InCompany &&
            !ProfileTimeline.Psychology(book, privateState, "kim", "sol").Situation.Present &&
            inCompany.Motivations.Any(m => m.Kind == "privacy") &&
            Ask(publicBook, publicState)?.ProfileReaction?.Rule == "reserve" &&
            Ask(book, privateState)?.ProfileReaction?.Rule != "reserve",
            "The situation changes the tactic without rewriting emotional, physical, personal or directed values.");
        var faithful = composed with { Directives = [new(0, "sol", "freedom", "faithful")] };
        Check.That(Ask(book, faithful)?.ProfileReaction == null &&
            ProfileTimeline.Objectives(book, faithful, "liv", "sol").Count == 0,
            "Faithful mode does not turn a preference into a delivered intervention.");

        await PerspectivesAsync(book, original);
        CompareEncounters(book, original, publicBook, observed);
    }

    // Synthetic ratings test the observer's reasoning independently of
    // sampling noise from a model. Delivery and the journal are real.
    private sealed class CueReader : IExchangeReader
    {
        internal int Contempt = 64;
        internal int Anger = 20;
        public Task<IReadOnlyList<ExpressedTrait>?> ReadAsync(string opening, string reply, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ExpressedTrait>?>(reply.Length == 0 ? [] :
                [new("contempt", Contempt, 45, reply), new("anger", Anger, 71, reply)]);
    }

    private static async Task PerspectivesAsync(BookEdition book, Reading original)
    {
        var local = new CueReader();
        var edition = new PublishedBook(book, new(), new string('A', 64), new Dictionary<string, string>());
        var runner = new ReaderTurn(() => null, (b, s, _) => Task.FromResult(MenuComposer.Local(b, s)),
            (_, _, _) => null, exchangeReader: local);
        SavedRun Begin(int trust, int affection, int suspicion, int attention)
        {
            var state = original with { ProfileEdits = [
                Point("sol", "trust", trust), Point("sol", "affection", affection),
                Point("sol", "suspicion", suspicion), Point("sol", "attention", attention),
                Point("sol", "dependence", 83), P("contempt", 93)] };
            return ReaderTurn.Open(edition, state, MenuComposer.Local(edition, state));
        }
        async Task<SavedRun> Ask(SavedRun from, string question)
        {
            var advanced = await runner.AdvanceAsync(edition, from,
                new(Guid.NewGuid(), from.State.Revision, null, false, "liv", null), question);
            return JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(advanced))!;
        }
        ProfilePerception? See(Reading state) => ProfileTimeline.Perception(book, state, "sol", "liv");
        var warm = await Ask(Begin(96, 95, 10, 25), Question);
        var wary = await Ask(Begin(5, 10, 94, 25), Question);
        var attentive = await Ask(Begin(96, 95, 10, 98), Question);
        var trusted = See(warm.State);
        Check.That(trusted is { Perceived: < 64, Expressed: 64, Interpretation: not null } &&
            See(wary.State) is { Perceived: > 64, Expressed: 64 } && See(attentive.State)?.Perceived > trusted.Perceived &&
            ProfileTimeline.Perception(book, warm.State, "liv", "sol") == null,
            "The same ambiguous expression can be softened, magnified or read more accurately by different observers.");
        Console.WriteLine($"Controlled cue {trusted!.Expressed}% at {trusted.Confidence}% confidence · " +
            $"trusted {trusted.Perceived}% · wary {See(wary.State)!.Perceived}% · attentive {See(attentive.State)!.Perceived}%.");
        var edited = warm.State with { ProfileEdits = [Point("sol", "trust", 0), P("contempt", 0)] };
        Check.That(See(edited) == trusted && ProfileTimeline.ObservationHistory(book, edited, "sol", "liv")
                .Single(c => c.Trait == "contempt").Perceived == trusted!.Perceived,
            "Editing today's feelings must not rewrite a saved interpretation.");
        local.Contempt = 20;
        var later = await Ask(warm, "What color is the glaze?");
        var history = ProfileTimeline.ObservationHistory(book, later.State, "sol", "liv")
            .Where(s => s.Trait == "contempt").ToArray();
        Check.That(history is [{ Revision: 2, Expressed: 20 }, { Revision: 1, Expressed: 64 }] &&
            history[1].Perceived == trusted!.Perceived && See(later.State) is { Expected: 64 } &&
            See(ReaderLibrary.ForkSnapshot(later, 1).State) == trusted &&
            See(ReaderLibrary.ForkSnapshot(later, 0).State) == null,
            "A later cue has an earlier norm, and each reading keeps its own chronological prefix.");

        var calm = later.State with { ProfileEdits = [P("anger", 68)] };
        var baseline = ProfileTimeline.BehaviorBaseline(book, calm, "liv", "sol");
        Check.That(baseline.Count("anger") == 2 && baseline.Typical("anger") == 20 &&
            ProfileTimeline.Reply(book, calm, "liv", "sol", false) == SocialDecision.Decline &&
            ProfileTimeline.Reply(book, original with { ProfileEdits = [P("anger", 68)] }, "liv", "sol", false) == null,
            "A change from repeated calm can make a moderate outburst consequential for this person.");
    }

    private static void CompareEncounters(BookEdition alone, Reading start, BookEdition publicBook, Reading watched)
    {
        int scenarios = 0, unanswered = 0;
        var rules = new HashSet<string>();
        var replies = new HashSet<string>();
        foreach (var (book, origin) in new[] { (alone, start), (publicBook, watched) })
        {
            var legal = StoryEngine.Available(book, origin).Select(a => a.Id).ToHashSet();
            foreach (int anger in new[] { 5, 40, 65, 80, 95 })
            foreach (int composure in new[] { 10, 40, 68, 80, 95 })
            foreach (int contempt in new[] { 5, 65, 77, 95 })
            foreach (int attachment in new[] { 5, 68, 90 })
            {
                var state = origin with { ProfileEdits = [
                    P("anger", anger), P("selfControl", composure), P("contempt", contempt),
                    P("affection", attachment), P("secrecy", 80)] };
                var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                var menu = StoryEngine.Suggest(book, saved);
                Check.That(menu.Count is > 0 and <= 4 && menu.Any(a => a.To == "end") &&
                    menu.All(a => legal.Contains(a.Id)) && !legal.Contains("k1") &&
                    StoryEngine.Available(book, saved).Select(a => a.Id).ToHashSet().SetEquals(legal) &&
                    StoryEngine.ResolveCustom(book, saved, "Read the inscription") == null,
                    "No combination grants a blocked route or removes the way onward.");
                var result = CharacterDialogue.Speak(book, saved, "liv", Question, null).State;
                var response = SocialDynamics.Transcript(result);
                var repeated = SocialDynamics.Transcript(CharacterDialogue.Speak(book, state, "liv", Question, null).State);
                // The listener may choose to say nothing. Require proof
                // of delivery before counting that as a matched result.
                string text = response?.Detail ?? "";
                Check.That(result.CharacterMemories.Any(m => m.Revision == result.Revision &&
                        m.Kind == "heard-from" && m.CharacterId == "liv" && m.SubjectId == "sol" && m.Item == Question) &&
                    (response == null) == (repeated == null) && response?.Detail == repeated?.Detail &&
                    response?.Response == repeated?.Response && !text.Contains('%') &&
                    !text.Contains("contempt", StringComparison.OrdinalIgnoreCase) &&
                    !text.Contains("selfControl", StringComparison.OrdinalIgnoreCase) &&
                    result.Facts.SequenceEqual(state.Facts) && result.Revision == state.Revision + 1 &&
                    ProfileTimeline.Perception(book, result, "kim", "liv") == null,
                    $"A saved profile reproduces a delivered answer without exporting private reasons or granting new facts " +
                    $"(case {scenarios}, {response?.Response} versus {repeated?.Response}, " +
                    $"line present {response?.Detail != null}, equal {response?.Detail == repeated?.Detail}, " +
                    $"facts {result.Facts.Count}, revision {result.Revision}).");
                if (response?.ProfileReaction is { } recorded) rules.Add(recorded.Rule);
                if (response?.Detail is { } line) replies.Add(line);
                else unanswered++;
                scenarios++;
            }
        }
        Check.That(scenarios == 600 && unanswered < scenarios / 2 && rules.Count >= 5 && replies.Count >= 4,
            "The controlled sweep must exercise distinct outcomes, not just changing internal numbers.");
        Console.WriteLine($"Passed {scenarios} matched encounters, {unanswered} unanswered, {rules.Count} response rules and {replies.Count} distinct lines, each checked against reload.");
    }
}
