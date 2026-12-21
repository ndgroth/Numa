using Numa.Core;

namespace Numa.Web.Services;

public sealed record PlaytestPosition(string Scene, string Chapter, string? Viewpoint);

public sealed record PlaytestTurn(int Number, string Chapter, string Title, int? Minutes, bool Typed,
    IReadOnlyList<string> OtherSuggestions)
{
    // Two chapters can share a printed label. A character selection has no chapter.
    public int? ChapterNumber { get; init; }
    public required PlaytestPosition Origin { get; init; }
    public required PlaytestPosition Destination { get; init; }
    public string Duration => Minutes is int value ? $"{value} min" : "Time unknown";

    // The Studio timeline has a sliding window. Its first moment anchors
    // the first complete transition, even after the opening has expired.
    public static IReadOnlyList<PlaytestTurn> Recent(PublishedBook edition, SavedRun save)
    {
        var result = new List<PlaytestTurn>();
        var book = edition.Book;
        for (var i = 1; i < save.Moments.Count; i++)
        {
            if (RecordedTurn.At(book, save, i) is not { } step) continue;

            var (number, before, after, origin, destination, turn) = step;
            var picker = PovChoices.IsPicker(book, origin);
            var start = Position(origin, before.Chapter);
            result.Add(new(number, start.Chapter, after.Title, step.Elapsed, step.Typed,
                !picker && step.SameViewpoint ? DecisionJournal.Alternatives(book, origin, before, turn) : [])
            {
                ChapterNumber = picker ? null : Math.Max(0, before.Chapter),
                Origin = start,
                Destination = Position(destination, after.Chapter)
            });
        }
        return result;

        PlaytestPosition Position(Scene scene, int chapter) => PovChoices.IsPicker(book, scene)
            ? new("Character selection", "Character selection", null)
            : new(scene.Title, chapter > 0 ? $"Chapter {edition.Metadata.ChapterLabel(chapter)}" : "Opening",
                scene.ViewpointName);
    }
}
