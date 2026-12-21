using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class RecapFollowUpChecks
{
    internal static ReadingView Sample()
    {
        var notes = new ViewpointNotes(
            [new(0, "Inn", 1, "The key", 0), new(1, "Quay", 2, "The tide", 5), new(2, "Pier", 3, "The bell", 12)],
            [new("Rae", "Pilot", [2, 1]), new("Lee", "Keeper", [0])],
            [new("Current discovery.", 2), new("The tide is turning.", 1)], [], [],
            [
                new("Ready to leave?", "Sent", "Rae", 1)
                {
                    Channel = "letter", ReplyDeadline = 16,
                    FollowUps = [new(MailFollowUpKind.AwaitingReply, "Reply due in 4 min")]
                },
                new("Hidden continuation.", "Received", "Lee", 2) { Channel = "text" }
            ], [], [], [])
        {
            Unread = 1, Viewpoint = "Iris",
            ToAnswer = [new("Who has the key?", 1, "Rae")],
            AwaitingReply = [new("Where is the boat?", 0, "Lee")],
            Outstanding =
            [
                new(CommitmentKind.Unconfirmed, "Open the gate · outcome unverified", "Lee", true) { Deadline = 8 },
                new(CommitmentKind.Mine, "Ring the bell", "Rae", false) { Deadline = 12 },
                new(CommitmentKind.Theirs, "Bring the lantern", "Lee", false) { Deadline = 12 },
                new(CommitmentKind.Mine, "Collect the map", "Rae", false) { Deadline = 18 }
            ]
        };
        return new ReadingView(Guid.NewGuid(), 2, "pier", "A harbour", "The bell", "Pier", 3, 12, null,
            false, [], [], [], [new(0, "The key", "Raw history", 0), new(1, "The tide", "Raw history", 5),
                new(2, "The bell", "Raw history", 12)], [], [], "Iris")
        {
            Notes = new(() => notes), ChapterLabels = ["I", "II", "III"],
            Context = new("Story minute 12", DateTimeOffset.UtcNow, new(() => []), new(() => []), new(() => [])),
            Passages = [new(() => [new("Lee handed over a key.", 0)]), new(() => [new("The tide is turning.", 0)]),
                new(() => [new("The bell rang.", 0), new("Hidden continuation.", 3)])]
        };
    }

    internal static async Task RunAsync()
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            async Task<string> Render(ReadingView view, bool complete = true, bool busy = false)
            {
                var content = await renderer.RenderComponentAsync<RecapFollowUps>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { ["View"] = view, ["Complete"] = complete, ["Busy"] = busy }));
                return WebUtility.HtmlDecode(content.ToHtmlString());
            }

            var sample = Sample();
            Check.That(string.IsNullOrWhiteSpace(await Render(sample, complete: false)) && !sample.Notes!.IsValueCreated,
                "unfinished source cuts hide all recap follow-ups without opening the notebook");
            var html = await Render(sample);
            Check.That(html.Contains("2 commitments due now") && html.Contains("Open calendar") &&
                html.IndexOf("Ring the bell", StringComparison.Ordinal) < html.IndexOf("Open the gate", StringComparison.Ordinal) &&
                html.Contains("outcome unverified"), "surface tied deadlines ahead of older unresolved commitments");
            Check.That(html.Contains("Reply from Rae due in 4 min") && html.Contains("1 unread message") &&
                html.Contains("Open correspondence") && !html.Contains("Ready to leave?") &&
                !html.Contains("Hidden continuation."), "a reply deadline reveals neither sent nor unseen message text");
            Check.That(html.Contains("Where is the boat?") && html.Contains("Who has the key?") &&
                html.Split("Open profile for Rae").Length == 3 && html.Split("Open profile for Lee").Length == 3 &&
                html.Contains("Opening · Chapter I · Inn") && html.Split("Turn 1 · Chapter II · Quay").Length == 3,
                "questions and earlier encounters link to known profiles and use authorised visits");
            Check.That(html.Contains("The tide is turning.") && html.Contains("Open discoveries") &&
                !html.Contains("Current discovery.") && !html.Contains("Raw history") &&
                sample.Passages.All(p => !p.IsValueCreated), "recap omits the latest discovery and never decodes passages");
            var notes = sample.Notes!.Value;
            var later = sample with { Minute = 17, Notes = new(() => notes with
            {
                Outstanding = [notes.Outstanding[^1]], ToAnswer = [new("What next?", 1, "Unknown")],
                AwaitingReply = [], Unread = 0
            }) };
            var pending = await Render(later, busy: true);
            Check.That(pending.Contains("1 commitment due in 1 min") && pending.Contains("Reply from Rae overdue by 1 min") &&
                !pending.Contains("Unknown") && pending.Contains("What next?") && pending.Contains("disabled"),
                "show time left and late replies using the story clock, and leave unrecognised speakers unlinked");
            var empty = sample with { Notes = new(() => new([], [], [], [], [], [], [], [], [])) };
            Check.That(string.IsNullOrWhiteSpace(await Render(empty)), "keep an empty recap free of unused links");
        });
        Console.WriteLine("Passed recap deadlines, sent replies, profile links, chapter context and spoiler checks.");
    }
}
