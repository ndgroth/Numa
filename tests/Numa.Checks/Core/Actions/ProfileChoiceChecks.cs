using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfileChoiceChecks
{
    internal static void Run()
    {
        var plain = Crossing();
        var state = StoryEngine.Start(plain);
        var original = Suggested(plain, state);
        var legal = StoryEngine.Available(plain, state).Select(a => a.Id).ToHashSet();
        Check.That(original.Length == 4 && original[0] == "b4" && !original.Contains("s8") && !legal.Contains("v2"),
            "The original order is used when a profile has no evidence.");

        static ProfilePoint Point(string trait, int value, string? target = null) =>
            new("n", target, trait, 1, 0, value, true, "Private editorial evidence.");
        BookEdition Rated(params ProfilePoint[] points) => plain.WithProfileBaseline(points);
        var curious = Rated(Point("curiosity", 90));
        var bold = Rated(Point("courage", 85));
        var reckless = Rated(Point("recklessness", 90));
        var greedy = Rated(Point("greed", 85));
        var careful = Rated(Point("recklessness", 10));
        var path = Rated(Point("greed", 60), Point("recklessness", 60));
        ActiveProfile Follow(string action) => ProfileTimeline.Active(path, StoryEngine.Apply(path, state, action), "n");
        Check.That(Follow("m5").Personal("greed") == 64 && Follow("t2").Personal("greed") == 57 &&
            Follow("q4").Personal("recklessness") == 65 && Follow("w9").Personal("recklessness") == 57 &&
            Follow("u3").Personal("greed") == 60 && Follow("g7").Personal("recklessness") == 60 &&
            ProfileTimeline.Active(path, state, "n").Personal("greed") == 60,
            "Excess and sharing move greed in opposite directions. Facing danger alone does not establish recklessness.");
        var friendly = Rated(Point("kindness", 85, "e"));
        foreach (var book in new[] { curious, bold, reckless, greedy, careful, friendly })
        {
            var suggestions = Suggested(book, state);
            Check.That(suggestions.Length == 4 && suggestions[0] == "b4" &&
                suggestions.Distinct().Count() == 4 && suggestions.All(legal.Contains) &&
                StoryEngine.Available(book, state).Select(a => a.Id).ToHashSet().SetEquals(legal) &&
                StoryEngine.ResolveCustom(book, state, "Inspect the sealed map") == null &&
                !JsonSerializer.Serialize(StoryEngine.Suggest(book, state)).Contains("Private editorial evidence"),
                "Preferences cannot grant an unavailable option, publish an assessment or remove the way forward.");
        }
        Check.That(Suggested(curious, state)[1] == "s8" && Suggested(greedy, state)[1] == "m5" &&
            Suggested(reckless, state)[1] == "q4" && Suggested(careful, state)[1] == "w9" &&
            Suggested(bold, state)[1] == "g7" && Suggested(friendly, state)[1] == "f6",
            "A specific reading distinguishes inquiry, gain, shortcuts, precautions, courage and helping a named companion.");
        var partner = Rated(Point("trust", 95, "e"));
        var conversation = StoryEngine.Suggest(partner, state).FirstOrDefault(a => a.Interaction?.Target == "e");
        Check.That(conversation != null && !original.Contains(conversation.Id) &&
            StoryEngine.ResolveCustom(partner, state, conversation.Label) == conversation.Id &&
            Suggested(Rated(Point("trust", 95, "e") with { ActorId = "e", TargetId = "n" }), state).SequenceEqual(original),
            "Trust can surface an improvised exchange only in the direction supported by this viewpoint.");

        var optedOut = state with { ProfileInfluences = [new("n", null, Disabled: true)] };
        var faithful = state with { Directives = [new(0, "n", "freedom", "faithful")] };
        Check.That(Suggested(curious, optedOut).SequenceEqual(original) &&
            Suggested(greedy, faithful).SequenceEqual(Suggested(plain, faithful)) &&
            Suggested(Rated(Point("greed", 100) with { Minute = 1 }), state).SequenceEqual(original),
            "Disabled, faithful and unreached scores leave normal ranking intact.");
        var edited = state with { ProfileEdits = [new("n", null, "greed", 1, 0, 0, true)] };
        var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(edited))!;
        Check.That(Suggested(greedy, restored).SequenceEqual(Suggested(greedy, edited)) &&
            !Suggested(greedy, restored).Contains("m5"), "Reload preserves an overriding preference.");
        var after = StoryEngine.Apply(curious, state, "p1");
        after.Turns[^1] = after.Turns[^1] with { Offered = Suggested(curious, state).ToList() };
        Check.That(Suggested(curious, after)[1] != "s8" &&
            ProfileTimeline.ExplainChoice(curious, after, "s8") is { Skipped: true, Score: 0 } &&
            StoryEngine.ResolveCustom(curious, after, "Inspect the sealed map") == "v2" &&
            StoryEngine.Apply(curious, after, "v2").Revision == after.Revision + 1,
            "A skipped suggestion loses its boost and a newly eligible action still works through normal validation.");
        var published = new PublishedBook(curious, new(), "fixture", new Dictionary<string, string>());
        var saved = MenuComposer.Local(published, state);
        Check.That(saved.Select(c => c.Id).SequenceEqual(Suggested(curious, state)) &&
            MenuComposer.Decisions(greedy, state, saved, StoryEngine.Available(greedy, state))
                .Select(c => c.Id).SequenceEqual(saved.Select(c => c.Id)),
            "The application saves the ranked menu and preserves a still-legal historical menu.");

        Check.That(!ProfileIntent.ReadLabel("Ask how much the work pays").Gain &&
            !ProfileIntent.ReadLabel("Face the window").Danger &&
            !ProfileIntent.ReadLabel("Do not ignore the warning").Reckless &&
            ProfileIntent.ReadLabel("Verify the account before signing") is { Caution: true, Reckless: false } &&
            ProfileIntent.ReadLabel("Check the lines before sailing") is { Verify: true, Caution: true } &&
            ProfileIntent.ReadLabel("Check the timetable before lunch") is { Verify: true, Caution: false } &&
            !ProfileIntent.ReadLabel("Check the list before morning").Caution &&
            ProfileIntent.ReadLabel("Add up the minutes on the route").Reasoning == ProfileIntent.Thought.Analyse &&
            ProfileIntent.ReadLabel("Look for the unlisted thalassophone").Investigate,
            "A wage question, physical orientation, negation and taking a precaution do not imply risk or greed.");
        Deliberation();
        Console.WriteLine("Passed profile ordering, independent opportunities, unavailable actions, skipped choices and reload.");
    }

    private static void Deliberation()
    {
        var plain = Crossing(new("crew", "Standing", 2, 6, [
            new("p7") { Effort = 1 }, new("p8") { Effort = 1 }, new("p9") { Effort = 3 },
            new("p0") { Effort = -2 }, new("d1") { Effort = 5 }
        ]) { InitialFatigue = 2 });
        var examples = new (string Id, string Label, string Trait, string? Target)[]
        {
            ("y1", "Calculate how long the voyage takes", "intelligence", null),
            ("y2", "Imagine another way across", "imagination", null),
            ("y3", "Use a sail as a shelter", "resourcefulness", null),
            ("y4", "Try once more to contact the harbour", "hope", null),
            ("y5", "Apply for the promotion", "ambition", null),
            ("y6", "Trick Ena into opening the gate", "manipulation", "e"),
            ("y7", "Lie to Ena about the cargo", "deception", "e"),
            ("y8", "Apologize to Ena", "remorse", null),
            ("y9", "Ask Ena for reassurance", "anxiety", null),
            ("z1", "Mourn the loss of the crew", "grief", null),
            ("z2", "Steady my breathing", "selfControl", null),
            ("z3", "Keep my promise to the crew", "honour", null),
            ("p7", "Lift the heavy anchor", "strength", null),
            ("p8", "Climb the ladder", "mobility", null),
            ("p9", "Turn the capstan", "endurance", null),
            ("p0", "Rest for a moment", "pain", null)
        };
        var actions = plain.Scenes[0].Actions;
        foreach (var sample in examples)
            actions.Add(new() { Id = sample.Id, Label = sample.Label, Passage = "The bell sounds.", Minutes = 1 });
        actions.Add(new() { Id = "d1", Label = "Hoist the dinghy", Passage = "The dinghy rises.", Minutes = 5 });
        var state = StoryEngine.Start(plain);
        foreach (var (id, _, trait, target) in examples)
        {
            var book = plain.WithProfileBaseline([new("n", target, trait, 1, 0, 100)]);
            var trace = ProfileTimeline.ExplainChoice(book, state, id);
            Check.That(Suggested(book, state)[1] == id && trace is { Score: > 0 and <= 3, Skipped: false } &&
                trace.Contributions.Any(c => c.Trait == trait && c.Value == 100 && c.TargetId == target && c.Adjustment > 0),
                $"An eligible action responds to {trait} with a matching, bounded explanation.");
        }
        var habits = plain.WithProfileBaseline(new[] { "resourcefulness", "honesty", "selfControl", "ambition", "honour" }
            .Select(t => new ProfilePoint("n", null, t, 1, 0, 50)).ToArray());
        int? After(string id, string trait) =>
            ProfileTimeline.Active(habits, StoryEngine.Apply(habits, state, id), "n").Personal(trait);
        Check.That(After("y3", "resourcefulness") == 52 && After("y5", "ambition") == 52 &&
            After("y7", "honesty") == 47 && After("z2", "selfControl") == 52 && After("z3", "honour") == 53,
            "Following through on a chosen action can reinforce or counter an existing habit.");
        var tired = plain.WithProfileBaseline([new("n", null, "energy", 1, 0, 10), new("n", null, "strength", 1, 0, 95)]);
        var effort = ProfileTimeline.ExplainChoices(tired, state, ["p0", "p9", "d1", "p7", "p8"]);
        Check.That(effort.Count == 3 && effort["p0"].Score > 0 && effort["p9"].Score < 0 && effort["p7"].Score == 0 &&
            !effort.ContainsKey("d1") && !effort.ContainsKey("p8") &&
            StoryEngine.ResolveCustom(tired, state, "Hoist the dinghy") == null &&
            StoryEngine.Apply(tired, state, "p9").BodyHistory[^1].Fatigue == 5,
            "The inspector is bounded and physical restrictions, costs and execution still use the authored body.");
        var conflicted = plain.WithProfileBaseline([
            new("n", "e", "deception", 1, 0, 95), new("n", null, "honesty", 1, 0, 95),
            new("n", null, "manipulation", 1, 0, 95), new("e", "n", "manipulation", 1, 0, 95)
        ]);
        Check.That(ProfileTimeline.ExplainChoice(conflicted, state, "y7") is { Score: 0, Contributions.Count: 2 } &&
            ProfileTimeline.ExplainChoice(conflicted, state, "y6") is { Score: 0, Contributions.Count: 0 } &&
            ProfileIntent.ReadLabel("Imagine ignoring the warning") is { Reckless: false, Danger: false } &&
            ProfileIntent.ReadLabel("Rest a hand on the rail").Effort == ProfileIntent.Exertion.None &&
            ProfileIntent.ReadLabel("Run the meeting").Effort == ProfileIntent.Exertion.None,
            "Honesty and a directed lie can conflict. Reversed relationships, imagined risks and metaphors do not count.");
        var honourable = plain.WithProfileBaseline([new("n", null, "honour", 1, 0, 90)]);
        var scene = plain.Scenes[0];
        var item = new PersonalItem(Guid.NewGuid(), "compass", "n", scene.Id);
        ProfileIntent? Offer(PersonalItem offered, string response)
        {
            var other = new ScenePerson { Id = "e", Name = "Ena", Agency = new(response, "decline") };
            var carrying = state with { PersonalItems = [offered] };
            var action = CharacterExchanges.Offer(plain, scene, carrying, offered, other, false);
            return ProfileIntent.Read(plain, scene, carrying, action);
        }
        Check.That(ProfileTimeline.ExplainChoice(honourable, state, "y7") is { Score: < 0 } &&
            ProfileIntent.ReadLabel("Break my promise").Aim == ProfileIntent.Purpose.Cheat &&
            ProfileIntent.ReadLabel("Keep the logbook").Aim == ProfileIntent.Purpose.None &&
            Offer(item with { LentBy = "e" }, "accept") is { Aim: ProfileIntent.Purpose.Honour } &&
            Offer(item, "accept") is { Share: true, Aim: ProfileIntent.Purpose.None } accepted &&
            Offer(item, "decline") == accepted,
            "Honour weighs a commitment or known loan return. A gift cannot reveal its recipient's future answer.");
    }

    private static string[] Suggested(BookEdition book, Reading state) =>
        StoryEngine.Suggest(book, state).Select(a => a.Id).ToArray();

    private static BookEdition Crossing(PhysicalProfile? body = null) => new()
    {
        Id = "crossing", Edition = "1.0", Title = "The Crossing", Author = "Writer", Cover = "cover.png",
        Description = "A river crossing.", FormatVersion = BookEdition.DeliberationFormat, StartScene = "m7",
        NarrativeStyle = new() { Perspective = "Third", Tense = "Present", Tone = "Quiet" },
        IncidentalPolicy = new(),
        Characters = [new() { Id = "n", Name = "Nori" }, new() { Id = "e", Name = "Ena" }],
        Facts = [new() { Id = "k4", Kind = "event", Label = "The case is open." }],
        Scenes = [
            new()
            {
                Id = "m7", Title = "The toll house", Location = "Bank", ViewpointId = "n", ViewpointName = "Nori",
                Chapter = 1, Passage = "Ena stands beside the warning sign. A small case rests by the till.",
                World = body == null ? null : new() { Body = body },
                People = [new() { Id = "e", Name = "Ena", CanConverse = true, HearsSpeech = true, ObservesActions = true }],
                Actions = [
                    new() { Id = "b4", Label = "Go home", Passage = "Nori leaves the river.", To = "r1" },
                    new() { Id = "p1", Label = "Open the case", Passage = "A brass catch lifts.", Add = ["k4"] },
                    new() { Id = "u3", Label = "Move the lantern", Passage = "Nori inspects a treasure.", Minutes = 1 },
                    new() { Id = "x5", Label = "Fold the cloth", Passage = "Nori folds it.", Minutes = 1 },
                    new() { Id = "s8", Label = "Investigate the thalassophone", Passage = "Nori moves closer.", Minutes = 1 },
                    new() { Id = "m5", Label = "Pocket the extra coins", Passage = "Nori closes the purse.", Minutes = 1 },
                    new() { Id = "g7", Label = "Cross the unstable bridge", Passage = "Nori steps out.", Minutes = 1 },
                    new() { Id = "q4", Label = "Ignore the warning", Passage = "Nori rushes on.", Minutes = 1 },
                    new() { Id = "w9", Label = "Take the safer path", Passage = "Nori walks east.", Minutes = 1 },
                    new() { Id = "f6", Label = "Help Ena", Passage = "Nori steadies the ladder.", Minutes = 1 },
                    new() { Id = "t2", Label = "Share the reward", Passage = "Nori divides the reward.", Minutes = 1 },
                    new() { Id = "v2", Label = "Inspect the sealed map", Passage = "The ink shines.", Requires = ["k4"] }
                ]
            },
            new() { Id = "r1", Title = "Home", Chapter = 2, Location = "Cabin", ViewpointId = "n",
                ViewpointName = "Nori", Passage = "The river is quiet.", Ending = true }
        ]
    };
}
