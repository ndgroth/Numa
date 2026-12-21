using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

/// <summary>Extracts public weather codes locally when preparing an edition.</summary>
public static partial class ManuscriptWeather
{
    // Keep an ambiguous or very long passage from contributing conditions on
    // an unrelated later day. Never read beyond the first intervention.
    private const int OpeningLimit = 24000;

    internal static bool IsNonCurrent(ReadOnlySpan<char> clause) =>
        Tomorrow().IsMatch(clause) || Forecast().IsMatch(clause) || Reported().IsMatch(clause);

    internal static bool HasWeather(ReadOnlySpan<char> text) => WeatherWord().IsMatch(text);
    internal static bool StartsNextDay(ReadOnlySpan<char> text) => NextDay().IsMatch(text);
    internal static bool IsRecollection(ReadOnlySpan<char> text) => Memory().IsMatch(text);
    internal const string RainStopped = "rain-stopped";

    // Called after the page scanner has excluded dialogue, memories,
    // reported conditions, questions and speculation. An end to rain
    // does not imply sunshine or even a change in cloud cover.
    internal static string? Change(ReadOnlySpan<char> clause)
    {
        if (!HasWeather(clause)) return null;
        if (EndOfRain().IsMatch(clause)) return RainStopped;
        return Uncertain().IsMatch(clause) ? null : Code(Conditions(clause));
    }

    [GeneratedRegex(@"\b(?:(?:rain|drizzle) (?:had |has )?(?:just )?(?:stopped|ceased|ended)|it (?:had |has )?stopped raining|la pluie (?:avait cessé|a cessé|cessa))\b", Options)]
    private static partial Regex EndOfRain();

    public static IReadOnlyDictionary<string, WeatherOutlook> Analyze(BookEdition book)
    {
        var result = new Dictionary<string, WeatherOutlook>(StringComparer.Ordinal);
        foreach (var scene in book.Scenes)
        {
            if (PovChoices.IsPicker(book, scene)) continue;
            var end = scene.Interventions.Count == 0 ? scene.Passage.Length : scene.Interventions[0].Offset;
            var outlook = Observe(scene.Passage[..Math.Min(end, OpeningLimit)]);
            if (outlook != WeatherOutlook.Unknown) result.Add(scene.Id, outlook);
        }

        // CharacterReading expands a verbatim entry into the chapter opening.
        // Share that exact opening, never every scene with the same chapter number.
        var knownChapters = book.Scenes.Where(s => s.ViewpointId == "source-narrator" && result.ContainsKey(s.Id))
            .Select(s => s.Chapter).ToHashSet();
        foreach (var role in book.Scenes)
            if (knownChapters.Contains(role.Chapter) && !PovChoices.IsPicker(book, role) &&
                PovChoices.ChapterOpening(book, role) is { Start: 0 } entry &&
                result.TryGetValue(entry.Chapter.Id, out var chapter))
                result[role.Id] = chapter;
        return result;
    }

    public static WeatherOutlook Observe(string passage)
    {
        var opening = passage[..Math.Min(passage.Length, OpeningLimit)];
        if (!WeatherWord().IsMatch(opening)) return WeatherOutlook.Unknown;
        char[]? narration = null;
        foreach (var quote in SpeechAttribution.QuotationRanges(opening))
        {
            narration ??= opening.ToCharArray();
            narration.AsSpan(quote).Fill(' ');
        }
        ReadOnlySpan<char> text = narration is null ? opening : narration;
        var today = Sky.Unknown;
        var tomorrow = Sky.Unknown;
        bool first = true, followingDay = false, pastNoon = false;
        int memoryEnds = 0;
        foreach (var range in text.SplitAny(".!?…;\n"))
        {
            if (range.Start.Value < memoryEnds) continue;
            var sentence = text[range].Trim();
            if (sentence.IsEmpty || range.End.Value < text.Length && text[range.End.Value] == '?') continue;
            // A recollection or an image can continue across sentence breaks.
            if (Memory().IsMatch(sentence))
            {
                var newline = text[range.End.Value..].IndexOf('\n');
                memoryEnds = newline < 0 ? text.Length : range.End.Value + newline;
                continue;
            }
            if (!first && TimeJump().IsMatch(sentence)) break;
            foreach (var cut in Speculation().EnumerateMatches(sentence))
            {
                sentence = sentence[..cut.Index];
                break;
            }
            if (sentence.IsEmpty) continue;
            if (Reported().IsMatch(sentence)) continue;
            // "The following morning" can introduce a chapter. It moves to
            // tomorrow only if the passage already established the first day.
            if (!first && (StartsNextDay(sentence) || pastNoon && Dawn().IsMatch(sentence)))
            {
                if (followingDay) break;
                followingDay = true;
                pastNoon = false;
            }
            first = false;
            if (PastNoon().IsMatch(sentence)) pastNoon = true;
            if (!WeatherWord().IsMatch(sentence) || Uncertain().IsMatch(sentence)) continue;

            // A forecast does not advance the narration. The next chapter,
            // the next scene or a future choice is never a weather source.
            if (Tomorrow().IsMatch(sentence))
            {
                if (!followingDay) tomorrow |= Conditions(sentence, forecast: Prediction().IsMatch(sentence));
                continue;
            }
            if (Forecast().IsMatch(sentence)) continue;
            if (followingDay) tomorrow |= Conditions(sentence);
            else today |= Conditions(sentence);
        }
        return new(Code(today), Code(tomorrow));
    }

