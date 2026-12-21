using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CommitmentBrowserChecks
{
    internal static ViewpointNotes Sample()
    {
        return new ViewpointNotes([], [], [], [], [], [], [], [], [])
        {
            Outstanding = [
                new(CommitmentKind.Unconfirmed, "Check the mooring", "Lee Reed", true) { Origin = 8, Deadline = 5 },
                new(CommitmentKind.Offer, "Bring the map", "Lee", false) { Origin = 1, Deadline = 10, MyAnswer = true },
                new(CommitmentKind.Offer, "Mark the channel", "Lee", false) { Origin = 2, Deadline = 12, MyAnswer = true },
                new(CommitmentKind.Offer, "Check the tide", "Lee", false) { Origin = 3, MyAnswer = true },
                new(CommitmentKind.Offer, "Bring the oars", "Lee Reed", false) { Origin = 4, MyAnswer = false },
                new(CommitmentKind.Mine, "Ring the bell", null, false) { Deadline = 13 }
            ],
            Agreements = [
                new(1, "Lee", "countered", [new(1, "Proposed the old map"), new(5, "Proposed the new map")]),
                new(2, "Lee", "offered", [new(8, "Set out buoys")]),
                new(4, "Lee Reed", "offered", [new(9, "Collect the oars")])
            ]
        };
    }

    internal static async Task RunAsync()
    {
        var pilot = new DialoguePartner("pilot", "Lee", [new("speech", "Speech", false)]);
        static ChoiceCard Reply(int origin, string action) => new($"{origin}-{action}", $"{action} offer {origin}")
            { ReplyRecipientId = "pilot", ReplyAgreementOrigin = origin };
        var notes = Sample();
        var view = new ReadingView(Guid.NewGuid(), 2, "harbour", "The harbour", "Departure", "Quay", 1, 10, null, false,
            [], [Reply(1, "Accept"), Reply(1, "Decline"), Reply(2, "Accept"), Reply(2, "Decline")], [], [], [], [])
        {
            Contacts = [pilot, new("captain", "Lee Reed", [])],
            Notes = new(() => notes),
            Plans = new(NarrativeFreedom.Guided, [], [], []) { RelatedActions = [
                Reply(3, "Accept"), Reply(3, "Decline"), Reply(3, "Accept"), Reply(4, "Wrong recipient")] }
        };
        var filter = new CommitmentBrowser();
        CommitmentNote[] Matches() => filter.Results(notes, view.Minute);
        Check.That(!filter.Active && Matches().SequenceEqual(notes.Outstanding) &&
            CommitmentBrowser.Actions(Matches(), view, 0).SequenceEqual(view.Choices),
            "preserve public order and cap agreement choices across the whole calendar");
        filter.Person = "Lee";
        Check.That(filter.Active && Matches().Length == 3 && Matches().All(n => n.Person == "Lee"),
            "do not combine two people whose names overlap");
        filter.Kind = CommitmentKind.Offer;
        filter.Answer = CommitmentBrowser.Responder.Them;
        Check.That(Matches().Length == 0, "combine a person with who owes an answer");
        filter.Person = "";
        Check.That(Matches().Single().Origin == 4 && !CommitmentBrowser.Actions(Matches(), view, 0).Any(),
            "a reply for another recipient cannot appear under a matching agreement number");
        filter.Answer = CommitmentBrowser.Responder.Me;
        filter.Due = CommitmentBrowser.When.Now;
        var map = Matches().Single();
        Check.That(map.Origin == 1 && CommitmentBrowser.Timeline(notes, map)?.Steps.Count == 2 &&
            CommitmentBrowser.Timeline(notes, map with { Person = "Lee Reed" }) == null,
            "find the exact agreement now due, not another agreement for the same person");
        filter.Due = CommitmentBrowser.When.Upcoming;
        Check.That(Matches().Single().Origin == 2, "exclude due-now offers from future deadlines");
        filter.Due = CommitmentBrowser.When.Undated;
        Check.That(Matches().Single().Origin == 3 && CommitmentBrowser.Timeline(notes, Matches().Single()) == null &&
            CommitmentBrowser.Actions(Matches(), view, 0).Select(c => c.Id).SequenceEqual(["3-Accept", "3-Decline"]),
            "select the visible agreement before the speaker's four-choice limit and deduplicate replies");
        Check.That(!CommitmentBrowser.Actions(Matches(), view with { Ended = true }, 0).Any() &&
            !CommitmentBrowser.Actions(Matches(), view with { Contacts = [] }, 0).Any() &&
            !CommitmentBrowser.Actions(Matches(), view with { SourceSegments = [new([], 1, [])] }, 0).Any(),
            "preserve recipient availability and passage disclosure");
        filter = new() { Due = CommitmentBrowser.When.Past };
        Check.That(Matches().Single().Kind == CommitmentKind.Unconfirmed,
            "the deadline passed without verifying the result");
        filter = new() { Kind = CommitmentKind.Mine };
        Check.That(Matches().Single().Person == null, "retain commitments without a disclosed person");

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var calendar = await renderer.RenderComponentAsync<CommitmentList>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    ["Notes"] = notes, ["View"] = view, ["Busy"] = true,
                    ["Choose"] = EventCallback.Factory.Create<ChoiceCard>(services, (ChoiceCard _) => { })
                }));
            var html = calendar.ToHtmlString();
            Check.That(html.Contains("Filter commitments") && html.Contains("Commitment type") &&
                html.Contains("Who needs to answer") && html.Contains("Due now") && html.Contains("No deadline") &&
                html.Split("Review this agreement").Length == 4 && html.Contains("Agreement history") &&
                html.Contains("Proposed the new map") && html.Split("disabled").Length >= 5 &&
                html.Split("data-scene-request").Length == 5 && !html.Contains("Accept offer 3"),
                "render filters and linked timelines, preserve full history and disable all four choices when busy");
        });
        Console.WriteLine("Passed commitment filters, reply ownership, exact timelines and bounded agreement choices.");
    }
}
