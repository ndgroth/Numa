using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ClockWaitChecks
{
    internal static async Task RunAsync(PublishedBook quay)
    {
        static Task<SavedRun> Wait(PublishedBook book, SavedRun start, string request) =>
            PreviewNavigation.AdvanceAsync(book, start, null, request, () => null);

        Check.That(IntentionPanel.ParseClock("14:20") == new TimeOnly(14, 20) &&
            IntentionPanel.ParseClock("14:20:00") == new TimeOnly(14, 20) &&
            IntentionPanel.ParseClock("14:20:01") == null && IntentionPanel.ParseClock("") == null,
            "the picker accepts minute precision with or without Blazor's trailing seconds");
        var opening = PreviewNavigation.Open(quay, quay.StartReading(null));
        Check.That(ReaderPlans.For(quay, opening)?.TimeOfDay == null,
            "the native 24-hour picker stays hidden on a custom-length story day");
        var bell = await Wait(quay, opening, "Wait until 00:08.");
        Check.That(bell.State.Minute == 3 && bell.State.Turns.Single().ActionId == "wait-in-place" &&
            bell.State.ClockHistory.Any(entry => entry.Interrupted && entry.Minute == 3),
            "the bell interrupts a wait at the same instant as a duration request");
        var noon = await Wait(quay, bell, "Attendre jusqu’à midi !");
        var midnight = await Wait(quay, noon, "Wait until midnight");
        Check.That(noon.State.Minute == 5 && midnight.State.Minute == 10,
            "noon and midnight use this edition's ten-minute day");
        await Check.ThrowsAsync<InvalidOperationException>(() => Wait(quay, opening, "Wait until 00:11"),
            "times outside the short day are invalid");
        var longDay = UnseenIntentHarbour.Edition(false, new() { MinutesPerDay = 1800 });
        var longOpening = StoryEngine.Start(longDay);
        Check.Throws<InvalidOperationException>(() => ReaderIntentions.Control(longDay, longOpening, "Wait until 25:00", []),
            "a 30-hour day does not remove the 1,440-minute cap on a single wait");
        Check.That(ReaderIntentions.Control(longDay, longOpening with { Minute = 60 }, "Wait until 25:00", [])?.State.Minute == 1500,
            "a 24-hour wait can reach hour 25 on a 30-hour day");

        var harbour = UnseenIntentHarbour.Edition(false);
        var book = new PublishedBook(harbour, new(), "clock", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(book, StoryEngine.Start(harbour));
        foreach (var (request, minute) in new (string, int)[]
        {
            ("I wait until 01:45", 105), ("Please wait until noon.", 720),
            ("J'attends jusqu'à 1h30", 90), ("Attendez jusqu’à 10 h", 600),
            ("Attendre jusqu'à 15:10", 910), ("J’attends jusqu’à 14\u202fh\u00a030", 870), ("Wait until 23:59", 1439)
        })
        {
            var result = await Wait(book, start, request);
            Check.That(result.State.Minute == minute && result.State.Turns.Single().ActionId == "wait-in-place",
                "one resolved clock wait for " + request);
        }
        foreach (var request in new[] { "Wait until 07:60", "Wait until 12:45 unless Ada returns",
            "Wait until 1:30, up to 5 minutes", "Wait until 01:23?", "Wait until 1:30 or 2:30" })
            await Check.ThrowsAsync<InvalidOperationException>(() => Wait(book, start, request),
                "an invalid clock or extra constraint cannot disappear from " + request);
        Console.WriteLine("Passed clock waits, custom days, interruptions, invalid times and extra constraints.");
    }
}
