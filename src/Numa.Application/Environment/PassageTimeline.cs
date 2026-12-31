using Numa.Core;

namespace Numa.Web.Services;

// The clock is a projection of the passage. Rereading it never takes a turn.
internal sealed class PassageTimeline(LightingCue opening, StoryCalendar? calendar, int? startMinute,
    bool weatherOverride = false, bool shared = false, int elapsedBefore = 0)
{
    private const int MaximumCues = 128;
    private readonly LightingCue scene = opening;
    private readonly bool standard = calendar is null or { MinutesPerDay: 1440 };
    private LightingCue current = opening;
    private int? day = startMinute / 1440;
    private int estimatedMilliseconds;
    private bool started;
    private int elapsed;
    private bool approximate = startMinute == null && opening.Minute != null;

    // Keep an established clock through a nearby exchange. The saved
    // environment supplies today's weather, not an earlier forecast.
    internal void Restore(string text, bool sameWeather = false)
    {
        foreach (var block in CorrespondenceLayout.Page(text))
        {
            if (block.IsCorrespondence) continue;
            foreach (var (_, light, weather, exact, duration) in ManuscriptLighting.PageCues(block.Text))
            {
                ObserveTime(light.Phase, exact, duration);
                current = ReadingLighting.ApplyPage(current,light,sameWeather ? weather : null,scene.Sky,weatherOverride);
            }
        }
    }

    public IReadOnlyList<LightingCue> Read(IReadOnlyList<PassageBlock> blocks)
    {
        var cues = new List<LightingCue>();
        void Add(LightingCue cue, int end, bool paced = false)
        {
            current = cue;
            var next = cue with { End = end, Paced = paced, ClockLabel = Label() };
            if (cues.Count > 0)
            {
                var previous = cues[^1];
                if (previous.End == end) { cues[^1] = next; return; }
                if (next == (previous with { End = end, Paced = paced })) return;
            }
            cues.Add(next);
        }
        if (blocks.Any(b => b.BeginsArrival)) current = new(0);
        Add(current, 0);
        var offset = 0;
        foreach (var block in blocks)
        {
            if (cues.Count >= MaximumCues) break;
            var word = block.WordStart;
            var position = 0;
            if (block.BeginsArrival)
            {
                started = false;
                estimatedMilliseconds = 0;
                elapsed = 0;
                day = startMinute / 1440;
                approximate = day == null && scene.Minute != null;
                Add(scene, word + 1);
            }

            // A shared page may have quotation marks but no cast attribution.
            using var quotes = SpeechAttribution.QuotationRanges(block.Text).GetEnumerator();
            var quoted = block.Speaker == null && !block.IsCorrespondence && quotes.MoveNext();
            var timedSentence = false;
            var spoken = false;
            // Solo screens use absolute word offsets. Shared screens use
            // UTF-16 offsets in the rendered paragraphs without separators.
            void Through(int end)
            {
                while (position < end && cues.Count < MaximumCues)
                {
                    var index = position++;
                    if (char.IsWhiteSpace(block.Text[index])) continue;
                    if (index == 0 || char.IsWhiteSpace(block.Text[index - 1])) word++;
                    if (block.IsCorrespondence || position < block.Text.Length && !char.IsWhiteSpace(block.Text[position]))
                        continue;
                    while (quoted && index >= quotes.Current.End.Value) quoted = quotes.MoveNext();
                    var dialogue = block.Speaker != null
                        ? block.VoicedLength == 0 || index < block.VoicedLength
                        : quoted && index >= quotes.Current.Start.Value;
                    estimatedMilliseconds += Estimate(block.Text, index, dialogue, spoken, ref timedSentence);
                    spoken = dialogue;
                    if (estimatedMilliseconds < 60_000) continue;
                    estimatedMilliseconds -= 60_000;
                    Advance(1);
                    Add(current, shared ? offset + position : word, paced: true);
                }
            }

            if (!block.IsCorrespondence && block.Speaker == null)
            {
                foreach (var (end, light, weather, exact, duration) in ManuscriptLighting.PageCues(block.Text))
                {
                    Through(end);
                    if (cues.Count >= MaximumCues) break;
                    if (exact != null || duration != null || light.Phase != null)
                    {
                        ObserveTime(light.Phase, exact, duration);
                        timedSentence = true;
                    }
                    var next = ReadingLighting.ApplyPage(current, light, weather, scene.Sky, weatherOverride);
                    Add(next, shared ? offset + end : word);
                }
            }
            Through(block.Text.Length);
            started = true;
            offset += block.Text.Length;
        }
        return cues;
    }

    // Use the rhythm of an exchange only where the author left time open.
    // Spoken lines include a pause for the reply. A narrated sentence gets
    // a short beat regardless of its length. A document has no playing time.
    private static int Estimate(string text, int index, bool dialogue, bool continuing, ref bool timedSentence)
    {
        if (dialogue) return continuing ? 400 : 1400;
        if (text[index] is not ('.' or '!' or '?' or '…')) return 0;
        var estimate = timedSentence ? 0 : 5000;
        timedSentence = false;
        return estimate;
    }

    private void ObserveTime(string? phase, int? exact, int? duration)
    {
        var at = exact ?? ReadingLighting.Minute(phase);
        if (at is int minute)
        {
            // A new chapter can open with "the next morning" already
            // reflected in its starting date. Only roll an established day.
            var overnight = duration == 1440 && started || current.Minute - minute >= 6 * 60;
            if (overnight) day++;
            else if (exact == null && minute <= current.Minute) return;
            SetMinute(minute);
            estimatedMilliseconds = 0;
            approximate = exact == null;
        }
        else if (duration is int minutes)
        {
            Advance(minutes);
        }
        started = true;
    }

    internal void Advance(int minutes)
    {
        if (minutes <= 0) return;
        elapsed = (int)Math.Min(int.MaxValue, (long)elapsed + minutes);
        if (current.Minute is not int minute) return;
        var total = (long)minute + minutes;
        day += (int)(total / 1440);
        SetMinute((int)(total % 1440));
    }

    private void SetMinute(int minute)
    {
        // A time jump can cross dawn or dusk without naming it. A lamp or
        // an explicit blackout is independent of the light from outside.
        var daylight = minute is >= 360 and < 1080;
        var wasDay = current.Minute is >= 360 and < 1080;
        var changed = current.Minute == null || daylight != wasDay;
        var light = changed && (daylight ? current.Light is "moon" or "dark" : current.Light == "daylight")
            ? null : current.Light;
        current = current with { Minute = minute, Light = light };
    }

    private string? Label()
    {
        if (!standard) return null;
        if (current.Minute is not int minute)
            return elapsed == 0 ? null : ReadingContext.ElapsedTime((int)Math.Min(int.MaxValue, (long)elapsedBefore + elapsed));
        if (day is int date)
            return ReadingContext.StoryClock(calendar, (int)Math.Min(int.MaxValue, date * 1440L + minute));
        return (approximate ? "≈ " : "") + $"{minute / 60:D2}:{minute % 60:D2}";
    }
}
