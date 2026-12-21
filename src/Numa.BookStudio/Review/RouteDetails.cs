namespace Numa.BookStudio;

// The review counts authored options. A pair still has to appear together
// during a real preview before Studio can compare the two outcomes.
internal sealed record RouteScene(string Id, string Title, int Chapter, int Choices, bool LongestStretch);

internal sealed record RouteDetails(int DistinctChoices, bool RepeatedMenus, int PairedScenes, int LongestGap,
    IReadOnlyList<RouteScene> Scenes)
{
    internal const int PageSize = 12;
    internal bool Matches(string? pattern, int? minimum) => LongestGap >= minimum.GetValueOrDefault() && pattern switch
    {
        "none" => DistinctChoices == 0,
        "single" => DistinctChoices > 0 && PairedScenes == 0,
        "repeated" => RepeatedMenus,
        "mixed" => PairedScenes > 0 && PairedScenes < Scenes.Count,
        "every" => PairedScenes == Scenes.Count,
        _ => true
    };

    internal static IEnumerable<ReviewEntry> Order(IEnumerable<ReviewEntry> entries, string? order) => order switch
    {
        "coverage" => entries.OrderByDescending(e => e.Route!.PairedScenes / (double)e.Route.Scenes.Count)
            .ThenByDescending(e => e.Route!.PairedScenes),
        "chapters" => entries.OrderByDescending(e => e.Chapters.Count()).ThenByDescending(e => e.Route!.Scenes.Count),
        "name" => entries.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase),
        _ => entries // Longest gap first, with stable route ID ties from BookReviewRecords.
    };
}