    [Flags]
    private enum Sky
    {
        Unknown = 0, Clear = 1, Cloud = 2, PartlyCloudy = 4, Overcast = 8, Night = 16, Stars = 32,
        Wind = 64, Rain = 128, Drizzle = 256, Thunder = 512, Lightning = 1024, OverheadCrack = 2048,
        Fog = 4096, Mist = 8192, Snow = 16384, Sleet = 32768, Hail = 65536, Sunshower = 131072
    }

    private static string? Code(Sky sky)
    {
        bool Has(Sky test) => (sky & test) != 0;
        bool rain = Has(Sky.Rain | Sky.Drizzle);
        if (Has(Sky.Thunder) || rain && Has(Sky.OverheadCrack | Sky.Lightning)) return "storm";
        if (Has(Sky.Lightning)) return "lightning";
        if (Has(Sky.Hail)) return "hail";
        if (Has(Sky.Sleet)) return "sleet";
        if (Has(Sky.Snow)) return "snow";
        if (Has(Sky.Sunshower)) return "sunshowers";
        if (rain && Has(Sky.Wind)) return "windy-rain";
        if (Has(Sky.Drizzle)) return "light-rain";
        if (rain) return "rain";
        if (Has(Sky.Fog)) return "fog";
        if (Has(Sky.Mist)) return "mist";
        if (Has(Sky.Wind)) return Has(Sky.Cloud | Sky.PartlyCloudy | Sky.Overcast) ? "windy-clouds" : "wind";
        if (Has(Sky.PartlyCloudy)) return Has(Sky.Night) ? "partly-cloudy-night" : "partly-cloudy";
        if (Has(Sky.Overcast)) return "mostly-cloudy";
        if (Has(Sky.Cloud)) return "cloudy";
        if (Has(Sky.Stars)) return "starry-night";
        if (Has(Sky.Clear)) return Has(Sky.Night) ? "clear-night" : "clear";
        return null;
    }

