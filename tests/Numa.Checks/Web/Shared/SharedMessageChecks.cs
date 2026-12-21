using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;

namespace Numa.Checks;

internal static class SharedMessageChecks
{
    internal static async Task RunAsync()
    {
        static SharedLine Line(int section, int seat, bool speech, string text) =>
            new(Guid.NewGuid(), section, seat, speech, text);

        var lines = Enumerable.Range(1, 45).Select(i => Line(12, 1, false, $"Message {i}")).ToArray();
        var reading = SharedHistoryChecks.Harbour() with
        {
            Lines = [..lines, Line(13, 0, true, "Spoken on the quay")]
        };
        var messages = new SharedMessageBrowser(reading, false);
        Check.That(messages is { Count: 45, First: 26, Last: 45, HasNewer: false } &&
            messages.Visible.SequenceEqual(lines[25..]) && messages.Speakers.SequenceEqual([1]),
            "show only recent chat and its speakers");
        messages.Older();
        var more = reading with { Lines = [..reading.Lines, Line(13, 0, false, "Arriving now")] };
        messages.Refresh(more);
        Check.That(messages is { First: 6, Last: 25, Count: 46 } && messages.Visible.SequenceEqual(lines[5..25]),
            "keep the message window stable during incoming chat");
        messages.Older();
        Check.That(messages.Visible.SequenceEqual(lines[..5]) && !messages.HasOlder, "reach the first short page");
        messages.Newer();
        Check.That(messages.Visible.SequenceEqual(lines[5..25]), "return from the first short page");
        messages.Latest();
        Check.That(messages is { First: 27, Last: 46 } && messages.Visible.Last().Text == "Arriving now",
            "jump back to the latest messages");
        messages.CurrentScene = true;
        messages.Filter();
        Check.That(messages.Visible.Single().Section == 13, "exclude messages from previous scenes");
        var mine = Line(13, 1, false, "Pilot’s  horn") with { Readers = [1, 0] };
        var other = Line(13, 0, false, "Pilot's horn") with { Readers = [1, 0] };
        messages.Refresh(more with { Lines = [..more.Lines, mine, other] });
        messages.Query = "pilot's horn";
        messages.Filter();
        Check.That(messages.Visible.SequenceEqual([mine, other]), "match the printed words across apostrophe styles");
        messages.Mine = true;
        messages.Filter();
        Check.That(messages.Visible.Single() == mine, "identify the original sender after a role exchange");
        messages.Speaker = 0;
        messages.Filter();
        Check.That(messages is { First: 0, Last: 0, Count: 0 }, "combine speaker and sender independently");
        messages.Mine = false;
        messages.Filter();
        Check.That(messages.Visible.Single() == other, "find the role used when speaking");
        messages.Clear();
        Check.That(!messages.Filtered && messages.Count == 48, "clear all message restrictions");
        messages.Older();
        messages.Refresh(reading with { Lines = [other] });
        Check.That(messages.Visible.Single() == other && !messages.HasNewer, "forget expired lines and anchors");
        var dialogue = new SharedMessageBrowser(reading, true);
        Check.That(dialogue.Visible.Single().InCharacter && dialogue.Speakers.SequenceEqual([0]),
            "keep dialogue independent of chat");

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            async Task<string> Render(bool speech) =>
                (await renderer.RenderComponentAsync<SharedConversation>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { ["Reading"] = reading, ["Speaking"] = speech }))).ToHtmlString();
            var chat = await Render(false);
            var spoken = await Render(true);
            Check.That(chat.Contains("Older messages") && chat.Split("class=\"pair-line\"").Length == 21 &&
                chat.Contains("Message 26") && !chat.Contains("Message 25") && !chat.Contains("Spoken on the quay") &&
                !chat.Contains("Uncommitted choice") && spoken.Contains("Spoken on the quay") &&
                !spoken.Contains("Message 45") && !spoken.Contains("Older messages"),
                "render only the active conversation page and channel");
        });
        Console.WriteLine("Passed shared conversation search, roles, sender, current scene and paging during updates.");
    }
}
