using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileKnowledgeChecks
{
    private const string Topic = "the red gate";
    private const string Notice = "The red gate is open.";
    private const string Secret = "The private meeting is in Hangar Seven.";

    private static BookEdition Yard(bool third=false)
    {
        static ScenePerson Worker(string id, string name) =>
            new() { Id = id, Name = name, CanConverse = true, HearsSpeech = false };
        static StoryEventRule Inform(string id, string other) => new(id, null, "ana", "yard", "Pass on the notice.")
        {
            PlanId = "p9", OnEntry = ["yard"], Delay = 3, Evidence = Notice, Topic = Topic, Permanent = true,
            Initiative = new(8) { Relay = new(other) }
        };
        var book = new BookEdition
        {
            Id = "airfield", Edition = "1.0", Title = "Evening shift", FormatVersion = BookEdition.DeliberationFormat,
            Author = "Author", Description = "An airfield.", Cover = "cover.png", StartScene = "yard",
            NarrativeStyle = new() { Tense = "Present", Tone = "Quiet", Perspective = "Third" },
            IncidentalPolicy = new(),
            Characters = [new() { Id = "ana", Name = "Ana" }, new() { Id = "bo", Name = "Bo" },
                new() { Id = "cy", Name = "Cy" }, new() { Id = "di", Name = "Di" }],
            EventRules = [
                new("watch", null, "ana", "yard", "Read the notice.")
                {
                    OnEntry = ["yard"], Delay = 1, Permanent = true, Evidence = Notice, Topic = Topic,
                    Initiative = new(8) { Inquiry = new(Topic, "Which gate?") { Observation = Notice, Sense = "sight" } }
                },
                Inform("a8", "bo"), Inform("b2", "cy"),
                new("z3", null, "di", "yard", "Ask a colleague.")
                {
                    OnEntry = ["yard"], Delay = 5, Permanent = true, Evidence = Notice, Topic = Topic,
                    Initiative = new(8) { Inquiry = new(Topic, "Which gate?") { SourceId = "cy" } }
                }],
            Scenes = [
                new() { Id = "yard", Chapter = 1, Title = "Notice", Location = "Apron", Passage = Notice,
                    ViewpointName = "Sam", People = [Worker("ana", "Ana"), Worker("bo", "Bo"),
                        Worker("cy", "Cy"), Worker("di", "Di")],
                    Actions = [new() { Id = "walk", Label = "Walk to the fence", Passage = "Sam walks.", Minutes = 1 },
                        new() { Id = "rest", Label = "Take a seat", Passage = "Sam sits.", Minutes = 2 },
                        new() { Id = "go", Label = "Go home", Passage = "Sam leaves.", To = "home" }] },
                new() { Id = "home", Chapter = 2, Title = "Home", Location = "Home",
                    ViewpointName = "Sam", Passage = "The light goes out.", Ending = true }]
        };
        if (third)
        {
            book.Characters.Add(new(){Id="eve",Name="Eve"});
            book.Scenes[0].People.Add(Worker("eve","Eve"));
            book.EventRules.Insert(2,Inform("v16","eve"));
        }
        book.Validate();
        return book.WithProfileBaseline([
            new("ana", "bo", "trust", 1, 0, 25, true),
            new("ana", "cy", "trust", 1, 0, 85, true)]);
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    internal static void Run()
    {
        var book = Yard();
        Reading Advance(Reading s) => StoryEngine.Apply(book, s, "rest");
        var first = StoryEngine.Apply(book, StoryEngine.Start(book), "walk");
        var chosen = Advance(Reload(first));
        var after = Advance(Reload(chosen));
        var alternative = Advance(first with { ProfileEdits = [new("ana", "cy", "trust", 1, 0, 10, true)] });
        Check.That(ProfileTimeline.Knowledge(book, first, "ana") is [{ Truth: "verified", Basis: "Direct observation" }] &&
            ProfileTimeline.Transmissions(book, first, "ana").Count == 0 &&
            ProfileTimeline.Transmissions(book, chosen, "ana") is [{ Kind: "report", RecipientId: "cy" }] &&
            ProfileTimeline.Transmissions(book, alternative, "ana") is [{ Kind: "report", RecipientId: "bo" }],
            "A sender can prefer a trusted peer for two equally eligible reports. The other reading retains the published order.");
        var onward = ProfileTimeline.Transmissions(book, after, "cy", "di");
        var chain=ProfileTimeline.InformationPaths(book,Reload(after),"di");
        var larger=Yard(true);
        var three=StoryEngine.Apply(larger,StoryEngine.Apply(larger,StoryEngine.Start(larger),"walk"),"rest");
        Check.That(ProfileTimeline.Transmissions(larger,three,"ana") is [{RecipientId:"cy"}] &&
            !ProfileTimeline.NeedsQualification(book,after,"di","cy","Did the boat arrive?") &&
            ProfileTimeline.Projects(book,after,"di","cy").Any(p=>p is {Goal:"resolve a question",Status:"completed"}),
            "A character should select an eligible trusted contact, follow up a verified answer and ignore unrelated hearsay.");
        Check.That(chain is [{Steps:[{ From:"ana",To:"cy" },{ From:"cy",To:"di" }],Status:"in use"}] &&
            ProfileTimeline.InformationPaths(book,Advance(alternative),"di").Count==0 &&
            !JsonSerializer.Serialize(chain).Contains(Notice,StringComparison.Ordinal),
            "Information propagation requires every delivery and must omit private wording.");
        Check.That(onward is [{ SenderId: "cy", RecipientId: "di", Kind: "answer", Status: "in use" }] &&
            ProfileTimeline.Transmissions(book, Reload(after), "cy", "di").SequenceEqual(onward) &&
            ProfileTimeline.Knowledge(book, after, "di") is [{ SourceId: "cy", Truth: "unknown", Sources: 1 }] &&
            KnowledgeHistory.Preferred(after, "di", Topic)?.Item == Notice &&
            KnowledgeHistory.Preferred(Advance(alternative), "di", Topic) == null,
            "The recipient's later answer depends on the transfer. Repetition adds no independent confirmation.");
        var belief = ProfileTimeline.Knowledge(book, after, "ana").Single();
        Check.That(belief.Holders.Contains("di") && belief.KnownRecipients.SequenceEqual(["cy"]) &&
            ProfileTimeline.Active(book, chosen, "cy", "ana").Directed("familiarity") > 0 &&
            ProfileTimeline.Active(book, chosen, "cy", "ana").Directed("affection") == null,
            "The inspector can distinguish other holders from the sender's receipts. Hearing news alone supplies no warmth.");

        var lost = chosen with { CharacterMemories = chosen.CharacterMemories
            .Where(m => m.Kind != "heard-from" || m.CharacterId != "cy").ToList() };
        var hidden = first with { CharacterMemories = first.CharacterMemories.Select(m =>
            m.CharacterId == "ana" ? m with { Confidential = true, Item = Secret } : m).ToList() };
        var disclosure = ProfileTimeline.Knowledge(book, hidden, "ana");
        Check.That(ProfileTimeline.Transmissions(book, lost, "ana").Count == 0 &&
            ProfileTimeline.Knowledge(book, lost, "cy").Count == 0 &&
            disclosure is [{ Confidential: true, SourceId: null, Disclosure: "protected", Holders.Count: 0 }] &&
            !JsonSerializer.Serialize(disclosure).Contains(Secret, StringComparison.Ordinal) &&
            ProfileTimeline.Transmissions(book, Advance(hidden), "ana").Count == 0,
            "An absent spoken delivery or confidential account cannot supply a public report.");
        Console.WriteLine("Passed observer knowledge, secret protection, directed peer selection, verified reports and later evidence.");
    }
}