    private static Sky Conditions(ReadOnlySpan<char> sentence, bool forecast = false)
    {
        var result = Sky.Unknown;
        foreach (var (sky, evidence, prediction) in Signals)
            if (evidence.IsMatch(sentence) || forecast && prediction?.IsMatch(sentence) == true)
                result |= sky;
        return result;
    }

    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    private static Regex Words(string alternatives) => new(@"\b(?:" + alternatives + @")\b", Options);
    // Require a physical observation for an active condition. A weather noun
    // alone suffices only inside an expressly dated forecast.
    private static readonly (Sky Sky, Regex Observation, Regex? Forecast)[] Signals =
    [
        (Sky.Rain, Words(@"it (?:is |was |kept |started )?(?:still )?rain(?:s|ed|ing)|it['’]s raining|(?:began|started|starts|begins) to rain|" +
            @"rain (?:is |was |kept )?(?:still )?(?:fall(?:s|ing)?|fell|beat(?:s|ing)?|came|comes|coming|drums?|drumm(?:ed|ing)|pour(?:s|ed|ing)?|lash(?:ed|es|ing)|drove|drives|blew|woke|" +
            @"pelt(?:s|ed|ing)|patter(?:s|ed|ing)?|tapp(?:ed|ing)|taps|hits?|starts?|started|begins?|began|continued|continues|rattled|pounded|ticked|washed|worked|making|spotted|darkened|made|found|heavy)|" +
            @"rain (?:had |has )?(?:just )?(?:started|begun)|(?:heavy|driving|pouring|steady|hard) rain|(?:out|outside|stood|walked|standing) in the rain|" +
            @"rain (?:on|against) the (?:roof|glass|windows?|pane|pavement)|water (?:was )?(?:beating down|drumming) on the (?:flat |low )?roof|" +
            @"shower (?:soaking|darkened)|under (?:a|another) shower|rainwater (?:was |is )?running down the outside|" +
            @"il (?:pleut|pleuvait|plut)|pluie (?:tombe|tombait|frappe|frappait|battait|bat|ruisselait)|sous la pluie"), Words("rain|rainy|raining|pluie|pleuvra")),
        (Sky.Sunshower, Words("sunshowers?|rain fell in (?:bright |full )?sunshine"), null),
        (Sky.Drizzle, Words(@"(?:fine|light) rain|(?:it )?(?:was|is) drizzling|drizzle (?:fell|falls)|bruine (?:tombe|tombait)|pluie fine"), Words("drizzle|bruine")),
        (Sky.Wind, Words(@"(?:wind|gust|breeze) (?:was |is |kept |had )?(?:blow(?:s|ing)?|blew|whistled|whistles|howled|howls|howling|rose|rattled|stirred|picked up|whipped|gusted|bringing|lifted)|" +
            @"(?:lifting|lifted|rustling|fluttering) in the wind|rain (?:blew in|was coming sideways)|wind (?:had )?blown the rain|" +
            @"wind in (?:his|her|their|my|our) (?:\w+ ){0,3}hair|windy (?:morning|day|evening|night)|(?:strong|cold|gusty) wind|vent (?:souffle|soufflait|se lève|se leva)"), Words("wind|windy|vent")),
        (Sky.Thunder, Words(@"thunder (?:went on |was |is )?(?:rolls?|rolled|rolling|rumbles?|rumbled|rumbling|cracked|boomed|woke|shook|broke|came close|coming in)|(?:roll|clap|crack|peal|rumble) of thunder|" +
            @"thunderclap|(?:thunder)?storm (?:broke|raged|was raging|is raging|rages|battered)|tonnerre (?:gronde|grondait|gronda)|orage (?:éclata|éclate)"), Words("thunderstorms?|storm|thunder|orage")),
        (Sky.Lightning, Words(@"lightning (?:flashed|flashes|struck|lit)|(?:flash|bolt) of lightning|there was lightning|un éclair (?:zébra|illuminait)"), Words("lightning")),
        (Sky.OverheadCrack, Words("crack overhead"), null),
        (Sky.Cloud, Words(@"(?:low|dark|grey|gray|heavy) clouds?|bank of clouds?|clouds? (?:came|rolled|covered|hung|gathered|filled)|cloudy (?:morning|day|evening|night|sky)|sky (?:was|is) (?:cloudy|gr[ae]y)|ciel (?:était |est )?(?:nuageux|gris|couvert)"), Words("cloudy|nuageux")),
        (Sky.Overcast, Words("mostly cloudy|overcast (?:day|sky|morning)|(?:sky|it) (?:was|is) overcast"), Words("overcast")),
        (Sky.PartlyCloudy, Words("partly cloudy|partiellement nuageux"), null),
        (Sky.Clear, Words(@"(?:clear|clear blue|blue|cloudless) (?:sky|skies|night)|sky (?:is|was) (?:blue|clear|cloudless)|sun (?:shines|shone|was shining|is shining)|sunny (?:day|morning|afternoon)|ciel (?:était |est )?(?:bleu|dégagé|clair)|soleil (?:brille|brillait)"), Words("sunny|ensoleillé")),
        (Sky.Night, Words("night|nuit"), null),
        (Sky.Stars, Words("starry (?:night|sky)|stars (?:shone|twinkled) (?:above|overhead)|ciel étoilé"), null),
        (Sky.Snow, Words(@"it (?:is |was )?snow(?:s|ed|ing)|it['’]s snowing|snow(?:flakes)? (?:was |is )?(?:fell|falls?|falling|drifted|swirled)|through (?:the )?heavy snow|il (?:neige|neigeait)|neige (?:tombe|tombait)"), Words("snow|neige|neigera")),
        (Sky.Sleet, Words("sleet (?:fell|lashed|hit|beat)|it (?:is|was) sleeting"), Words("sleet")),
        (Sky.Hail, Words("hail(?:stones)? (?:fell|pelted|hit|beat|rattled)|it (?:is|was) hailing|il grêle"), Words("hail|grêle")),
        (Sky.Fog, Words(@"fog (?:rolled|covered|hid|settled|drifted|thickened|hung)|(?:thick|dense) fog|it (?:was|is) foggy|brouillard (?:épais|couvrait|se lève)"), Words("fog|foggy|brouillard")),
        (Sky.Mist, Words(@"mist (?:rolled|rose|settled|hung|drifted)|brume (?:se leva|montait|couvrait)"), Words("mist|brume"))
    ];

