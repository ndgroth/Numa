using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SceneLighting(string? Phase = null, string? Light = null)
{
    public static SceneLighting Empty { get; } = new();

    internal static bool IsPhase(string value) =>
        value is "predawn" or "dawn" or "morning" or "afternoon" or "golden" or "evening" or "night" or "midnight" or "overnight";

    internal static void Validate(BookEdition book, IReadOnlyDictionary<string, SceneLighting>? entries)
    {
        if (entries is null) return;
        if (entries.Count > book.Scenes.Count)
            throw new BookValidationException("Supply at most one lighting entry per scene.");
        foreach (var (id, cue) in entries)
            if (book.FindScene(id) is not { } scene || PovChoices.IsPicker(book, scene) ||
                cue is null || cue == Empty || cue.Phase is { } phase && !IsPhase(phase) ||
                cue.Light is not (null or "warm" or "candle" or "cool" or "dark" or "moon" or "daylight" or "neutral"))
                throw new BookValidationException($"Invalid lighting for scene '{id}'.");
    }
}

public static partial class ManuscriptLighting
{
    private const int MaximumCharacters = 8192;
    private const int MaximumCues = 32;
    private const int OpeningLimit = 120;
    private static readonly char[] Boundaries = ['.', '!', '?', '…', ';', '\n'];

    // The opening can precede the character's focus sentence. Never borrow
    // the light from another viewpoint, a later paragraph or a future choice.
    public static IReadOnlyDictionary<string, SceneLighting> Analyze(BookEdition book)
    {
        var result = new Dictionary<string, SceneLighting>(StringComparer.Ordinal);
        foreach (var scene in book.Scenes)
        {
            if (PovChoices.IsPicker(book, scene)) continue;
            var (source, start, end) = PovChoices.ChapterOpening(book, scene) ??
                (scene, 0, scene.Interventions.Count == 0 ? scene.Passage.Length : scene.Interventions[0].Offset);
            var opening = source.Passage[start..Math.Min(end, start + MaximumCharacters + 1)];
            var lighting = Latest(Scan(opening, openingOnly: true).Select(c => (c.End, c.Lighting)));
            if (lighting != SceneLighting.Empty) result.Add(scene.Id, lighting);
        }
        return result;
    }

    public static SceneLighting Observe(string passage) => Latest(Cues(passage));

    private static SceneLighting Latest(IEnumerable<(int End, SceneLighting Lighting)> cues)
    {
        string? phase = null, light = null;
        foreach (var (_, cue) in cues)
        {
            phase = cue.Phase ?? phase;
            light = cue.Light ?? light;
        }
        return phase == null && light == null ? SceneLighting.Empty : new(phase, light);
    }

    // End is the exclusive UTF-16 position in the original block. The reader
    // can reveal a change only once its evidence reaches the displayed page.
    public static IEnumerable<(int End, SceneLighting Lighting)> Cues(string passage) =>
        Scan(passage, openingOnly: false).Select(c => (c.End, c.Lighting));

    internal static IEnumerable<(int End, SceneLighting Lighting, string? Weather, int? ClockMinute, int? ElapsedMinutes)>
        PageCues(string passage) => Scan(passage, openingOnly: false, page: true);

