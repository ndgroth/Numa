using Numa.Core;

namespace Numa.BookStudio;

public sealed record RouteExample(string Name, int Chapter, int Scenes, int DistinctChoices);

internal sealed record RouteProfile(string Id, string Name, Scene[] Scenes, int DistinctChoices, bool RepeatedMenus,
    int PairedScenes, int LongestGap, int GapStart, int[] ChoiceCounts)
{
    internal Scene Focus => Scenes[GapStart];
}

// An editorial prompt about the authored menus, never a verdict about
// reachability. Shared rules and typed actions can add other possibilities.
public sealed record RouteReview(int Viewpoints, int SingleScene, int WithoutChoices, int RepeatedMenus,
    IReadOnlyList<RouteExample> Examples)
{
    public int? WithoutAlternatives { get; init; }
    public int? LongestGap { get; init; }

    internal static bool IsSceneChoice(StoryAction action) => !action.IsReaderControl && !ReadingControls.Utility(action);

    internal static IEnumerable<RouteProfile> Profiles(BookEdition book, CancellationToken token = default)
    {
        foreach (var route in book.Scenes.Where(s => !s.Ending && s.ViewpointId != FullBookCompiler.BaselineId &&
            !PovChoices.IsPicker(book, s)).GroupBy(s => s.ViewpointId, StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            var scenes = route.OrderBy(scene => scene.Chapter).ToArray();
            var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string>? first = null;
            var counts = new int[scenes.Length];
            bool repeated = scenes.Length > 1;
            int paired = 0, gap = 0, longest = 0, start = 0;
            for (int i = 0; i < scenes.Length; i++)
            {
                var menu = scenes[i].Actions.Where(IsSceneChoice)
                    .Select(a => a.Label.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                labels.UnionWith(menu);
                counts[i] = menu.Count;
                first ??= menu;
                repeated &= first.SetEquals(menu);
                if (menu.Count >= 2) { paired++; gap = 0; }
                else if (++gap > longest) { longest = gap; start = i - gap + 1; }
            }
            yield return new(route.Key, scenes[0].ViewpointName ?? scenes[0].Title, scenes, labels.Count,
                repeated && labels.Count > 0, paired, longest, start, counts);
        }
    }

    internal static RouteReview Inspect(BookEdition book)
    {
        var profiles = Profiles(book).ToArray();
        var examples = profiles.Where(p => p.Scenes.Length == 1 || p.DistinctChoices == 0 || p.RepeatedMenus)
            .OrderBy(p => p.DistinctChoices).ThenByDescending(p => p.Scenes.Length).ThenBy(p => p.Scenes[0].Chapter)
            .ThenBy(p => p.Name, StringComparer.Ordinal).Take(12)
            .Select(p => new RouteExample(p.Name, p.Scenes[0].Chapter, p.Scenes.Length, p.DistinctChoices)).ToArray();
        return new(profiles.Length, profiles.Count(p => p.Scenes.Length == 1), profiles.Count(p => p.DistinctChoices == 0),
            profiles.Count(p => p.RepeatedMenus), examples)
        {
            WithoutAlternatives = profiles.Count(p => p.PairedScenes == 0),
            LongestGap = profiles.Select(p => p.LongestGap).DefaultIfEmpty().Max()
        };
    }
}
