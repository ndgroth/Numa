using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class WaitPreviewChecks
{
    private static PublishedBook Publish(BookEdition book)
    {
        book.Validate();
        return new(book, new WorldGuide(), "wait-preview", new Dictionary<string, string>());
    }

    internal static ReaderPlans Sample()
    {
        var edition = Publish(SocialDynamicsChecks.Edition(23));
        var state = StoryEngine.Start(edition.Book) with { Minute = 1438 };
        void Duty(int id, int due, bool hidden = false)
        {
            state.SocialHistory.Add(new(0, "chamber", $"agreement-{id}", "ori", "vela", "agreement")
            {
                Promise = new(id, "ori", "vela", $"Sign page {id}", due, "accepted")
                    { Audience = hidden ? ["vela"] : ["ori", "vela"] }
            });
        }
        Duty(1, 1438);
        Duty(2, 1441);
        Duty(3, 1443);
        Duty(4, 1439, hidden: true);
        Duty(5, 1437);
        foreach (var (id, due, status) in new[] { ("quay", 1440, "delivered"), ("pier", 1443, "read"),
                     ("ferry", 1439, "answered"), ("gate", 1434, "read") })
        {
            var message = new MessageRecord(id, "ori", "vela", "letter", "meeting", $"Meet at the {id}?", null, "sent")
                { ReplyDeadline = due };
            state.SocialHistory.Add(new(0, "chamber", id, "ori", "vela", "message") { Message = message });
            state.SocialHistory.Add(new(0, "chamber", id, "vela", "ori", "message")
                { Message = message with { SenderStatus = status, RecipientStatus = "understood" } });
        }
        return ReaderPlans.For(edition, PreviewNavigation.Open(edition, state))!;
    }

    internal static async Task RunAsync()
    {
        var plans = Sample();
        Check.That(plans.Waits is { IsValueCreated: false } && plans.TimeOfDay == new TimeOnly(23, 58),
            "building the action menu leaves the detailed wait projection lazy");
        var schedule = plans.Waits!.Value;
        var preview = schedule.Preview(5)!;
        Check.That(preview is { Minutes: 5, Finish: "1 day 3 min elapsed", EarlierStop: 3 } &&
            schedule.Preview(5, clockTarget: true)?.Finish == "Day 2 · 00:03" &&
            preview.Warnings.SequenceEqual(["1 commitment due now", "1 commitment due in 3 min",
                "1 commitment due at the requested finish", "1 reply due in 2 min",
                "1 reply due at the requested finish"]),
            "preview the requested window including both boundaries, ignoring private, past and resolved deadlines");
        Check.That(schedule.NextDeadline == 2 && schedule.Preview(2) is { EarlierStop: null } shortWait &&
            shortWait.Warnings.SequenceEqual(["1 commitment due now", "1 reply due at the requested finish"]) &&
            schedule.Preview(3)!.EarlierStop == null && schedule.Preview(null) == null &&
            schedule.Preview(0) == null && schedule.Preview(1441) == null && schedule.Preview(1440)!.Finish == "1 day 23 h 58 min elapsed",
            "prefill skips due-now work and stops at the first positive deadline within the supported interval");

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var component = await renderer.RenderComponentAsync<IntentionPanel>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(IntentionPanel.Plans)] = plans, [nameof(IntentionPanel.Busy)] = true }));
            var html = WebUtility.HtmlDecode(component.ToHtmlString());
            var prefill = html.Split("<button").Single(button => button.Contains("Set wait to next deadline · 2 min"));
            Check.That(html.Contains("Requested finish 1 day 3 min elapsed") && html.Contains("Scheduled stop in 3 min") &&
                html.Contains("1 reply due in 2 min") && prefill.Split('>')[0].Contains("disabled") &&
                !html.Contains("Meet at the") && !html.Contains("Sign page 4"),
                "render a disabled preview when busy without revealing message contents or private agreements");
        });

        var edition = Publish(UnseenIntentHarbour.Edition(false, new()
        {
            MinutesPerDay = 10, DaysPerYear = 1, Seasons = [new(1, "Secret season")],
            Routines = [new("bell", "office", 3, 0, "The bell rings.", "the bell", Interrupt: true)]
        }));
        var start = PreviewNavigation.Open(edition, StoryEngine.Start(edition.Book));
        var custom = ReaderPlans.For(edition, start)!;
        var trip = custom.Waits!.Value.Preview(12)!;
        Check.That(custom.TimeOfDay == null && custom.Waits.Value.NextDeadline == null &&
            trip is { EarlierStop: 3, Finish: "Year 2, day 1 · 00:02" } && trip.Warnings.Count == 0 &&
            start.State.Minute == 0 && start.State.Turns.Count == 0,
            "preview a custom calendar across the new year without future routine or season names, or taking a turn");
        var late = start with { State = start.State with { Minute = int.MaxValue - 2 } };
        var end = ReaderPlans.For(edition, late)!.Waits!.Value;
        Check.That(end.Maximum == 2 && end.Preview(2) != null && end.Preview(3) == null,
            "a wait beyond the last representable story minute has no preview");
        var waited = await PreviewNavigation.AdvanceAsync(edition, start, null, "wait 12 minutes",
            () => throw new InvalidOperationException("Waiting should not call a provider."));
        Check.That(waited.State.Minute == trip.EarlierStop && waited.State.Turns.Count == 1,
            "a confirmed wait stops at the scheduled interruption");
        Console.WriteLine("Passed wait estimates, story calendar changes, scheduled stops, visible deadlines and reply privacy.");
    }
}