    private static IEnumerable<(int End, SceneLighting Lighting, string? Weather, int? ClockMinute, int? ElapsedMinutes)>
        Scan(string passage, bool openingOnly, bool page = false)
    {
        var clipped = passage.Length > MaximumCharacters;
        var text = clipped ? passage[..MaximumCharacters] : passage;
        var weather = page && ManuscriptWeather.HasWeather(text);
        var timed = page && TimeHint().IsMatch(text);
        if (!weather && !timed && !Signal().IsMatch(text)) yield break;
        char[]? narration = null;
        foreach (var quote in SpeechAttribution.QuotationRanges(text))
        {
            narration ??= text.ToCharArray();
            narration.AsSpan(quote).Fill(' ');
            // A whole sentence inside a quotation cannot pull a later
            // sentence forward into the opening.
            if (text.AsSpan(quote).IndexOfAny(Boundaries) >= 0) narration[quote.Start] = '.';
        }
        if (narration != null) text = new string(narration);
        if (timed) text = text.Replace('\u00a0', ' ').Replace('\u202f', ' ');
        var memory = false;
        var count = 0;
        for (var start = 0; start < text.Length;)
        {
            var end = timed ? TimedClauseEnd(text, start) : text.IndexOfAny(Boundaries, start);
            if (end < 0 && clipped) yield break;
            if (end < 0) end = text.Length;
            while (start < end && char.IsWhiteSpace(text[start])) start++;
            memory |= Memory().IsMatch(text.AsSpan(start, end - start)) ||
                ManuscriptWeather.IsRecollection(text.AsSpan(start, end - start));
            if (!memory && start < end && (end == text.Length || text[end] != '?') &&
                !ManuscriptWeather.IsNonCurrent(text.AsSpan(start, end - start)) &&
                !Uncertain().IsMatch(text.AsSpan(start, end - start)))
            {
                // Merge clock and lighting evidence in source order. The two
                // may coincide at e.g. noon, which has both a phase and a time.
                var light = Signal().Match(text, start, end - start);
                var time = timed ? NarratedTime().Match(text, start, end - start) : Match.Empty;
                var nextDayApplied = false;
                while (light.Success || time.Success)
                {
                    var match = !light.Success || time.Success && time.Index <= light.Index ? time : light;
                    var through = match.Index + match.Length;
                    if (openingOnly && through > OpeningLimit) yield break;
                    var lighting = SceneLighting.Empty;
                    if (light.Success && light.Index + light.Length == through)
                    {
                        var code = light.Groups.Cast<Group>().Skip(1).First(g => g.Success).Name;
                        lighting = SceneLighting.IsPhase(code) ? new(Phase: code) : new(Light: code);
                        light = light.NextMatch();
                    }
                    int? clock = null, elapsed = null;
                    if (match == time)
                    {
                        (clock, elapsed) = ReadTime(time);
                        time = time.NextMatch();
                        if (clock == null && elapsed == null) continue;
                    }
                    // "By evening he had finished" advances the scene. The
                    // reverse order ("what he had done that morning") does not.
                    var prefix = text.AsSpan(start, match.Index - start);
                    if (LooksBack().IsMatch(prefix) ||
                        elapsed != null && !CompletedInterval(prefix, text.AsSpan(through, end - through)) ||
                        page && lighting.Phase != null && Appointment().IsMatch(prefix)) continue;
                    if (page && !nextDayApplied && lighting.Phase != null &&
                        ManuscriptWeather.StartsNextDay(text.AsSpan(start, through - start)))
                    {
                        nextDayApplied = true;
                        elapsed = 1440;
                    }
                    yield return (through, lighting, null, clock, elapsed);
                    if (++count == MaximumCues) yield break;
                }
                // The end of a sentence is the first point at which a
                // weather observation has all its qualifiers in view.
                if (weather && ManuscriptWeather.Change(text.AsSpan(start, end - start)) is { } change)
                {
                    yield return (end, SceneLighting.Empty, change, null, null);
                    if (++count == MaximumCues) yield break;
                }
            }
            if (openingOnly || end == text.Length) yield break;
            if (text[end] == '\n') memory = false;
            start = end + 1;
        }
    }

    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture;

    [GeneratedRegex(@"^(?:[—–“«""]|['‘])|\b(?:remember\w*|recall\w*|dream\w*|imagin\w*|in (?:his|her|their|my) mind|souven\w*|rêv\w*)\b", Options)]
    private static partial Regex Memory();

    [GeneratedRegex(@"\b(?:had (?:already |once |just )?(?:\w+ed|done|been|heard|said|sat|seen|gone|come|left|known|read|worn|taken|written|thought)|" +
        @"(?:did|does|do|felt|feels|worked|works|slept|sleeps) (?:much |so )?(?:better|worse)|" +
        @"(?:better|worse) (?:he|she|they|i|you|we) (?:did|does|do|feel|felt|slept|sleep)|usually|normally|always|every day)\b", Options)]
    private static partial Regex LooksBack();

    [GeneratedRegex(@"\b(?:if|unless|like|as though|perhaps|would|could(?! (?:see|make out|hear|feel|read|discern)\b)|might|should|never|not|no|without|" +
        @"\w+n['’]t|\w+['’]ll|wish\w*|hopes?|hoped|plans?|planned|meant to|due|scheduled|used to|previous|last evening|last morning|" +
        @"for (?:the |that |this )?(?:next |following )?(?:night|morning|evening|afternoon)|" +
        @"going to|wanted to|to (?:switch|turn|light)|asked|promised|told|insisted|suggested|pretended|" +
        @"si|jamais|pas|sans|peut-être|aurait|serait|sera|allumera|éteindra|prévu\w*)\b", Options)]
    private static partial Regex Uncertain();

