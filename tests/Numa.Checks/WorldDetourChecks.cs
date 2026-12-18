using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class WorldDetourChecks
{
    public static void Run(PublishedBook published)
    {
        var book = published.Book;
        var start = published.StartReading(null);
        foreach (var (clue, side, decision, callback) in new[]
        {
            ("rain-line", "back-door-weather", "mark-drain-round", "trace-waterline"),
            ("chipped-saucer", "china-counter", "note-china-price", "remember-price-at-coffee"),
            ("case-return-label", "landing-case", "note-return-window", "open-saved-address"),
            ("upstairs-signal", "window-calls", "distinguish-room-offers", "reopen-room-figures")
        })
        {
            var entrance = book.Rules.Single(rule => rule.Action.Id == $"visit-{side}");
            var beginning = start with { SceneId = entrance.Scenes.Single() };
            Check.That(!Offers(beginning, entrance.Action.Id), "an unexamined detail does not unlock its detour");
            var noticed = StoryEngine.Apply(book, beginning, $"examine-{clue}");
            var detour = StoryEngine.Apply(book, noticed, entrance.Action.Id);
            Check.That(detour.SceneId == side, "examining the object opens its optional scene");
            var skip = StoryEngine.Apply(book, detour, $"rejoin-{side}");
            var used = StoryEngine.Apply(book, StoryEngine.Apply(book, detour, decision), $"rejoin-{side}");
            Check.That(skip.SceneId == beginning.SceneId && used.SceneId == beginning.SceneId, "both branches rejoin the baseline");

            var target = book.Rules.Single(rule => rule.Action.Id == callback).Scenes.Single();
            skip = FollowBaselineTo(skip, target);
            used = FollowBaselineTo(JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(used))!, target);
            Check.That(!Offers(skip, callback) && Offers(used, callback), "the later action depends on the earlier decision after save and resume");
            Check.That(!Offers(StoryEngine.Apply(book, used, callback), callback), "the reader cannot earn the same observation twice");
        }
        Console.WriteLine("Passed four optional world detours and their later consequences.");

        bool Offers(Reading reading, string id) => StoryEngine.Available(book, reading).Any(action => action.Id == id);

        Reading FollowBaselineTo(Reading reading, string target)
        {
            for (var turn = 0; turn < 16 && reading.SceneId != target; turn++)
            {
                var forward = StoryEngine.Available(book, reading).First(action =>
                    action.To is { } destination && (destination.StartsWith("baseline-", StringComparison.Ordinal) || destination == "julian-coat") &&
                    destination != reading.SceneId && !StoryEngine.Visited(reading).Contains(destination));
                reading = StoryEngine.Apply(book, reading, forward.Id);
            }
            Check.That(reading.SceneId == target, "the baseline carries the reader to the later chapter");
            return reading;
        }
    }
}
