using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class GoldRushViewpointChecks
{
    private sealed record Manifest(ViewpointReview Viewpoints);
    private sealed record ViewpointReview(Decision[] FirstActions, Decision[] Callbacks,
        Dictionary<string, string> ObservationalRoles, Revision[] RelabelledActions);
    private sealed record Decision(string Role, string Scene, string Action, string Control,
        string? LaterScene = null, string? Recall = null);
    private sealed record Revision(string Id, string Before, string After);

    internal static void VerifyEdition(PublishedBook edition, string folder)
    {
        using var file = File.OpenRead(Path.Combine(folder, "authoring", "intelligence.json"));
        var review = JsonSerializer.Deserialize<Manifest>(file, JsonSerializerOptions.Web)?.Viewpoints ??
            throw new InvalidDataException("Missing Gold Rush viewpoint review.");
        var book = edition.Book;
        var profiles = RouteReview.Profiles(book).ToArray();
        var brief = profiles.Where(p => p.DistinctChoices == 0).Select(p => p.Id).ToHashSet();
        var longest = profiles.Max(p => p.LongestGap);
        Check.That(brief.SetEquals(review.ObservationalRoles.Keys) && longest <= 8,
            "The remaining observational routes are identified and every long stretch has a pair within nine scenes.");
        foreach (var (role, title) in review.ObservationalRoles)
        {
            var scenario = book.Scenarios.Single(s => s.Id == "as-" + role);
            var person = book.Characters.Single(c => c.Id == role);
            Check.That(scenario.Title.StartsWith("Observe ", StringComparison.Ordinal) &&
                edition.Introduction(person).Role == title && edition.Scene(scenario.Scene).ViewpointId == role,
                $"{role} keeps its opening and identifies the observation in the viewpoint picker.");
        }

        var actions = book.Scenes.SelectMany(s => s.Actions).ToDictionary(a => a.Id);
        foreach (var change in review.RelabelledActions)
        {
            var action = actions[change.Id];
            Check.That(action.Label == change.After && action.Aliases.Contains(change.Before) &&
                !ReadingControls.Utility(action), $"{change.Id} keeps the previous wording as an alias.");
        }

        Check.That(review.FirstActions.Select(d => d.Role).Distinct().Count() >= 66 && review.Callbacks.Length >= 32,
            "The review includes short appearances and later uses of specific observations.");
        foreach (var decision in review.FirstActions)
        {
            var start = edition.StartReading("as-" + decision.Role);
            Check.That(start.SceneId == decision.Scene, $"{decision.Role} can act at the opening.");
            Compare(start, decision);
        }
        foreach (var decision in review.Callbacks)
        {
            var state = edition.StartReading("as-" + decision.Role);
            for (var step = 0; state.SceneId != decision.Scene && step < 93; step++)
                state = StoryEngine.Apply(book, state, state.SceneId + ".choice.1");
            var (taken, other) = Compare(state, decision);
            var recall = decision.Recall ?? throw new InvalidDataException("Missing recall action.");
            var saved = EditionPlaytest.Restore(taken);
            Check.That(saved.SceneId == decision.LaterScene &&
                StoryEngine.Suggest(book, saved).Any(a => a.Id == recall) &&
                StoryEngine.Available(book, other).All(a => a.Id != recall),
                $"{recall} is offered only after the observation and survives a reload.");
            Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, other, recall),
                $"The other history rejects {recall}.");
            var used = StoryEngine.Apply(book, saved, recall);
            Check.That(used.SceneId == saved.SceneId && used.Turns[^1].Passage == actions[recall].Passage &&
                StoryEngine.Available(book, used).All(a => a.Id != recall),
                $"{recall} delivers the remembered detail once and leaves the next decision open.");
        }
        Console.WriteLine($"Passed {review.FirstActions.Length} short openings, {review.Callbacks.Length} callbacks, " +
            $"{brief.Count} observations and a longest gap of {longest} scenes.");

        (Reading Taken, Reading Other) Compare(Reading state, Decision decision)
        {
            var menu = StoryEngine.Suggest(book, state);
            Check.That(state.SceneId == decision.Scene && menu.Count <= StoryEngine.MaximumSuggestions &&
                menu.Any(a => a.Id == decision.Action), $"{decision.Action} reaches the reader menu.");
            var taken = StoryEngine.Apply(book, state, decision.Action);
            var other = StoryEngine.Apply(book, state, decision.Control);
            var knowledge = decision.Action + ".knowledge";
            Check.That(taken.SceneId == other.SceneId && taken.Facts.Contains(knowledge) &&
                !other.Facts.Contains(knowledge) && taken.Turns[^1].Passage != other.Turns[^1].Passage,
                $"{decision.Role} has a distinct observation on only one path to the same destination.");
            return (taken, other);
        }
    }
}
