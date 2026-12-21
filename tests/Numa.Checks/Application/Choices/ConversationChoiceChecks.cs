using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConversationChoiceChecks
{
    internal static void Run()
    {
        var nora = new DialoguePartner("navigator", "Nora Reed", []);
        var ellis = new DialoguePartner("engineer", "Ellis Reed", []);
        var accept = new ChoiceCard("accept", "Accept Nora Reed’s offer to help Ellis Reed") { ReplyRecipientId = nora.Id };
        var decline = new ChoiceCard("decline", "Decline the offer") { ReplyRecipientId = nora.Id };
        var other = new ChoiceCard("repay", "Offer to help Nora Reed’s friend") { ReplyRecipientId = ellis.Id };
        var view = new ReadingView(Guid.NewGuid(), 2, "ferry", "Ferry", "Arrival", "Pier", 2, 10, null, false, [],
            [new("ask", "Ask Nora about the tide"), new("talk", "Talk to Nora Reed"), new("thank", "Thank Nora"), accept],
            [], [], [], [])
        {
            Contacts = [nora, ellis],
            Plans = new(NarrativeFreedom.Guided, [], [], []) { RelatedActions = [decline, accept, other] },
            SourceSegments = [new([], 2, []), new([new("Nora Reed and Ellis Reed waited.", 0)], null, [])]
        };
        static string[] Choices(ReadingView view, DialoguePartner person, int segment = 1) =>
            ReaderSubjects.ConversationChoices(view, person, segment).Select(c => c.Id).ToArray();
        Check.That(Choices(view, nora).SequenceEqual(["accept", "decline", "ask", "talk"]) &&
            Choices(view, ellis).SequenceEqual(["repay"]), "keep both earned responses first and route by recipient even when terms name another person");
        var links = ReaderSubjects.For(view, 1);
        Check.That(links["Nora"].Choices.Take(2).SequenceEqual([accept, decline]) &&
            links["Ellis"].Choices.SequenceEqual([other]),
            "a passage link does not attach another person's offer to a mentioned bystander");
        var ordinary = view with
        {
            Choices = [new("last", "Ask Reed"), new("long", "Tell Norah"), new("both", "Tell Nora about Ellis"),
                new("full", "Talk to Ellis Reed")],
            Plans = null
        };
        Check.That(Choices(ordinary, nora).Length == 0 && Choices(ordinary, ellis).SequenceEqual(["full"]),
            "avoid shared names, substrings and references to multiple people");
        var namesake = new DialoguePartner("visitor", nora.Name, []);
        var duplicate = view with { Contacts = [nora, namesake] };
        Check.That(Choices(duplicate, namesake).Length == 0 && Choices(duplicate, nora).SequenceEqual(["accept", "decline"]),
            "two people can share a name without sharing earned replies");
        Check.That(Choices(view, nora, 0).Length == 0 && Choices(view, nora, 2).Length == 0 &&
            Choices(view with { Ended = true }, nora).Length == 0 && Choices(view, namesake).Length == 0 &&
            !JsonSerializer.Serialize(accept).Contains(nora.Id, StringComparison.Ordinal),
            "reject unread, stale or absent targets and keep recipient metadata out of saved menus");
        Console.WriteLine("Passed conversation recipient matching, earned offer pairs, passage links, disclosure and four-choice limit.");
    }
}
