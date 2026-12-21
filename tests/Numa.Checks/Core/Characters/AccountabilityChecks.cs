using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class AccountabilityChecks
{
    internal static void Run()
    {
        const string request = "Please light the lamp.";
        const string evidence = "Ren can light the lamp.";
        const string actor = "clerk", debtor = "protagonist";
        var book = new BookEdition
        {
            Id="harbour", Edition="1.0", FormatVersion=25, Title="Crossing", Description="A crossing",
            Author="Writer", Cover="cover.png", StartScene="desk", IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
            Facts=[new() { Id="lit", Kind="event", Label="The lamp is lit." }],
            Scenes=[new()
            {
                Id="desk", ViewpointName="Tay", Location="Wharf", Title="Desk", Passage=evidence,
                People=[new() { Id=actor, Name="Ren", CanConverse=true, HearsSpeech=true, ObservesActions=true }],
                Actions=[
                    new() { Id="ask", Label="Ask Ren to light the lamp", Passage=$"“{request}”", Audible=true,
                        Speech=[new(0,request.Length+2,debtor)] },
                    new() { Id="stay", Label="Wait by the desk", Passage="I wait.", Minutes=5 }]
            }],
            EventRules=[new("help", new("desk","ask"), actor, "desk", "Light the lamp for the crossing.")
            {
                Delay=2, Evidence=evidence, Add=["lit"],
                Initiative=new(30) { Request=new(request) { DeclineAfterBreach=true } }
            }]
        };
        var initial = StoryEngine.Start(book);
        var scene = book.Scenes[0];
        var spoken = StoryEngine.Apply(book,initial,"ask");
        var heard = spoken.Turns[^1];
        var appeal = book.EventRules[0].Initiative!.Request!;
        Check.That(spoken.Events.Count == 1 && appeal.Heard(scene,spoken,actor,heard) &&
            !appeal.Heard(scene,spoken,actor,heard with { Speech = null }) &&
            !appeal.Heard(scene,spoken,actor,heard with { Speech = [new(0,request.Length+2,actor)] }) &&
            !appeal.Heard(scene,spoken,actor,heard with { Speech = [new(0,request.Length+2,debtor) { Delivery="whisper" }] }),
            "an audible request needs attributed speech heard in full, even without a witness summary");
        Reading Tell(Reading from, string words) => CharacterDialogue.Speak(book,from,actor,words,null).State;
        var offered = Tell(initial, "I will check the gate within 10 minutes.");
        var accepted = Negotiations.Hear(book,scene,offered,actor,debtor,"I accept.");
        Check.That(Negotiations.Known(accepted,actor).Single().Status=="accepted","the lamp request follows a promise");
        bool Helped(Reading from)
        {
            var pending = StoryEngine.Apply(book,from,"ask");
            var resumed = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(pending))!;
            var result = StoryEngine.Apply(book,resumed,"stay");
            Check.That(result.Events is [{ Outcome: EventOutcome.Applied or EventOutcome.Cancelled }],
                "the character reached a decision");
            return result.Facts.Contains("lit");
        }

        var late = accepted with { Minute=11 };
        var unverified = Negotiations.Expire(late,scene.Id,late.Minute);
        var witnessed = Negotiations.Expire(late,scene.Id,late.Minute,scene);
        Check.That(Helped(unverified) && !Helped(witnessed), "only a witnessed lapse can block a later request");
        foreach (var admission in new[] { "I forgot.", "I refuse to do it.", "I broke my promise." })
        {
            var admitted = Tell(accepted,admission);
            var contradicted = Tell(admitted,"I kept my promise.");
            Check.That(!Helped(admitted) && !Helped(contradicted) &&
                new InitiativeRequest(request).WillConsider(contradicted,actor,debtor) &&
                !Negotiations.HasKnownBreach(contradicted,"other",debtor) &&
                !Negotiations.HasKnownBreach(contradicted,debtor,actor),
                "a later denial cannot erase the admission or transfer it to another relationship");
        }
        var receipt = accepted.SocialHistory.Last(c => c.Promise != null);
        Reading Outcome(string status) => accepted with { SocialHistory=[..accepted.SocialHistory,
            receipt with { Promise=receipt.Promise! with { Status=status }, Response=status }] };
        foreach (var status in new[] { "prevented","fulfilled","released","declined","expired","disputed","claimed" })
            Check.That(Helped(Outcome(status)), "no evidence of a breach from " + status);
        Check.That(!Helped(Tell(Outcome("prevented"),"I have kept my promise.")),
            "a provably false claim after prevention is a separate choice");
        Console.WriteLine("Passed voluntary help after verified breaches, unconfirmed deadlines and innocent prevention.");
    }
}
