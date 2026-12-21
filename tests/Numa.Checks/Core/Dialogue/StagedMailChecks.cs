using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class StagedMailChecks
{
    private const string Note = "The north gate opens at dawn.";
    private const string Desk = "The clerk sorts the post.";
    private const string Sender = "protagonist", Clerk = "ren", Third = "lee";

    private static BookEdition Fixture(string? confidence = null, bool decline = false, bool ignore = false,
        int? validFor = null, string wording = Note)
    {
        var reply = confidence == null ? "I will be there." : decline ? "I cannot agree." : "I agree.";
        var book = new BookEdition
        {
            Id = "morning", FormatVersion = 25, Edition = "1.0", Title = "Morning post", Author = "Writer",
            Cover = "cover.png", Description = "A note before dawn.", StartScene = "gate", IncidentalPolicy = new(),
            NarrativeStyle = new() { Tense = "Present", Perspective = "First person", Tone = "Quiet" },
            Facts = [new() { Id = "active", Kind = "condition", Label = "The notice remains in force." }],
            Scenarios = [new() { Id = "office", Scene = "office", Title = "Office" },
                new() { Id = "pier", Scene = "pier", Title = "Pier" }],
            Scenes = [
                new() { Id = "gate", Title = "Gate", ViewpointName = "Jo", Location = "Gate", Passage = wording,
                    Actions = [new() { Id = "post", Label = "Mail the notice", Passage = wording, Add = ["active"],
                        Message = new("note", "send", wording) { Channel = "letter", RecipientId = Clerk, Topic = "gate",
                            Text = wording, ReadReceipt = true, Confidence = confidence, ValidForMinutes = validFor } },
                        new() { Id = "withdraw", Label = "Withdraw the request", Passage = "I cancel the request.", Remove = ["active"] }] },
                new() { Id = "office", Title = "Office", Location = "Office", ViewpointId = Clerk, ViewpointName = "Ren",
                    Passage = Desk, People = [new() { Id = Sender, Name = "Jo" }], Actions = [
                        new() { Id = "open", Label = "Open the letter", Passage = "I open the envelope.", Message = new("note", "read", Desk) },
                        new() { Id = "study", Label = "Study the note", Passage = "I read it carefully.", Message = new("note", "understand", Desk) },
                        new() { Id = "ignore", Label = "Leave it alone", Passage = "I set it aside.", Message = new("note", "ignore", Desk) },
                        new() { Id = "reply", Label = "Send an answer", Passage = reply,
                            Message = new("answer", "answer", Desk) { Channel = "text", RecipientId = Sender, Topic = "gate",
                                SourceId = "note", Text = reply, Confidence = confidence == null ? null : decline ? "decline" : "accept" } },
                        new() { Id = "pass", Label = "Pass the news to Lee", Passage = "I post a copy.",
                            Message = new("copy", "forward", Desk) { Channel = "letter", RecipientId = Third,
                                SourceId = "note", Confidence = confidence == "private" ? "betray" : confidence } },
                        new() { Id = "work", Label = "Carry on", Passage = "I go back to work." }] },
                new() { Id = "pier", Title = "Pier", Location = "Pier", ViewpointId = Third, ViewpointName = "Lee",
                    Passage = "I check the tide.", Actions = [new() { Id = "check", Label = "Check again", Passage = "The tide turns." }] }
            ]
        };
        void Plan(int minute, string step) => book.EventRules.Add(new("at-" + minute, new("gate", "post"),
            Clerk, "office", "Handle the letter.")
        {
            Delay = minute, Evidence = Desk, Maintain = ["active"],
            Initiative = new(5) { MessageId = "note", ResponseId = step }
        });
        Plan(1, "open");
        Plan(2, ignore ? "ignore" : "study");
        Plan(3, confidence == null ? "pass" : "reply");
        Plan(4, confidence == null ? "reply" : "pass");
        Plan(5, "reply");
        return book;
    }

    private static Reading Wait(BookEdition book, Reading state, int minutes) =>
        PhysicalItems.Wait(book, state, $"wait {minutes} minutes")!.Value.State;

    private static void SelectiveSharing()
    {
        static Reading Handle(BookEdition book, string target, int minute = 0, int loyalty = 0)
        {
            var state = StoryEngine.Apply(book, StoryEngine.Start(book), "post");
            var opinion = new SocialChange(state.Revision, "office", "trust", Clerk, target, "reaction")
                { Minute = minute, Attitude = new(Suspicion: 3, Loyalty: loyalty) };
            return Wait(book, state with { SocialHistory = [..state.SocialHistory, opinion] }, 6);
        }

        var book = Fixture("anonymous");
        var withheld = Handle(book, Sender);
        var quiet = Handle(book, Third);
        bool Available(Reading state, string action) =>
            StoryEngine.Available(book, state with { SceneId = "office" }).Any(a => a.Id == action);
        Check.That(Correspondence.Confidence(withheld, "note", Clerk) == "pending" &&
            Correspondence.Latest(withheld, "answer") == null && Available(withheld, "reply") &&
            Correspondence.Confidence(Handle(Fixture("private", decline: true), Sender), "note", Clerk) == "declined",
            "distrust can withhold an automatic promise without blocking a refusal or a reader's decision");
        Check.That(Correspondence.Confidence(quiet, "note", Clerk) == "accepted" &&
            Correspondence.Latest(quiet, "copy") == null && Available(quiet, "pass") &&
            Correspondence.Latest(Handle(book, Third, loyalty: 1), "copy") != null &&
            Correspondence.Latest(Handle(book, Third, minute: 5), "copy") != null,
            "the intended recipient's standing at the time of forwarding matters independently of the writer's");
        Check.That(Correspondence.Latest(Handle(Fixture("anonymous", validFor: 4), Third, loyalty: 3), "copy") == null &&
            Correspondence.Latest(Handle(Fixture("anonymous", validFor: 5), Third, loyalty: 3), "copy") != null &&
            Correspondence.Latest(Handle(Fixture("anonymous", wording: Note + " — JO."), Third, loyalty: 3), "copy") == null,
            "an anonymous copy needs a current tip and wording that omits its writer");
    }

    internal static Task RunAsync()
    {
        SelectiveSharing();
        var book = Fixture();
        var posted = StoryEngine.Apply(book, StoryEngine.Start(book), "post");
        var opened = Wait(book, posted, 1);
        var read = Wait(book, JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(opened))!, 1);
        Check.That(Correspondence.Status(opened, "note", Clerk) == "read" &&
            Correspondence.Status(read, "note", Clerk) == "understood" &&
            Correspondence.Status(read, "note", Sender) == "read" &&
            Correspondence.Status(read, "answer", Sender) == null,
            "opening, understanding and answering can occur at different times across a reload");
        foreach (var done in new[] { Wait(book, read, 5), Wait(book, posted, 7) })
        {
            Check.That(done.CharacterMemories.Count(m => m.CharacterId == Clerk && m.Item == Note) == 1 &&
                done.SocialHistory.Count(c => c.Message?.RecipientStatus == "read") == 1 &&
                done.SocialHistory.Single(c => c.Message is { Id: "copy", SenderStatus: "sent" }).Minute == 3 &&
                done.SocialHistory.Single(c => c.Message is { Id: "answer", SenderStatus: "sent" }).Minute == 4 &&
                Correspondence.Status(done, "answer", Sender) == "delivered",
                "one understanding, one forward and one later reply through a single or split wait");
        }
        var stopped = Wait(book, StoryEngine.Apply(book, read, "withdraw"), 4);
        Check.That(Correspondence.Status(stopped, "note", Clerk) == "understood" &&
            Correspondence.Status(stopped, "copy", Third) == null && Correspondence.Status(stopped, "answer", Sender) == null,
            "withdrawing after understanding cancels the later actions");
        Reading Complete(BookEdition edition) => Wait(edition, StoryEngine.Apply(edition, StoryEngine.Start(edition), "post"), 6);
        var ignored = Complete(Fixture(ignore: true));
        Check.That(Correspondence.Status(ignored, "note", Clerk) == "ignored" &&
            !ignored.CharacterMemories.Any(m => m.Item == Note) && Correspondence.Status(ignored, "answer", Sender) == null,
            "later plans cannot reopen ignored mail");
        var accepted = Complete(Fixture("anonymous"));
        Check.That(Correspondence.Confidence(accepted, "note", Clerk) == "honoured" &&
            Correspondence.Confidence(accepted, "note", Sender) == "pending" &&
            Correspondence.Latest(accepted, "copy") is { Text: Note, RecipientStatus: "delivered" },
            "a later anonymous copy needs acceptance and keeps the writer's learning separate");
        var confidential = Fixture("private");
        var sealedResult = Complete(confidential);
        foreach (var blocked in new[] { Complete(Fixture("anonymous", decline: true)), sealedResult })
            Check.That(Correspondence.Latest(blocked, "copy") == null, "declined and private agreements bar automatic disclosure");
        Check.That(StoryEngine.Available(confidential, sealedResult with { SceneId = "office" }).Any(a => a.Id == "pass"),
            "a deliberate breach remains a separate authored decision for the reader");

        var office = book.FindScene("office")!;
        var current = Correspondence.Latest(opened, "note")!;
        var onDevice = current with { CarrierId = "locked-device" };
        var hidden = new SocialChange(opened.Revision, office.Id, "note", Clerk, Sender, "message")
            { Minute = 1, Message = onDevice };
        var detached = hidden with { Minute = 3, Message = current };
        var test = opened with { SceneId = office.Id, SocialHistory = [..opened.SocialHistory, hidden, detached] };
        var study = office.Actions.Single(a => a.Id == "study");
        Check.That(!Carriers.Eligible(book, office, test, study) &&
            Carriers.Eligible(book, office, test with { Minute = 3 }, study),
            "a later detachment cannot prematurely unlock a carrier");
        var call = hidden with { Minute = 3, Key = "call", Message = new("call", Sender, Clerk, "phone",
            "gate", Note, null, "missed", "missed") };
        test = test with { SocialHistory = [..test.SocialHistory, call] };
        Check.That(Correspondence.Status(test, "call", Clerk) == null &&
            Correspondence.Status(test with { Minute = 3 }, "call", Clerk) == "missed",
            "a missed call reaches the recipient only at its recorded minute");
        var future = detached with { Message = current with { RecipientStatus = "understood" } };
        test = test with { SocialHistory = [..test.SocialHistory, future] };
        Check.That(!Correspondence.Discoveries(office, test).Any() &&
            Correspondence.Discoveries(office, test with { Minute = 3 }).Single() == Note,
            "same-turn discoveries cannot reveal the letter before it was understood");
        Console.WriteLine("Passed staged letters, permitted forwarding, deferred answers, withdrawals, carriers and missed calls.");
        return Task.CompletedTask;
    }
}