    private const string Time = @"(?:(?:the )?(?:next|following)|that|this|by|in the|it (?:is|was)(?: already| still| now)?|it['’]s) ";
    private const string Hour = @"(?:at|by|just after|past|it (?:is|was)(?: nearly| past)?|it['’]s) ";
    private const string Lamp = @"(?:(?:the|his|her|my|a) )?(?:(?:bedside|reading|table|desk|oil|overhead|kitchen) )?(?:lamps?|lights?)";
    private const string Switch = @"(?:turn(?:s|ed)?|switch(?:es|ed)?) ";
    private const string Lit = @"(?:is |are |was |were )?(?:still )?(?:burning|lit|glowing|shining|flickering)";

    // A time phrase or visible lighting change is stronger evidence than a
    // noun alone, e.g. a morning walk, a dark coat, a spare lamp in a box.
    [GeneratedRegex(@"\b(?:" +
        @"(?<dawn>" + Hour + @"(?:dawn|daybreak|sunrise|first light)|dawn (?:broke|breaks|was breaking)|the sun (?:rose|was rising|had risen)|à l['’]aube|au lever du soleil)" +
        @"|(?<golden>late afternoon|golden hour|(?:last of|remained of|fading in) the afternoon light|(?:en |la )?fin d['’]après-midi)" +
        @"|(?<morning>" + Time + @"(?:early )?morning|morning (?:light|sun|sunlight|was come)|(?:le|ce|du) matin(?:-là)?|au petit matin)" +
        @"|(?<afternoon>" + Time + @"(?:early )?afternoon|afternoon (?:light|sun|sunlight)|" + Hour + @"noon|cet après-midi|dans l['’]après-midi|à midi)" +
        @"|(?<evening>" + Time + @"(?:early |late )?evening|" + Hour + @"(?:dusk|sunset|twilight)|(?:dusk|evening) (?:fell|came|falls|settled|was falling)|" +
            @"evening (?:light|sun)|the sun (?:set|was setting)|au crépuscule|au coucher du soleil|(?:le|ce) soir(?:-là)?|en soirée)" +
        @"|(?<midnight>" + Hour + @"midnight|(?:à|il était|il est) minuit)" +
        @"|(?<overnight>after midnight|in the middle of the night|(?:one|two|three|four|0?[1-4]) in the morning|" +
            @"après minuit|(?:une|deux|trois|quatre) heures? du matin)" +
        @"|(?<predawn>before (?:dawn|daybreak)|avant l['’]aube)" +
        @"|(?<night>" + Time + @"night|at night(?:fall)?|after (?:dark|sunset|nightfall)|" +
            @"on the (?:first|second|third|fourth|fifth|sixth|seventh) night|" +
            @"night (?:fell|falls|had fallen|was pitch black)|it was a (?:\p{L}+,? ){1,3}night|il faisait nuit|la nuit (?:tombait|tomba|est tombée)|dans la nuit)" +
        @"|(?<neutral>(?:the )?lights? (?:came back|returned|returns)|le courant (?:revint|revient))" +
        @"|(?<dark>" + Switch + @"(?:off " + Lamp + "|" + Lamp + @" off)|(?:lamps?|lights?) (?:(?:went|goes?|flickered) out|(?:is|are|was|were) off)|" +
            @"(?:room|hall|house|corridor) (?:was|is|went|grew) dark|(?:blew|blows?) out the candles?|" +
            @"in (?:the )?(?:pitch )?darkness|plunged into darkness|pitch[- ]black|(?:éteignit|éteint) la (?:lampe|lumière)|dans (?:le noir|l['’]obscurité))" +
        @"|(?<candle>candlelit|candlelight|(?:lit|lights?) (?:the|a|some) candles?|candles? (?:" + Lit + @"|flickered|flickers?)|" +
            @"aux chandelles|à la lueur (?:des|d['’]une) bougies?|allum(?:a|e) (?:une|la) bougie)" +
        @"|(?<warm>" + Switch + @"(?:on " + Lamp + "|" + Lamp + @" on)|lamplight|(?:warm|amber) (?:light|glow)|(?:lit|lights?) " + Lamp + "|" +
            Lamp + @" (?:" + Lit + @"|glowed|glows?|came on|comes on)|allum(?:a|e) la (?:lampe|lumière)|lumière chaude)" +
        @"|(?<cool>(?:fluorescent|clinical|cool white|harsh white|blue-white) (?:lights?|lighting|lamps?|tubes?|glare|glow)|" +
            @"sous les néons|(?:éclairage|lumière) fluorescent[es]?|lumière froide)" +
        @"|(?<moon>moonlight|moonlit|clair de lune|la lune brillait)" +
        @"|(?<daylight>in (?:the |broad |bright )?(?:daylight|sunlight|sunshine)|(?:daylight|sunlight) (?:came|filled|fell|poured|streamed|through)|" +
            @"en plein (?:jour|soleil)|à la lumière du jour))\b", Options)]
    private static partial Regex Signal();
}
