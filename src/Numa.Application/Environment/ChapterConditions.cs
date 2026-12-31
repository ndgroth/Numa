using Numa.Core;

namespace Numa.Web.Services;

// Only generated chapter readings have a source scene. A separate paired
// story cannot inherit conditions from a similarly titled solo scene.
public sealed record ChapterConditions(LightingCue Opening, WeatherOutlook Weather, string? Time)
{
    private StoryCalendar? Calendar { get; init; }
    private int? StartMinute { get; init; }
    private string? PreparedText { get; init; }
    private IReadOnlyList<LightingCue>? PreparedCues { get; init; }

    internal ChapterConditions Prepare(string text, IReadOnlyList<PassageBlock> blocks) => this with
    {
        PreparedText = text,
        PreparedCues = new PassageTimeline(Opening, Calendar, StartMinute, shared: true).Read(blocks)
    };

    public static ChapterConditions? For(PublishedBook edition, SharedSection section)
    {
        if (section.ChapterSceneId is not { } id) return null;
        var light = edition.Metadata.LightingByScene?.GetValueOrDefault(id);
        var weather = edition.Metadata.WeatherByScene?.GetValueOrDefault(id) ?? WeatherOutlook.Unknown;
        var time = section.ChapterMinute is int minute ? ReadingContext.StoryClock(edition.Book.Calendar, minute) : null;
        var opening = ReadingLighting.Minute(light?.Phase) ??
            ReadingLighting.ClockMinute(edition.Book.Calendar, section.ChapterMinute);
        return new(new(0, opening, light?.Light, weather.Today), weather, time)
        {
            Calendar = edition.Book.Calendar, StartMinute = section.ChapterMinute
        };
    }

    // SharedPassage renders paragraph contents without their separators.
    // Measure against those same text nodes so TV columns reveal only the
    // cues already reached, including when a line is split between screens.
    public IReadOnlyList<LightingCue> Cues(string passage, IReadOnlyList<string> earlier)
    {
        if (earlier.Count == 0 && PreparedCues != null && passage == PreparedText) return PreparedCues;
        var timeline = new PassageTimeline(Opening, Calendar, StartMinute, shared: true);
        foreach (var page in earlier)
            timeline.Read(CorrespondenceLayout.Page(page));
        return timeline.Read(CorrespondenceLayout.Page(passage));
    }
}
