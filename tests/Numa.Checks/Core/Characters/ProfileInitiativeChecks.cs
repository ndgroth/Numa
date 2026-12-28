using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileInitiativeChecks
{
    private const string Topic = "lock gate";
    private const string Question = "Is the lock gate open?";
    private const string Evidence = "The notice says the gate is open.";

    internal static void Run()
    {
        static Reading Say(BookEdition book, Reading state, string words) =>
            CharacterDialogue.Speak(book, state, "ren", words, null).State;
        static Reading Enter(BookEdition book, int times = 2, bool decline = false)
        {
            var state = StoryEngine.Start(book);
            for (int i = 0; i < times; i++) state = Say(book, state, "Thank you.");
            if (decline) state = Say(book, state, "No thank you.");
            return StoryEngine.Apply(book, state, "q4");
        }
        static string? Selected(Reading state) =>
            state.Events.SingleOrDefault(e => e.Outcome == EventOutcome.Applied)?.RuleId;
        var book = Locks();
        Reading Finish(Reading prior, string id = "u9") => StoryEngine.Apply(book, prior, id);
        var start = Enter(book);
        var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(start))!;
        var rules = book.Plans["t3"].ToArray();
        Check.That(start.Events is [{ Outcome: EventOutcome.Pending }] &&
            rules[0].Initiative!.Score(book, rules[0], saved) == rules[1].Initiative!.Score(book, rules[1], saved) &&
            ProfileTimeline.Intentions(book, saved, "ren", "kit").Any(p => p is { Kind: "reciprocate", Status: "pending" }) &&
            ProfileTimeline.Forecasts(book, saved, "ren", "kit").Any(f => f is { Expected: "Thanks", Samples: 2 }),
            "The investigator personally received both earlier exchanges and faces a genuine tie.");

        var asked = Finish(saved);
        Check.That(Selected(asked) == "b2" && Selected(Finish(start, "x8")) == "b2" &&
            Selected(Finish(Finish(start, "v1"), "w3")) == "b2" &&
            asked.SocialHistory.Count(c => c.Kind == "consultation" && c.ActorId == "ren" &&
                c.SubjectId == "kit" && c.Key == Topic && c.Response == "unanswered") == 1 &&
            !asked.CharacterMemories.Any(m => m.CharacterId == "ren" && m.Item == Evidence) &&
            !asked.Facts.Contains("permit") && !start.SocialHistory.Any(c => c.Kind == "consultation"),
            "The authored inquiry reaches the chosen source exactly once, with no free answer, on split, long and reloaded turns.");
        var skipped = Enter(book, 0);
        Check.That(Selected(Finish(skipped)) == "a1" && Selected(Finish(Enter(book, 1))) == "a1" &&
            Selected(Finish(Enter(book, decline: true))) == "a1" &&
            !Finish(skipped).SocialHistory.Any(c => c.Kind == "consultation"),
            "The published first option wins without a repeated pattern, or after a later refusal.");

        var missing = saved with { CharacterMemories = saved.CharacterMemories.Where(m =>
            m.Revision != 1 || m.CharacterId != "ren" || m.Kind != "heard-from").ToList() };
        var rumour = saved with { CharacterMemories = saved.CharacterMemories.Select(m =>
            m.CharacterId == "ren" && m.Kind == "heard-from" ? m with { ReportedBy = "pat" } : m).ToList() };
        var alias = saved with { ExperienceHistory = [new(saved.Revision, saved.Minute, "dock", "ren",
            "identity", "identity", "alias", "Visitor") { SubjectId = "kit" }] };
        var faithful = saved with { Directives = [new(saved.Revision, "pat", "freedom", "faithful")] };
        var disabled = saved with { ProfileInfluences = [new("ren", "kit", true)] };
        var tried = saved with { SocialHistory = [..saved.SocialHistory,
            new(saved.Revision, "dock", Topic, "ren", "kit", "consultation") { Minute = saved.Minute, Response = "unanswered" }] };
        foreach (var origin in new[] { missing, rumour, alias, faithful, disabled, tried })
            Check.That(Selected(Finish(origin)) == "a1", "Missing evidence, identity or permission cannot promote a contact.");
        var answered = saved with { CharacterMemories = [..saved.CharacterMemories,
            new("ren", "ren", "account-observed", Evidence, "dock", saved.Revision)
                { Topic = Topic, ObservedAt = saved.Minute }] };
        Check.That(Selected(Finish(answered)) == null && !Finish(answered).SocialHistory.Any(c => c.Kind == "consultation"),
            "A closed inquiry cannot be reopened by a relationship.");
        var controlled = Finish(saved, "s5");
        Check.That(controlled.Events is [{ Outcome: EventOutcome.Cancelled }] &&
            !controlled.SocialHistory.Any(c => c.Kind == "consultation"),
            "The reader taking the investigator's role retains control at the decision boundary.");
        foreach (var other in new[] { Locks(priority: 12), Locks(requiresPermit: true), Locks(late: true),
            Locks(enabled: false), Locks(wall: true) })
            Check.That(Selected(StoryEngine.Apply(other, Enter(other), "u9")) == "a1",
                "The tie breaker cannot outweigh priority, grant access, or reuse an expired or disabled intention.");
        Console.WriteLine("Passed private initiative ties, unanswered inquiries, authority, timing, masks and reload.");
    }

    private static BookEdition Locks(int priority = 10, bool requiresPermit = false, bool late = false, bool enabled = true,
        bool wall = false)
    {
        static ScenePerson Person(string id, string name) =>
            new() { Id = id, Name = name, CanConverse = true, HearsSpeech = true, ObservesActions = true };
        var inspect = new StoryEventRule("a1", null, "ren", "dock", "Check the notice.")
        {
            PlanId = "t3", OnEntry = ["dock"], Delay = 3, Evidence = Evidence,
            Initiative = new(priority) { Inquiry = new(Topic, Question) { Sense = "sight", Observation = Evidence } }
        };
        var book = new BookEdition
        {
            Id = "locks", Title = "The lock", Edition = "1.0", FormatVersion = BookEdition.DeliberationFormat,
            Description = "A canal.", Author = "Author", Cover = "cover.png", StartScene = "shed",
            NarrativeStyle = new() { Tense = "Present", Perspective = "Third", Tone = "Quiet" },
            Characters = [new() { Id = "kit", Name = "Kit" }, new() { Id = "ren", Name = "Ren" }, new() { Id = "pat", Name = "Pat" }],
            IncidentalPolicy = new(), Facts = [new() { Id = "permit", Kind = "condition", Label = "The office is open." }],
            EventRules = [inspect, inspect with { Id = "b2", Intention = "Consult Kit.",
                Requires = requiresPermit ? ["permit"] : [],
                Initiative = new(10) { Inquiry = new(Topic, Question) { SourceId = "kit" } } }],
            Scenes = [
                new() { Id = "shed", Title = "The shed", Location = "Shed", Chapter = 1, ViewpointId = "kit",
                    ViewpointName = "Kit", Passage = "Kit meets Ren in the shed.", People = [Person("ren", "Ren")],
                    Actions = [new() { Id = "q4", Label = "Follow Pat", Passage = "Pat goes down to the dock.", Minutes = late ? 8 * 1440 : 0, To = "dock" }] },
                new() { Id = "dock", Title = "The dock", Location = "Dock", Chapter = late ? 8 : 2, ViewpointId = "pat",
                    ViewpointName = "Pat", Passage = Evidence + (wall ? " A wall separates the two workers." : ""),
                    People = [Person("ren", "Ren"), Person("kit", "Kit")],
                    World = wall ? new() { Social = new() { Attention = [
                        new("kit", "A wall separates the two workers.") { SpeakerId = "ren", Barrier = "wall" }] } } : null,
                    Actions = [new() { Id = "v1", Label = "Check a knot", Passage = "Pat checks a knot.", Minutes = 1 },
                        new() { Id = "w3", Label = "Check a line", Passage = "Pat checks a line.", Minutes = 2 },
                        new() { Id = "u9", Label = "Secure the boat", Passage = "Pat secures the boat.", Minutes = 3 },
                        new() { Id = "x8", Label = "Coil the cable", Passage = "Pat coils the cable.", Minutes = 10 },
                        new() { Id = "s5", Label = "Follow Ren", Passage = "Ren enters the office.", Minutes = 3, To = "office" }] },
                new() { Id = "office", Title = "The office", Location = "Office", Chapter = late ? 8 : 2,
                    ViewpointId = "ren", ViewpointName = "Ren", Passage = "Ren opens a ledger.", Ending = true }]
        };
        return enabled ? book.WithProfileBaseline([]) : book;
    }
}
