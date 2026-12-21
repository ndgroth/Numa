using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MailBrowserChecks
{
    internal static ReadingView Harbour()
    {
        static WrittenRecord Request(string text, int due, string person, string channel, int turn) =>
            new(text, "Sent", person, turn)
            {
                Channel = channel, ReplyDeadline = due,
                FollowUps = [new(MailFollowUpKind.AwaitingReply, "Waiting for a reply")]
            };
        var notes = new ViewpointNotes([new(0, "Quay", 1, "The tide", 0), new(1, "Pier", 2, "The horn", 12)],
            [new("Rae", "Pilot", [1]), new("Lee", "Keeper", [0])], [], [], [],
            [
                Request("Meet by the pier?", 12, "Rae", "email", 1),
                Request("Meet at the bridge?", 18, "Lee", "text", 1),
                Request("Meet at the quay?", 9, "Rae", "letter", 0),
                new("A note from Rae.", "Received", "Lee", 0) { Channel = "email" },
                new("The horn sounds.", "Received", "Rae", 1) { Channel = "text" },
                new("The final ship.", "Received", "Unseen", 1) { Channel = "letter" }
            ], [], [], []) { Unread = 1 };
        return new ReadingView(Guid.NewGuid(), 1, "pier", "A harbour", "The horn", "Pier", 2, 12, null,
            false, [], [], [], [new(0, "The tide", "Raw history", 0), new(1, "The horn", "Hidden continuation", 12)], [], [])
        {
            Notes = new(() => notes),
            Passages = [new(() => [.. Enumerable.Range(1, 9).Select(i => new PassageBlock($"Buoy {i}.", i * 2 - 2)),
                new("Meet at the quay?", 18)]), new(() => throw new InvalidOperationException("Decoded uncut prose."))],
            SourceSegments = [new([new("The horn sounds.", 0), new("The final ship.", 3)], null, [])]
        };
    }

    internal static async Task RunAsync()
    {
        var view = Harbour();
        var notes = view.Notes!.Value;
        var letters = CorrespondenceBrowser.Visible(view, notes, 0, 3).ToArray();
        Check.That(letters.Length == 5 && !letters.Any(m => m.Person == "Unseen") &&
            CorrespondenceBrowser.Visible(view, notes, 0, 2).Count() == 4 &&
            CorrespondenceBrowser.Visible(view, notes, 0, 6).Count() == 6 &&
            !view.Passages.Any(p => p.IsValueCreated), "disclose only complete letters, without opening earlier visits");
        var filters = new CorrespondenceBrowser { Person = "Rae" };
        WrittenRecord[] Matches() => filters.Results(letters, view.Minute);
        Check.That(Matches().Length == 3 && Matches().All(m => m.Person == "Rae") && !filters.IncludePassages,
            "open this person's correspondence, excluding someone else's mention of the same name");
        filters.Channel = "email";
        filters.Query = "reply";
        filters.FollowUp = MailFollowUpKind.AwaitingReply;
        filters.Direction = "Sent";
        Check.That(Matches().Single().ReplyDeadline == 12, "combine channel, person, direction, follow-up and wording");
        filters = new() { DeadlinesFirst = true };
        Check.That(Matches().Select(m => m.ReplyDeadline).SequenceEqual(new int?[] { 9, 12, 18, null, null }) &&
            Matches()[3].Turn > Matches()[4].Turn, "deadline order keeps undated mail at the end in recent order");
        foreach (var (due, minute) in new[] { (CorrespondenceBrowser.When.Overdue, 9),
            (CorrespondenceBrowser.When.Now, 12), (CorrespondenceBrowser.When.Upcoming, 18) })
        {
            filters.Due = due;
            Check.That(Matches().Single().ReplyDeadline == minute && !filters.IncludePassages, "isolate " + due);
        }
        filters = new() { Direction = "In passage" };
        Check.That(filters.IncludePassages && Matches().Length == 0, "allow a bounded search of older printed letters");
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            RenderFragment<WrittenRecord> item = record => b => b.AddContent(0, record.Text);
            var mailbox = await renderer.RenderComponentAsync<ReaderMail>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["Entries"] = letters, ["Item"] = item, ["Minute"] = view.Minute,
                    ["InitialPerson"] = "Rae", ["Older"] = true }));
            var html = mailbox.ToHtmlString();
            Check.That(html.Contains("Correspondent") && html.Contains("Text message") && html.Contains("Overdue") &&
                html.Contains("Earliest reply deadlines first") && html.Contains("The horn sounds.") &&
                !html.Contains("A note from Rae.") && !html.Contains("Unseen") && !html.Contains("Include older passages"),
                "the profile opens a filtered mailbox with no concealed senders");
            var preview = await renderer.RenderComponentAsync<MailScene>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["View"] = view, ["Message"] = letters[2], ["SeenThrough"] = 3 }));
            Check.That(preview.ToHtmlString().Contains("Read scene") && !view.Passages[0].IsValueCreated,
                "defer passage decoding until the reader requests context");
        });
        Console.WriteLine("Passed correspondent, channel, reply deadlines, message disclosure and lazy context checks.");
    }
}
