using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    private IEnumerable<ReviewEntry> Routes(BookEdition edition)
    {
        var drafts = DraftScenes.Index().GroupBy(pair => pair.Item.Viewpoint)
            .SelectMany(group => group.OrderBy(pair => pair.Item.Order)
                .Select((pair, i) => (Id: EditionCompiler.RouteSceneId(group.Key, i), pair.Item, pair.Index)))
            .ToDictionary(pair => pair.Id, StringComparer.Ordinal);
        foreach (var route in RouteReview.Profiles(edition).OrderByDescending(p => p.LongestGap)
            .ThenBy(p => p.DistinctChoices).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            var focus = route.Focus;
            var focusLabel = route.LongestGap == 0 ? "Opening scene" : "First scene in this stretch";
            var kind = route.DistinctChoices == 0 ? "No scene choices" :
                route.PairedScenes == 0 ? "Single options only" : route.RepeatedMenus ? "Repeated menu" : "Choice points";
            var length = route.LongestGap;
            var end = route.Scenes[route.GapStart + Math.Max(0, length - 1)];
            string gap = length == 0 ? "Every scene has at least two distinct options." :
                $"The longest stretch with fewer than two options lasts {length} {(length == 1 ? "scene" : "scenes")} " +
                (focus.Chapter == end.Chapter ? $"in chapter {focus.Chapter}." : $"from chapter {focus.Chapter} to {end.Chapter}.");
            var linked = drafts.TryGetValue(focus.Id, out var draftScene) && draftScene.Item.Chapter == focus.Chapter;
            var count = route.Scenes.Length == 1
                ? (route.PairedScenes == 1 ? "One scene with alternatives." : "One scene without alternatives.")
                : $"{route.PairedScenes} of {route.Scenes.Length} scenes have a choice between actions.";
            yield return new(route.Name, kind, route.Id,
                $"{route.Scenes[0].Title} · {count} {gap}")
            {
                Chapters = route.Scenes.Select(s => s.Chapter).Distinct().ToArray(),
                Fields = [F("Opening", route.Scenes[0].Title), F("Distinct options", Number(route.DistinctChoices)),
                    F(focusLabel, focus.Title), F("Scene ID", focus.Id),
                    F("Review question", length > 0 ? "What could this person do here that would matter later?" :
                        "Do the alternatives change what the reader can discover or do?")],
                Evidence = linked ? Cite(draftScene.Item.Evidence.Take(2), "Read this scene") :
                    [new("Read this chapter", Chapter: focus.Chapter)],
                Edit = linked ? new("scene", draftScene.Index) : null,
                CompareRoute = route.PairedScenes > 0,
                Route = new(route.DistinctChoices, route.RepeatedMenus, route.PairedScenes, route.LongestGap,
                    route.Scenes.Select((s, i) => new RouteScene(s.Id, s.Title, s.Chapter, route.ChoiceCounts[i],
                        i >= route.GapStart && i < route.GapStart + length)).ToArray())
            };
        }
    }
}
