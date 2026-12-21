using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

internal sealed record SourceAudio(IReadOnlyList<PassageSound> Sounds, IReadOnlyList<PassageSound> WeatherStops,
    bool MentionsWeather);
internal sealed record SceneWeatherSound(string? Today, string[] Backgrounds, string[] Stopped);

public sealed partial class SoundDirector
{
    public static bool IsWeatherCue(string cue) =>
        (cue.Contains(':') || cue.EndsWith("-texture",StringComparison.Ordinal) ? CueId(cue) : cue)
            is "rain" or "wind" or "thunder" or "thunderroll";

    // Include raw matches that disappear after quotation and memory filtering.
    // A clipped page could otherwise reinterpret the fragment as a new event.
    internal static bool MentionsWeather(string passage) =>
        AmbientClues.Any(c => IsWeatherCue(c.Id) && c.Match.IsMatch(passage)) ||
        EffectClues.Any(c => IsWeatherCue(c.Id) && c.Match.IsMatch(passage));

    // The stage only sees a short acoustic lead-in. Reconstruct the weather
    // separately from the cached cues in this particular saved opening, so a
    // long passage or a page break at a choice cannot cut a storm short.
    internal static SceneWeatherSound? SceneWeather(PublishedBook edition, SavedRun reading, SourceAudio? score,
        PassageLayout.PassageParts parts, int from, int through)
    {
        var scene = edition.Scene(reading.State.SceneId);
        var sky = WeatherOutlook.At(edition, scene, reading).Today;
        var cuts = score is null ? null : edition.Metadata.WeatherSoundBreaks?.GetValueOrDefault(parts.Scene.Id);
        if (sky is null && cuts is null && (score is null || !score.MentionsWeather && score.WeatherStops.Count == 0 &&
            !score.Sounds.Any(s => IsWeatherCue(s.Cue)))) return null;
        var beds = new List<string>(3);
        var stopped = new List<string>(3);
        var text = reading.Moments[^1].Text;
        // Use the source passage's coordinates, including when a character
        // reads just a portion of the chapter. Never cut the previous screen.
        var boundary = -1;
        if (cuts is not null && parts.ArrivalStart is int origin)
            foreach (var cut in cuts)
            {
                var at = origin + parts.Opening.Position(cut) - parts.OpeningOffset;
                // A reflowed page may begin with the tail of the old scene.
                // Retire its weather once the next scene has a full sentence
                // on this page. A clipped lead-in alone can precede a stop.
                if (at >= through || at > from && !text.AsSpan(at,through-at).ContainsAny(".!?\n")) break;
                if (at >= origin) boundary = at;
            }
        int End(PassageSound sound)
        {
            if (parts.ArrivalStart is not int arrival) return -1;
            var start = parts.Opening.Position(sound.Start) - parts.OpeningOffset + arrival;
            var end = parts.Opening.Position(sound.Start + sound.Length) - parts.OpeningOffset + arrival;
            return start >= arrival && end <= text.Length && end - start == sound.Length &&
                text.AsSpan(start, sound.Length).SequenceEqual(parts.Scene.Passage.AsSpan(sound.Start, sound.Length))
                ? end : -1;
        }
        void Resolve(string cue, bool opening)
        {
            var stop = boundary;
            var last = -1;
            var sustained = false;
            var continuing = false;
            if (score is not null)
            {
                foreach (var marker in score.WeatherStops)
                {
                    if (marker.Cue != cue && marker.Cue != StorySound.Silence) continue;
                    var end = End(marker);
                    if (end > stop && end <= through) stop = end;
                }
                foreach (var sound in score.Sounds)
                {
                    if (sound.Cue != cue && !(cue == "thunderroll" && sound.Cue == "thunder")) continue;
                    var end = End(sound);
                    if (end < 0) continue;
                    // A timed onset overrides the general outlook. Do not start
                    // thunder on the page where the reader only sees lightning.
                    opening = false;
                    if (end > through || end <= last) continue;
                    // A single clap belongs to its word, never to the next page.
                    if (sound.Cue == "thunder") continue;
                    last = end;
                    var start = end - sound.Length;
                    var prefix = Math.Max(parts.ArrivalStart!.Value, start - 24);
                    sustained = sound.Design?.Mode != "once" && (cue != "thunderroll" ||
                        !SingleRoll.IsMatch(text.AsSpan(start, sound.Length)) &&
                        !SinglePrefix.IsMatch(text.AsSpan(prefix, start - prefix)));
                    if (end <= from) continuing = sustained && end >= stop;
                }
            }
            // A whole page may include a time cut after a sound. Preserve
            // the word-timed onset there, while keeping later pages quiet.
            if (stop >= 0 && last < stop && last <= from) stopped.Add(cue);
            else if (opening || continuing || sustained && cue == "thunderroll") beds.Add(cue);
        }
        Resolve("wind", sky is "wind" or "windy-clouds" or "windy-rain" || sky is null && scene.Ambience == "wind");
        Resolve("rain", sky is "rain" or "light-rain" or "sunshowers" or "windy-rain" || sky is null && scene.Ambience == "rain");
        // A storm can be dry. Lightning alone establishes no audible thunder.
        Resolve("thunderroll", sky == "storm" || sky is null && scene.Ambience == "thunderroll");
        return new(sky, beds.ToArray(), stopped.ToArray());
    }

