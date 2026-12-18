using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class GoldRushResponseChecks
{
    private const string Max = "cast-9baf3a40312f";

    internal static void VerifyEdition(PublishedBook edition, string folder)
    {
        var book = edition.Book;
        // Format 23 embeds replies in actions and keeps their rules in the private receipt.
        var adapted = book.FormatVersion == 23;
        var responses = book.Responses;
        if (adapted)
        {
            using var receipt = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "authoring", "intelligence.json")));
            responses = receipt.RootElement.GetProperty("readerCompatibility").GetProperty("replies")
                .Deserialize<CharacterResponse[]>(JsonSerializerOptions.Web);
        }
        var rules = responses?.ToDictionary(r => r.Id) ??
            throw new InvalidDataException("This Gold Rush edition has no authored responses.");
        var seen = new HashSet<string>();
        var used = new HashSet<string>();
        Play(false);
        Play(true);
        Check.That(seen.Count == 15 && used.Count == 4,
            "The two completed readings exercise fifteen distinct responses and four earned choices.");
        Console.WriteLine($"Passed Gold Rush {book.Edition} with {seen.Count} responses and {used.Count} earned choices.");

        void Play(bool alternative)
        {
            var state = edition.StartReading("as-" + Max);
            int? plateRevision = null;
            for (var step = 0; step < 93 && !edition.Scene(state.SceneId).Ending; step++)
            {
                var scene = edition.Scene(state.SceneId);
                Check.That(scene.ViewpointId == Max, "The reading stays with Max.");
                if (scene.Chapter is 80 or 83 or 89 or 93)
                    state = EditionPlaytest.Restore(state);
                if (scene.Chapter is 80 or 83 or 93)
                    state = CheckOffers(scene, state, alternative);

                // Later chapters have different numbers from their scene IDs.
                var choice = alternative ? "choice.2" : "choice.1";
                (string action, string? reply) = scene.Chapter switch
                {
                    8 => (choice, alternative ? "third-answer" : "blank-pad"),
                    36 => (choice, alternative ? "work-list" : "third-example"),
                    51 => (choice, alternative ? "invitation" : "cup"),
                    57 => (choice, alternative ? "raised-finger" : "diary"),
                    71 => alternative ? ("explain-total", "tuesday") : ("choice.3", "wait-for-bell"),
                    75 => ("choice.3", "collection"),
                    83 => (choice, alternative ? "plate" : "scales"),
                    89 => ("choice.3", alternative ? "fourth-mark" : "chair-leg"),
                    _ => ("choice.1", null)
                };
                var actionId = scene.Id + "." + action;
                if (adapted && scene.Chapter == 89)
                {
                    actionId = $"max.{reply}.wait";
                    var other = alternative ? "max.chair-leg.wait" : "max.fourth-mark.wait";
                    Check.That(StoryEngine.Suggest(book, state).Any(a => a.Id == actionId) &&
                        StoryEngine.Available(book, state).All(a => a.Id != other),
                        "Only the reply earned at the scales is offered after reloading.");
                    Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, state, other),
                        "The reply from the other chapter 83 history cannot be submitted directly.");
                }
                state = StoryEngine.Apply(book, state, actionId);
                if (reply == null) continue;
                var turn = state.Turns[^1];
                if (scene.Chapter == 83) plateRevision = turn.Revision;
                var rule = rules["max." + reply];
                var cause = scene.Chapter == 89 ? plateRevision : turn.Revision;
                var witnessed = adapted
                    ? state.Turns.Any(t => t.Revision == cause && t.ActionId == rule.Cause.ActionId)
                    : turn.Response is { } trace && trace.ResponseId == rule.Id && trace.CauseRevision == cause;
                Check.That(witnessed && cause != null && turn.Passage.EndsWith(rule.Passage, StringComparison.Ordinal),
                    $"Chapter {scene.Chapter} delivers {rule.Id} from the correct witnessed turn.");
                if (rule.Spoken)
                    Check.That(turn.Speech?.Count(span => span.CharacterId == rule.ActorId &&
                        span.Start >= turn.Passage.Length - rule.Passage.Length) >= (reply == "plate" ? 2 : 1),
                        $"The spoken lines of {rule.Id} are attributed to the responding character.");
                seen.Add(rule.Id);
            }
            Check.That(edition.Scene(state.SceneId).Ending, "Max reaches the ending with either history.");
        }

        Reading CheckOffers(Scene scene, Reading state, bool alternative)
        {
            var suffix = scene.Chapter switch
            {
                80 => alternative ? "watch-pen" : "check-margin",
                83 when alternative => "count-thursdays",
                93 when alternative => "window-list",
                _ => null
            };
            var expected = suffix == null ? null : scene.Id + "." + suffix;
            var available = StoryEngine.Available(book, state);
            foreach (var rule in rules.Values.Where(r => r.Opportunity?.SceneId == scene.Id))
            {
                var id = rule.Opportunity!.ActionId;
                Check.That(available.Any(a => a.Id == id) == (expected == id),
                    $"Access to {id} depends on the earlier response after reload.");
                if (id != expected)
                    Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, state, id),
                        $"The other history cannot take {id} directly.");
            }
            if (expected == null) return state;
            var menu = StoryEngine.Suggest(book, state);
            Check.That(menu.Count <= StoryEngine.MaximumSuggestions && menu.Any(a => a.Id == expected) &&
                menu.Any(a => a.To != null && a.To != scene.Id && !ReadingControls.Utility(a)),
                $"{expected} is visible alongside an independent way forward.");
            var next = EditionPlaytest.Restore(StoryEngine.Apply(book, state, expected));
            Check.That(next.SceneId == scene.Id && next.Facts.Contains(expected + ".knowledge") &&
                StoryEngine.Available(book, next).All(a => a.Id != expected),
                $"{expected} leaves a saved observation and cannot be taken twice.");
            used.Add(expected);
            return next;
        }
    }
}
