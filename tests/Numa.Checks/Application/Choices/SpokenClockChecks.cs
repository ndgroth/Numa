using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SpokenClockChecks
{
    internal static async Task RunAsync()
    {
        var harbour = UnseenIntentHarbour.Edition(false);
        var book = new PublishedBook(harbour, new(), "spoken-clock", new Dictionary<string, string>());
        var opening = PreviewNavigation.Open(book, StoryEngine.Start(harbour));
        Task<SavedRun> Wait(string command, SavedRun? start = null) =>
            PreviewNavigation.AdvanceAsync(book, start ?? opening, null, command, () => null);

        foreach (var (command, minute) in new (string, int)[]
        {
            ("Wait until 12pm", 720), ("I wait until 12:07 a.m.", 7), ("Please wait until 6:45 PM!", 1125),
            ("Wait until a quarter past six", 375), ("Wait until half past 9", 570),
            ("Wait until half past three pm", 930), ("Wait until quarter past midnight", 15),
            ("Wait until quarter to twelve", 705), ("Wait until a quarter to 12 am", 1425),
            ("J’attends jusqu’à une heure et quart", 75), ("Attendez jusqu’à 14 h et demie", 870),
            ("Attendre jusqu'à midi et demi", 750), ("Attends jusqu’à minuit et quart", 15),
            ("Attendre jusqu’à vingt et une heures moins le quart", 1245),
            ("Attends jusqu’à minuit moins le quart", 1425), ("Attendre jusqu’à 14h moins le quart", 825)
        })
        {
            var result = await Wait(command);
            Check.That(result.State.Minute == minute && result.State.Turns.Single().ActionId == "wait-in-place",
                "one resolved clock wait for " + command);
        }

        var night = await Wait("Wait until 11:55 pm");
        var next = await Wait("Wait until 12 AM", night);
        Check.That(next.State.Minute == 1440 && next.State.Revision == night.State.Revision + 1,
            "12 AM rolls over the story day once");
        await Check.ThrowsAsync<InvalidOperationException>(() => Wait("Wait until 12 am", next),
            "do not skip a whole day when already at the requested time");
        foreach (var command in new[]
        {
            "Wait until 0 pm", "Wait until 13 AM", "Wait until 11:60 pm", "Wait until quarter to 24",
            "Wait until half past five unless Ada arrives", "Wait until 7pm or 8pm",
            "Wait until quarter past nine, up to 5 minutes", "Wait until quarter to lunch",
            "Attendre jusqu’à midi et quart ou midi et demi"
        })
            await Check.ThrowsAsync<InvalidOperationException>(() => Wait(command),
                "do not guess a time or discard a condition in " + command);

        var custom = UnseenIntentHarbour.Edition(false, new() { MinutesPerDay = 1200 });
        var start = StoryEngine.Start(custom);
        int? At(string command) => ReaderIntentions.Control(custom, start, command, [])?.State.Minute;
        Check.That(At("Wait until quarter past noon") == 615 &&
            At("Attendre jusqu’à minuit moins le quart") == 1185,
            "noon and midnight use the edition's own day length");
        Check.Throws<InvalidOperationException>(() => At("Wait until 2 pm"), "AM and PM require a 24-hour day");
        Check.Throws<InvalidOperationException>(() => At("Wait until quarter to 20"),
            "a fractional offset cannot rescue an hour outside the edition's clock");
        Console.WriteLine("Passed AM/PM, English and French fractional clock waits, midnight, custom days and constraints.");
    }
}