    internal static bool WeatherAllows(SoundFrame frame, string cue)
    {
        if (cue == "birds")
            return frame.EnvironmentKind is not ("rain" or "storm" or "snow" or "fog" or "dark") &&
                frame.Weather?.Today is not ("rain" or "light-rain" or "windy-rain" or "sunshowers" or
                    "storm" or "lightning" or "snow" or "sleet" or "hail" or "fog" or "clear-night" or
                    "starry-night" or "partly-cloudy-night");
        if (frame.Weather is { } sky && IsWeatherCue(cue))
        {
            if (sky.Stopped.Contains(cue)) return false;
            // A clipped fragment may start in a memory or a quotation. Only
            // the complete source can establish the weather at that point.
            return sky.Backgrounds.Contains(cue) ||
                frame.Anchors.Any(anchor => anchor.Cue == cue);
        }
        return cue switch
        {
            "rain" => frame.EnvironmentKind is not ("snow" or "fog" or "wind") &&
                (frame.EnvironmentKind != "storm" || frame.EnvironmentAmbient == "rain"),
            "thunder" => frame.EnvironmentKind is not ("rain" or "snow" or "fog" or "wind"),
            "thunderroll" => frame.EnvironmentKind is not ("storm" or "rain" or "snow" or "fog" or "wind"),
            _ => true
        };
    }

    private static readonly Regex AbsentWeather = Clue(
        @"\b(?:(?:no|stopped|ceased|ended|couldn['’]t hear|didn['’]t hear)\s*$|prévoyait|annonçait|se souvenait|ne .{0,16}plus)\b");
    private static readonly Regex SilentRain = Clue(
        @"\b(?:rain(?:ing)?|drizzle|pluie)\b[^.!?;\n]{0,80}\b(?:inaudible|silent(?:ly)?|in silence|without a sound|too (?:light|fine|thin) to (?:hear|make a sound)|silencieuse|sans bruit|" +
        ManuscriptWeather.DistantPlace + @")\b");
    private static readonly Regex SingleRoll = Clue(
        @"\b(?:single|solitary|once|travelled away|traveled away|faded|died away|unique|une seule fois)\b");
    private static readonly Regex SinglePrefix = Clue(@"\b(?:single|solitary|lone|une seule)\s+$");
    private static readonly Regex TimeBreak = Clue(
        @"(?:^|[.!?\n]\s*)(?:(?:(?:at|after|on|in|by) (?:\w+ ){0,5})?(?:(?:the )?(?:next|following)|another) (?:day|morning|night|evening|afternoon)|" +
        @"the next thing \w+ knew,? it was (?:morning|daylight)|" +
        @"the next time (?:it (?:rained|snowed)|the storm)|(?:a )?(?:\w+ )?(?:days?|weeks?|months?|years?|fortnight) (?:later|after)|" +
        @"in the \w+ (?:week|month|year)|in the (?:days|weeks|months) (?:afterward|afterwards|that followed)|" +
        @"le lendemain|(?:\w+ )?(?:jours?|semaines?|mois|ans?) plus tard)\b");

    internal static IReadOnlyList<PassageSound> WeatherStops(string passage)
    {
        var text = AudibleText(passage);
        var stops = new List<PassageSound>();
        if (SilentRain.IsMatch(text)) stops.Add(new(0,0,"rain"));
        foreach (Match match in TimeBreak.Matches(text))
            if (match.Index > 0) stops.Add(new(match.Index, match.Length, StorySound.Silence));
        foreach (Match match in Hush.Matches(text))
            if (AudibleOccurrence(text, match)) stops.Add(new(match.Index, match.Length, StorySound.Silence));
        foreach (var (cue,pattern) in Stops)
        {
            if (!IsWeatherCue(cue)) continue;
            foreach (Match match in pattern.Matches(text))
                if (AudibleOccurrence(text,match) && !Expectation.IsMatch(text.AsSpan(Math.Max(0,match.Index-16)..match.Index)))
                    stops.Add(new(match.Index,match.Length,cue));
        }
        return stops;
    }

    private static readonly Regex Expectation = Clue(@"\buntil (?:the )?$");

    private static bool AudibleWeather(string cue, string text, Match match)
    {
        if (!IsWeatherCue(cue)) return true;
        var before = text.AsSpan(Math.Max(0,match.Index-140)..match.Index);
        const string boundaries = ".!?;\n";
        before = before[(before.LastIndexOfAny(boundaries)+1)..];
        var end = match.Index + match.Length;
        var after = text.AsSpan(end,Math.Min(100,text.Length-end));
        var split = after.IndexOfAny(boundaries);
        if (split >= 0) after = after[..split];
        if (ManuscriptWeather.IsNonCurrent(before) || ManuscriptWeather.IsNonCurrent(after) ||
            AbsentWeather.IsMatch(before.TrimEnd())) return false;
        if (cue != "rain") return true;
        return !SilentRain.IsMatch(text.AsSpan(match.Index,Math.Min(180,text.Length-match.Index)));
    }
}