    [GeneratedRegex(@"\b(?:rain(?:s|y|ed|ing|water)?|shower|drizzl\w*|windy?|breeze|gust|thunder\w*|lightning|crack|cloud\w*|overcast|sky|skies|stars?|starry|sun(?:ny|showers?)?|night|fog\w*|mist|snow\w*|sleet\w*|hail\w*|storm|roof|pleu\w*|pluie|plut|bruine|vent|tonnerre|éclair|orage|ciel|soleil|neig\w*|grêle|brouillard|brume|nuageux|ensoleillé)\b", Options)]
    private static partial Regex WeatherWord();
    [GeneratedRegex(@"\A(?:once,|(?:he|she|they|i|we) (?:remembered|recalled|pictured|imagined|dreamt)\b|(?:the|a) (?:picture|photograph|painting) (?:showed|depicted)\b)", Options)]
    private static partial Regex Memory();
    [GeneratedRegex(@"\b(?:if|unless|like|as though|imagin\w*|dream\w*|recall\w*|remember\w*|souven\w*)\b", Options)]
    private static partial Regex Speculation();
    internal const string DistantPlace = @"(?:across|on) the (?:other|far) side of (?:the )?(?:harbou?r|bay|river|lake|valley|hills?|mountains?|island|town|city)|de l['’]autre côté (?:du port|de la baie|du fleuve|de la rivière)";
    [GeneratedRegex(@"\b(?:memory|photograph\w*|photo|picture|painting|once|used to|yesterday|last (?:night|week|year)|earlier|ago|offshore|without reaching|out of sight|at home in|hier|jadis|autrefois|" + DistantPlace + @")\b", Options)]
    private static partial Regex Reported();
    [GeneratedRegex(@"\b(?:never|not|no|wasn['’]t|isn['’]t|might|may|would|perhaps|could have|wish\w*|(?:stopped|stop|ceased) (?:raining|snowing)|(?:rain|snow|wind|fog|storm) (?:had |has )?(?:stopped|ceased|ended|dropped|cleared|passed)|si|jamais|pas|peut-être)\b", Options)]
    private static partial Regex Uncertain();
    [GeneratedRegex(@"\b(?:(?:days|weeks?|months?|years?|mondays|tuesdays|wednesdays|thursdays|fridays|saturdays|sundays) (?:later|passed)|\A(?:the )?(?:next|following) (?:week|month|year)|(?:jours|semaines|mois|ans) plus tard)\b", Options)]
    private static partial Regex TimeJump();
    [GeneratedRegex(@"\A(?:(?:by |on )?(?:the )?(?:next|following) (?:day|morning|afternoon|evening|night)|the day after|le lendemain)\b", Options)]
    private static partial Regex NextDay();
    [GeneratedRegex(@"\b(?:that (?:afternoon|evening|night)|at (?:night|dusk|sunset)|went to bed|after sunset|ce soir|à la tombée de la nuit)\b", Options)]
    private static partial Regex PastNoon();
    [GeneratedRegex(@"\b(?:(?:at|before) dawn|at sunrise|à l['’]aube)\b", Options)]
    private static partial Regex Dawn();
    [GeneratedRegex(@"\b(?:tomorrow|demain)\b", Options)]
    private static partial Regex Tomorrow();
    private const string PredictionTerms = @"forecast|predict\w*|expected|prévu\w*|prévision\w*|neigera|pleuvra";
    [GeneratedRegex(@"\b(?:" + PredictionTerms + @"|will)\b", Options)]
    private static partial Regex Forecast();
    [GeneratedRegex(@"\b(?:" + PredictionTerms + @"|will (?:rain|snow|be|bring))\b", Options)]
    private static partial Regex Prediction();
}
