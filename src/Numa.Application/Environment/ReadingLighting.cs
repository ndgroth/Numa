using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

// End is exclusive, in the same word coordinates as the pager and sound plan.
// A paced minute belongs to words already read. An authored cue applies as
// soon as its last word is visible. Neither advances the saved story clock.
public sealed record LightingCue(int End, int? Minute = null, string? Light = null, string? Sky = null,
    bool Indoors = false, bool Blackout = false)
{
    public bool WeatherChanged { get; init; }
    public string? SkyLabel => WeatherChanged ? WeatherOutlook.DisplayName(Sky) : null;
    public bool Paced { get; init; }
    public string? ClockLabel { get; init; }
    public string? PhaseLabel => Minute switch
    {
        null => Light == "daylight" ? "Daytime" : null,
        0 => "Midnight",
        < 270 => "Night",
        < 330 => "Before dawn",
        < 420 => "Dawn",
        < 720 => "Morning",
        < 990 => "Afternoon",
        < 1080 => "Late afternoon",
        < 1260 => "Evening",
        _ => "Night"
    };
}

internal sealed partial class ReadingLighting
{
    private readonly SavedRun reading;
    private readonly BookEdition book;
    private readonly SceneLighting? opening;
    private readonly StoryCalendar? calendar;
    private readonly int? startMinute;
    private readonly string? sky;
    private readonly bool weatherOverride;

    internal ReadingLighting(PublishedBook edition, SavedRun reading, WeatherOutlook weather, int? startMinute)
    {
        this.reading = reading;
        book = edition.Book;
        var state = reading.State;
        if (reading.Moments[^1].Detour == null)
            opening = edition.Metadata.LightingByScene?.GetValueOrDefault(state.SceneId);
        calendar = edition.Book.Calendar;
        this.startMinute = startMinute;
        sky = weather.Today;
        weatherOverride = state.Environment is { IsValid: true } condition &&
            WeatherOutlook.DisplayName(condition.Kind) != null;
    }

    // Both a scenario start and a standard calendar can supply a clock.
    // The caller excludes undated counters and ambiguous chapter starts.
    internal static int? ClockMinute(StoryCalendar? calendar, int? minute) =>
        calendar is null or { MinutesPerDay: 1440 } ? minute % 1440 : null;

    // Approximate anchors let time spent in the same room advance a stated
    // part of the day even in a book with no clock. They never set story time.
    internal static int? Minute(string? phase, int elapsed = 0)
    {
        int? start = phase switch
        {
            "predawn" => 300, "dawn" => 360, "morning" => 540, "afternoon" => 840, "golden" => 1020,
            "evening" => 1140, "night" => 1320, "midnight" => 0, "overnight" => 120, _ => null
        };
        return (start + elapsed % 1440) % 1440;
    }

    [GeneratedRegex(@"\b(?:clinic|hospital|laboratory|operating room|clinique|hôpital|laboratoire)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Clinical();

    private PassageTimeline Opening(bool relative)
    {
        var now = reading.Moments[^1];
        var state = reading.State;
        // Preserve a lamp or a time cue across a few local exchanges. Stop
        // at a move, a side scene or a source boundary, including on replay.
        var first = reading.Moments.Count - 1;
        while (first > 0 && first > reading.Moments.Count - 7 &&
            reading.Moments[first - 1] is { ReadThrough: null } prior &&
            prior.SceneId == now.SceneId && prior.Location == now.Location && prior.ViewpointId == now.ViewpointId &&
            (prior.Detour == null) == (now.Detour == null)) first--;
        var firstMinute = reading.Moments[first].Minute;
        var elapsed = opening?.Phase == null ? 0 : firstMinute - (reading.SceneArrivalMinute() ?? firstMinute);
        var origin = startMinute - (now.Minute - firstMinute);
        var initial = new LightingCue(0, Minute(opening?.Phase, elapsed) ?? ClockMinute(calendar, origin),
            opening?.Light ?? RoomContinuity.Light(book,reading,first) ?? (Clinical().IsMatch(now.Location) ? "cool" : null), sky,
            StoryEnvironment.Sheltered(now.Location), state.Environment is { Kind: "dark", IsValid: true });
        var timeline = new PassageTimeline(initial, calendar, origin, weatherOverride, elapsedBefore: relative ? firstMinute : 0);
        var dayLength = calendar?.MinutesPerDay ?? 1440;
        var lastEnvironment = reading.Moments.FindLastIndex(reading.Moments.Count-1,reading.Moments.Count-first,
            m=>m.Source=="environment");
        for (var index = first; index < reading.Moments.Count - 1; index++)
        {
            var prior = reading.Moments[index];
            if (prior.Source is not ("environment" or "reader" or "study"))
            {
                var text = prior.Text;
                var start = text.Length <= 4096 ? 0 : text.IndexOf('\n', text.Length - 4096);
                if (start >= 0) timeline.Restore(text[start..],
                    sameWeather:index > lastEnvironment && prior.Minute/dayLength==now.Minute/dayLength);
            }
            timeline.Advance(reading.Moments[index + 1].Minute - prior.Minute);
        }
        return timeline;
    }

    internal IReadOnlyList<LightingCue> ForPassage(ReadingView view, int segment)
    {
        var segments = view.SourceSegments;
        if (segment < 0 || (segments.Count == 0 ? segment != 0 : segment >= segments.Count)) return [];
        var blocks = segments.Count == 0 ? view.Passage : segments[segment].Blocks;
        var timeline = Opening(view.Context?.RelativeTime == true);
        // Earlier source cuts contribute to the pace and time anchors.
        // Only the selected cut's cues need to travel to the browser.
        for (var i = 0; i < segment; i++)
            timeline.Read(segments[i].Blocks);
        return timeline.Read(blocks);
    }

    internal static LightingCue ApplyPage(LightingCue current, SceneLighting cue, string? weather,
        string? sky, bool weatherOverride = false)
    {
        var next = cue.Light == null ? current : current with { Light = cue.Light };
        if (weatherOverride || weather == null) return next;
        var updated = (current.Sky, weather) switch
        {
            ("windy-rain", ManuscriptWeather.RainStopped) => "wind",
            ("rain" or "light-rain" or "storm" or "sunshowers", ManuscriptWeather.RainStopped) => null,
            (_, ManuscriptWeather.RainStopped) => current.Sky,
            ("rain" or "windy-rain" or "light-rain", "lightning") => "storm",
            ("storm", "lightning" or "rain" or "wind") => "storm",
            ("windy-clouds" or "windy-rain", "wind") => current.Sky,
            ("windy-clouds", "cloudy") or ("wind", "cloudy") or ("cloudy", "wind") => "windy-clouds",
            ("wind" or "windy-rain", "rain") or ("rain", "wind") => "windy-rain",
            _ => weather
        };
        return next with { Sky = updated, WeatherChanged = updated != sky };
    }
}
