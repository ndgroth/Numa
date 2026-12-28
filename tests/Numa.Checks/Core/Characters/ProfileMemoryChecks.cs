using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfileMemoryChecks
{
    private sealed class Observation(Func<string, string, IReadOnlyList<ExpressedTrait>> scores) : IExchangeReader
    {
        public Task<IReadOnlyList<ExpressedTrait>?> ReadAsync(string opening, string reply, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ExpressedTrait>?>(scores(opening, reply));
    }

    internal static async Task RunAsync()
    {
        var book = Room();
        var opening = StoryEngine.Start(book);
        Reading Say(Reading state, string words) => CharacterDialogue.Speak(book, state, "liv", words, null).State;
        IReadOnlyList<ProfileEpisode> Recall(Reading state) => ProfileTimeline.Episodes(book, state, "liv", "sol");
        ProfilePerception? Impression(Reading state) => ProfileTimeline.Perception(book, state, "liv", "sol", "coerciveness");

        var contempt = new ProfilePoint("liv", "sol", "contempt", 1, 0, 90, true, "Unpublished note.");
        var guarded = opening with { ProfileEdits = [contempt, contempt with { Trait = "deception" }] };
        var plainAnswer = Say(guarded, "What about the winch?");
        await AllTraitsAsync(book, plainAnswer);
        var alone = Say(opening, "I am deeply grateful to you. Thank you.");
        var withoutReply = alone with { CharacterMemories = alone.CharacterMemories
            .Where(m => m.Kind != "said-to" || m.CharacterId != "liv").ToList() };
        var delivered = await ExchangeAnalysis.ObserveAsync(book, withoutReply,
            new Observation((words, response) => response.Length == 0
                ? [new("gratitude", 87, 94, words, false), new("hope", 40, 50, words, false)] : []), default);
        var later = StoryEngine.Apply(book, delivered, "w2");
        Check.That(ProfileTimeline.ObservedTraits(book, delivered, "sol", "liv").Count == 0 &&
            ProfileTimeline.Perception(book, delivered, "liv", "sol", "hope")?.Expressed == 40 &&
            ProfileTimeline.Perception(book, later, "liv", "sol", "hope") == null &&
            ProfileTimeline.Perception(book, later, "liv", "sol", "gratitude")?.Expressed == 87,
            "A listener can remember thanks without supplying a reply or carrying a passing feeling into another chapter.");
        var supportive = await ExchangeAnalysis.ObserveAsync(book, Say(opening, "I trust you completely."),
            new Observation((words, _) => [new("trust", 98, 97, words, false)]), default);
        var reversed = await ExchangeAnalysis.ObserveAsync(book, Say(supportive, "I don't trust you at all."),
            new Observation((words, _) => [new("trust", 1, 98, words, false)]), default);
        var reactionBook = book.WithProfileBaseline([]);
        Check.That(ProfileTimeline.Perception(book, reversed, "liv", "sol", "trust") is
                { Change: >= 60, Expressed: 1, Perceived: > 1 } &&
            ProfileTimeline.Objectives(reactionBook, reversed, "liv", "sol")
                .Any(g => g.Kind == "clarification" && g.FromRevision == 2) &&
            !ProfileTimeline.Objectives(reactionBook, supportive, "liv", "sol").Any(g => g.Kind == "clarification") &&
            ProfileTimeline.Reply(reactionBook, reversed, "liv", "sol", false, out var adjustment, "Will you come?") ==
                SocialDecision.Clarify && adjustment?.Objective == "clarification",
            "A reversal in directly expressed trust can prompt a question on the branch that heard both statements.");
        Check.That(ProfileTimeline.Perception(book, plainAnswer, "sol", "liv") == null &&
            ProfileTimeline.Perception(book, plainAnswer, "sol", "liv", "dismissiveness") == null,
            "Neither a reply type nor a hidden attitude supplies a percentage.");
        var answer = await ExchangeAnalysis.ObserveAsync(book, plainAnswer, new Observation((_, reply) =>
            [new("dismissiveness", 43, 62, reply), new("contempt", 19, 51, reply)]), default);
        var impression = ProfileTimeline.Perception(book, answer, "sol", "liv");
        var dismissal = ProfileTimeline.Perception(book, answer, "sol", "liv", "dismissiveness");
        Check.That(dismissal is { Trait: "dismissiveness", Expressed: 43, SampleCount: 1, PriorCount: 0 } &&
            ProfileTimeline.Perception(book, answer, "sol", "liv", "loyalty") == null,
            "The outward response can support a distinct dismissiveness estimate without inventing loyalty.");
        var different = answer with { ProfileEdits = [contempt with { Value = 0 }], SocialHistory =
            answer.SocialHistory.Select(c => c with { ProfileReaction = null }).ToList() };
        Check.That(ProfileTimeline.Active(book, answer, "liv", "sol").Directed("contempt") == 90 &&
            ProfileTimeline.Perception(book, guarded, "sol", "liv") == null &&
            impression is { Expressed: 19, Perceived: 19, Trait: "contempt", Confidence: 51 } &&
            ProfileTimeline.Perception(book, different, "sol", "liv") == impression &&
            !JsonSerializer.Serialize(impression).Contains("Unpublished"),
            "The outward question can mask a much stronger attitude. Secret reasons never enter the observer's estimate.");
        var threatened = await ExchangeAnalysis.ObserveAsync(book, Say(opening, "I will hurt you."),
            new Observation((words, _) => [new("coerciveness", 93, 92, words, false)]), default);
        var original = Recall(threatened).Single(e => e.Kind == "pressure");
        Check.That(!original.Resolved && original.Revision == 1 && original.Witnesses.Contains("liv") &&
            Impression(threatened) is { Expressed: 93 } && Recall(opening).Count == 0,
            "Only the listener who actually received a threat has that experience.");
        var withdrawn = Say(threatened, "I take that back.");
        var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(withdrawn))!;
        Check.That(Recall(restored).Any(e => e is { Kind: "withdrawal", Revision: 2 }) &&
            Recall(restored).Any(e => e is { Kind: "pressure", ResolvedAt: 2 } && e.Strength < original.Strength) &&
            !Recall(threatened).Single(e => e.Kind == "pressure").Resolved,
            "Withdrawal eases the linked pressure only on the route that heard it, including after reload.");
        var apologised = Say(threatened, "I am sorry.");
        Check.That(Recall(apologised).Any(e => e.Kind == "apology") &&
            Recall(apologised).Single(e => e.Kind == "pressure").ResolvedAt == null,
            "An offered apology and an acknowledged repair have different consequences.");

        var changed = await ExchangeAnalysis.ObserveAsync(book, Say(threatened, "I take that back."),
            new Observation((words, _) => [new("coerciveness", 14, 58, words, false)]), default);
        ProfilePerception Judgement(int rating) => Impression(changed with { ProfileEdits = [
            new("liv", null, "intelligence", 1, 0, rating), new("liv", null, "attention", 1, 0, rating)] })!;
        var careful = Judgement(90);
        var distracted = Judgement(10);
        Check.That(careful is { SampleCount: 2, PriorCount: 1 } &&
            careful.Expressed == distracted.Expressed && careful.Perceived > distracted.Perceived &&
            careful.Familiarity > Impression(threatened)!.Familiarity && careful.Confidence < Impression(threatened)!.Confidence,
            "Familiar observers can weigh an earlier threat against a polite line without seeing a hidden score.");
        var missed = threatened with { CharacterMemories = threatened.CharacterMemories
            .Where(m => m.Kind != "heard-from" || m.CharacterId != "liv").ToList() };
        var rumour = threatened with { CharacterMemories = threatened.CharacterMemories
            .Select(m => m.Kind == "heard-from" && m.CharacterId == "liv" ? m with { ReportedBy = "kim" } : m).ToList() };
        var masked = threatened with { ExperienceHistory = [
            new(0, 0, "pier", "liv", "identity", "identity", "alias", "Visitor") { SubjectId = "sol" }] };
        var delayed = threatened with { CharacterMemories = threatened.CharacterMemories
            .Select(m => m.Kind == "heard-from" ? m with { ReceivedAt = threatened.Minute + 8 } : m).ToList() };
        Check.That(new[] { missed, rumour, masked, delayed }.All(r => Recall(r).Count == 0 && Impression(r) == null &&
            ProfileTimeline.Perception(book, r, "sol", "liv") == null),
            "Unreceived words, hearsay, a concealed identity or an incomplete delivery confer no personal history.");
        var publicBook = Room(witness: true);
        var publicStart = StoryEngine.Start(publicBook);
        var seen = CharacterDialogue.Speak(publicBook, publicStart, "liv", "I will hurt you.", null).State;
        Check.That(ProfileTimeline.Episodes(publicBook, seen, "liv", "sol").Single(e => e.Kind == "pressure")
                .Witnesses.Contains("kim") && ProfileTimeline.Perception(publicBook, seen, "kim", "sol") == null &&
            ProfileTimeline.Episodes(publicBook, seen, "kim", "sol").Count == 0,
            "A confirmed overhearer belongs in the audience and cannot adopt somebody else's personal grievance.");
        var first = StoryEngine.Apply(book, opening, "q7");
        var second = StoryEngine.Apply(book, first, "r8");
        var concerns = Recall(second).Where(e => e.Kind == "concern").ToArray();
        Check.That(concerns is [{ Revision: 2 }, { Revision: 1 }] && concerns[0].Strength > concerns[1].Strength &&
            Recall(StoryEngine.Apply(book, opening, "r8")).Single(e => e.Kind == "concern").Strength == concerns[1].Strength &&
            Recall(second with { CharacterMemories = [] }).Count == 0,
            "Comparable witnessed disappointments are more salient. A missed first decision supplies no reinforcement.");
        ChangingIdentity(book, threatened);
        SeparateLedger();
        Initiative();
        Console.WriteLine("Passed emotional episodes, audience, private perception, objectives, initiative, repair and reload.");
    }

    private static async Task AllTraitsAsync(BookEdition book, Reading delivered)
    {
        // Test the carrier, not literary quality. Each synthetic score travels
        // through a real exchange, with identical words for every key.
        var catalog = ProfileCharacteristic.Defaults;
        var catalogKeys = catalog.Select(t => t.Key).ToArray();
        Check.That(ProfileTimeline.ObservableTraits.SequenceEqual(catalogKeys) &&
            catalogKeys.Distinct().Count() == catalogKeys.Length,
            "The importer and the exchange reader must share the entire vocabulary.");
        var sources = catalog.Select(t => new ProfilePoint("liv", t.Directed ? "sol" : null, t.Key,
            1, 0, 68, true, "Unpublished note.")).ToArray();
        var edition = book.WithProfileBaseline(sources);
        var initial = delivered with { ProfileEdits = null };
        foreach (var group in catalog.Chunk(4))
        {
            var result = await ExchangeAnalysis.ObserveAsync(edition, initial, new Observation((_, reply) =>
                group.Select((t, i) => new ExpressedTrait(t.Key, 17 + 20 * i, 73, reply)).ToArray()), default);
            var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(result))!;
            var actual = ProfileTimeline.Active(edition, restored, "liv", "sol");
            Check.That(ProfileTimeline.ObservedTraits(edition, restored, "sol", "liv").ToHashSet()
                    .SetEquals(group.Select(t => t.Key)) &&
                ProfileTimeline.ObservedTraits(edition, restored, "liv", "sol").Count == 0 &&
                ProfileTimeline.ObservedTraits(edition, restored, "kim", "liv").Count == 0 &&
                ProfileTimeline.ObservedTraits(edition, initial, "sol", "liv").Count == 0,
                "Only the listener in this reading receives the cited evidence.");
            foreach (var (i, t) in group.Index())
            {
                var perception = ProfileTimeline.Perception(edition, restored, "sol", "liv", t.Key);
                Check.That(perception is { Confidence: 73, SampleCount: 1 } && perception.Expressed == 17 + 20 * i &&
                    perception.Perceived == perception.Expressed &&
                    (t.Directed ? actual.Directed(t.Key) : actual.Personal(t.Key)) == 68 &&
                    (t.Directed ? actual.Personal(t.Key) : actual.Directed(t.Key)) == null,
                    $"A saved {t.Key} expression cannot rewrite its actual value or scope.");
                if (t.RequiresExplicitEvidence)
                    Check.That(!ProfileTimeline.ValidObservations("Hello", "Some words", [new(t.Key, 58, 95, "words")]),
                        $"A fragment cannot support {t.Key}.");
            }
        }
        var stale = await ExchangeAnalysis.ObserveAsync(edition, initial, new Observation((_, _) =>
            [new("trust", 98, 91, "This was never said.")]), default);
        Check.That(ReferenceEquals(stale, initial), "Reject unattested lines without mutating the reading.");
        Console.WriteLine($"Passed {catalog.Count(t => !t.Directed)} personal and {catalog.Count(t => t.Directed)} directed traits through citation, isolation and reload.");
    }

    private static void ChangingIdentity(BookEdition book, Reading threatened)
    {
        BookEdition WithOwners(string later) => book.WithProfileIdentities(
            new Dictionary<string, IReadOnlyDictionary<int, string>>
            {
                ["liv"] = new Dictionary<int, string> { [1] = "north", [2] = later, [3] = "north" }
            });
        var changed = WithOwners("south");
        var continuing = WithOwners("north");
        var after = StoryEngine.Apply(book, threatened, "w2") with
        {
            ProfileEdits = [
                new("liv", null, "attention", 1, 0, 85, Duration: ProfileDuration.FromHere),
                new("liv", "sol", "contempt", 1, 0, 95),
                new("sol", "liv", "loyalty", 1, 0, 71),
                new("sol", null, "patience", 1, 0, 54),
                new("liv", null, "attention", 2, 0, 23),
                new("liv", null, "attention", 4, 0, 41)]
        };
        var state = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(after))!;
        var observer = ProfileTimeline.Active(changed, state, "liv", "sol");
        var actor = ProfileTimeline.Active(changed, state, "sol", "liv");
        var original = ProfileTimeline.Active(continuing, state, "liv", "sol");
        Check.That(observer.Personal("attention") == 23 && observer.Directed("contempt") == null &&
            actor.Directed("loyalty") == null && actor.Directed("coerciveness") == null &&
            actor.Personal("patience") == 54 && original.Directed("contempt") == 95 &&
            ProfileTimeline.Active(continuing, state, "sol", "liv").Directed("coerciveness") != null &&
            ProfileTimeline.Perception(changed, state, "liv", "sol", "coerciveness") == null &&
            ProfileTimeline.Episodes(changed, state, "liv", "sol").Count == 0 &&
            ProfileTimeline.Episodes(continuing, state, "liv", "sol").Any(e => e.Kind == "pressure") &&
            ProfileTimeline.Perception(continuing, state, "liv", "sol", "coerciveness") is { Expressed: 93 } &&
            !ProfileTimeline.RecentEffects(changed, state).Any(e => e.ActorId == "liv" || e.TargetId == "liv"),
            "A different holder of a short role inherits neither endpoint's edits, delivered pressure nor impressions.");
        var curve = ProfileTimeline.Resolve(changed, state, "liv", null, "attention");
        Check.That(ProfileTimeline.Evaluate(curve, 1, 800) == 85 && ProfileTimeline.Evaluate(curve, 2, 0) == 23 &&
            ProfileTimeline.Evaluate(curve, 3, 0) == 85 && ProfileTimeline.Evaluate(curve, 4, 0) == 41 &&
            ProfileTimeline.SourcePoint(curve, 3, 0) is { Chapter: 1, Value: 85 } &&
            ProfileTimeline.SourcePoint(curve, 5, 0) == null &&
            ProfileTimeline.Evaluate(curve, 5, 0) == null &&
            ProfileTimeline.Active(book, state, "liv", "sol").Directed("contempt") == 95 &&
            ReferenceEquals(book.FindScene("pier"), changed.FindScene("pier")) &&
            !JsonSerializer.Serialize(changed).Contains("north", StringComparison.Ordinal),
            "Dated curves follow a returning identity, isolate unassigned dates and leave public roles and legacy books intact.");
    }

    private static void SeparateLedger()
    {
        var book = Room();
        book.Scenes[1] = new()
        {
            Id = "end", Location = "Bay", Title = "Second shift", Chapter = 2,
            ViewpointId = "sol", ViewpointName = "Sol", Passage = "Liv watches Sol beside a second flag.",
            People = [new() { Id = "liv", Name = "Liv", ObservesActions = true, SubjectName = "Sol" }],
            World = new() { Social = new() { Experiences = [
                new("q9", "liv", "Sol ignores the flag.") { Trust = -1 }] } },
            Actions = [
                new() { Id = "q9", Label = "Pass the flag", Passage = "Sol passes the flag.",
                    WitnessSummary = "Sol ignores the flag." },
                new() { Id = "s9", Label = "Go home", Passage = "Sol leaves.", To = "finish" }]
        };
        book.Scenes.Add(new() { Id = "finish", Location = "Home", Title = "End", Chapter = 3, Ending = true,
            ViewpointId = "sol", ViewpointName = "Sol", Passage = "The gate closes." });
        var state = StoryEngine.Start(book);
        foreach (var action in new[] { "q7", "w2", "q9" }) state = StoryEngine.Apply(book, state, action);
        var original = book.WithProfileBaseline([]);
        var dated = original.WithProfileIdentities(new Dictionary<string, IReadOnlyDictionary<int, string>>
        {
            ["liv"] = new Dictionary<int, string> { [1] = "north", [2] = "south" }
        });
        Check.That(ProfileTimeline.Active(original, state, "liv", "sol").Directed("trust") == 40 &&
            ProfileTimeline.Active(dated, state, "liv", "sol").Directed("trust") == 45 &&
            ProfileTimeline.Episodes(dated, state, "liv", "sol").Single(e => e.Kind == "concern").Chapter == 2 &&
            SocialDynamics.Attitude(state, "liv", "sol").Trust == -2,
            "The script retains its role-level ledger while only the second shift affects its holder's profile.");
    }

    private static void Initiative()
    {
        var book = Room().WithProfileBaseline([new("liv", "sol", "authority", 1, 0, 93),
            new("liv", null, "ambition", 1, 0, 87)]);
        var state = StoryEngine.Start(book);
        var goals = ProfileTimeline.Objectives(book, state, "liv", "sol");
        var waited = StoryEngine.Apply(book, state, "b7");
        var line = SocialDynamics.Transcript(waited);
        var reopened = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(waited))!;
        Check.That(goals.First().Kind == "authority" && goals.Any(g => g.Kind == "interest") &&
            line is { Response: "initiative", ActorId: "liv", SubjectId: "sol", ProfileReaction.Objective: "authority" } &&
            reopened.CharacterMemories.Any(m => m.Kind == "heard-from" && m.CharacterId == "sol" &&
                m.SubjectId == "liv" && line.Detail!.Contains(m.Item, StringComparison.Ordinal)) &&
            reopened.Facts.SequenceEqual(state.Facts) && reopened.Revision == 1 &&
            SocialDynamics.Transcript(StoryEngine.Apply(book, reopened, "b7")) == null,
            "A character can take the initiative once, through actual delivery, without committing another action.");
        var faithful = state with { Directives = [new(0, "sol", "freedom", "faithful")] };
        var crowded = Room(true).WithProfileBaseline([new("liv", "sol", "authority", 1, 0, 93)]);
        Check.That(SocialDynamics.Transcript(StoryEngine.Apply(book, faithful, "b7")) == null &&
            SocialDynamics.Transcript(StoryEngine.Apply(crowded, StoryEngine.Start(crowded), "b7")) == null,
            "Neither a faithful reading nor a public audience permits a private interjection.");
        var plain = Room().WithProfileBaseline([new("liv", "sol", "trust", 1, 0, 55)]);
        var start = StoryEngine.Start(plain);
        var after = StoryEngine.Apply(plain, start, "q7");
        var equal = start with { ProfileEdits = [new("liv", "sol", "trust", 1, 0, 50)] };
        Check.That(ProfileTimeline.Active(plain, after, "liv", "sol").Value("trust") ==
            ProfileTimeline.Active(plain, equal, "liv", "sol").Value("trust") &&
            ProfileTimeline.Objectives(plain, after, "liv", "sol").Any(g => g is { Kind: "boundary", FromRevision: 1 }) &&
            !ProfileTimeline.Objectives(plain, equal, "liv", "sol").Any(g => g.Kind == "boundary") &&
            SocialDynamics.Transcript(after)?.ProfileReaction?.EpisodeRevision == 1,
            "The same trust score can have a different consequence when there is a specific witnessed incident.");
    }

    internal static BookEdition Room(bool witness = false)
    {
        var people = new List<ScenePerson> { new() { Id = "liv", Name = "Liv", CanConverse = true, HearsSpeech = true,
            ObservesActions = true, SubjectName = "Sol" } };
        if (witness) people.Add(new() { Id = "kim", Name = "Kim", HearsSpeech = true, SubjectName = "Sol" });
        return new()
        {
            Id = "harbour", Edition = "1.0", Title = "The crossing", FormatVersion = BookEdition.DeliberationFormat,
            Description = "A pier.", Author = "Writer", Cover = "cover.jpg", StartScene = "pier",
            NarrativeStyle = new() { Tense = "Present", Perspective = "Third", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Characters = [new() { Id = "sol", Name = "Sol" }, new() { Id = "liv", Name = "Liv" },
                new() { Id = "kim", Name = "Kim" }],
            Scenes = [
                new() { Id = "pier", Chapter = 1, Location = "Pier", Title = "Winch", ViewpointId = "sol",
                    ViewpointName = "Sol", People = people, Passage = "Liv stands beside Sol at the winch.",
                    World = new() { Social = new() { Experiences = [
                        new("q7", "liv", "Sol ignores the flag.") { Trust = -1 },
                        new("r8", "liv", "Sol ignores the bell.") { Trust = -1 }] } },
                    Actions = [
                        new() { Id = "b7", Label = "Wait for an answer", Passage = "Sol waits.", Minutes = 1 },
                        new() { Id = "q7", Label = "Pass the flag", Passage = "Sol passes the flag.",
                            WitnessSummary = "Sol ignores the flag." },
                        new() { Id = "r8", Label = "Pass the bell", Passage = "Sol passes the bell.",
                            WitnessSummary = "Sol ignores the bell." },
                        new() { Id = "w2", Label = "Leave", Passage = "Sol leaves.", To = "end" }] },
                new() { Id = "end", Location = "Bay", Title = "End", Chapter = 2, Ending = true,
                    ViewpointId = "sol", ViewpointName = "Sol", Passage = "The wind fills the sail." }
            ]
        };
    }
}
