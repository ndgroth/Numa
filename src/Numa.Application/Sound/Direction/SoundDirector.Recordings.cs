using System.Text.RegularExpressions;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    // Keep the original cue onset. A short physical qualifier can be visible
    // after that word, but the next page and the next clause are off limits.
    private static readonly Regex ContactTail = Clue(
        @"^(?: (?:twice|once|slowly|quickly|briskly|softly|hurriedly))?(?: (?:(?:on|against|across|over|along) )?" +
        @"(?:(?:the|a|an|bare|polished|soft|thick|hard) )*(?:marble|tiles?|stone|concrete|carpet(?:ing|ed)?|rug|runner|wood(?:en)?|hardwood|parquet|(?:floor)?boards?)\b)?" +
        @"(?: (?:slowly|quickly|briskly|hurriedly))?\b");
    private static readonly Regex StoneFloor = Clue(@"\b(?:tiles?|tiled|marble|stone|concrete|slate|granite)\b");
    private static readonly Regex WoodFloor = Clue(@"\b(?:wood(?:en)?|hardwood|parquet|(?:floor)?boards?)\b");
    private static readonly Regex SoftFloor = Clue(@"\b(?:carpet(?:ing|ed)?|runner|rug)\b");
    private static readonly Regex SingleContact = Clue(
        @"\b(?:(?:one|single|a|the|her|his|its|their) (?:\w+ ){0,2}heel\b|(?:one|single) (?:\w+ )?stiletto\b|(?:heel|stiletto) (?:clicked|tapped|clacked|rang|knocked|struck)|(?:one|single) (?:\w+ )?(?:tap|click|clack|knock)|once)\b");
    private static readonly Regex CountedContact = Clue(@"\b(?:twice|two (?:\w+ )?(?:taps|clicks|clacks|knocks))\b");
    private static readonly Regex ShoeScrape = Clue(@"\b(?:scrap(?:e|ed|ing)|skid(?:ded|ding)?|scuff(?:ed|ing)?)\b");
    private static readonly Regex SetDown = Clue(@"\b(?:set|put|placed|laid|went) .{0,35}\bdown\b");
    private static readonly Regex DoubleStrike = Clue(@"\b(?:twice|double (?:tap|knock|click)|two (?:knocks|taps))\b");
    private static readonly Regex FlatHand = Clue(@"\bhand flat on (?:the )?(?:stone|counter|table|desk)\b");

    internal static string? ObjectRecording(SoundTreatment treatment)
    {
        var clip = ObjectClip(treatment.Description);
        return clip switch
        {
            "ceramic" when treatment.Description=="china tapping" => "recordedchinaclick",
            "ceramic" when SetDown.IsMatch(treatment.Evidence) => "recordedcup",
            "cutlery" when !SetDown.IsMatch(treatment.Evidence) => "recordeddishes",
            "typing" or "doorknock" or "handbell" or "handbelltriple" or "liftchime" or "phonering" or "passingcar" or
                "ceramic" or "cutlery" or "dripping" => "recorded"+clip,
            _ => null
        };
    }

    internal static bool ContradictsObject(string description,string evidence) =>
        description=="ceramic clink" && FlatHand.IsMatch(evidence);

    internal static int ContactCount(string clip,string evidence) =>
        clip is "recordedchinaclick" or "recordeddoorknock" && DoubleStrike.IsMatch(evidence) ? 2 : 0;

    internal static string ContactEvidence(string cue,string text,int start,int end,int through)
    {
        if (Footwork(cue) && end < through)
        {
            foreach (var tail in ContactTail.EnumerateMatches(text.AsSpan(end,Math.Min(88,through-end))))
            {
                end += tail.Length;
                break;
            }
        }
        return text[start..end];
    }

    internal static SoundLayer FootworkRecording(SoundLayer layer, string cue, string evidence)
    {
        if (!Footwork(cue)) return layer;
        var surface = SoftFloor.IsMatch(evidence) ? "soft" : StoneFloor.IsMatch(evidence) ? "stone" :
            WoodFloor.IsMatch(evidence) ? "wood" : "";
        var pair = CountedContact.IsMatch(evidence);
        var clip = cue switch
        {
            "heels" or "heeltap" when ShoeScrape.IsMatch(evidence) => "shuffle",
            "heeltap" => surface+"heeltap",
            "heels" when pair || SingleContact.IsMatch(evidence) => surface+"heeltap",
            "heels" => surface+"heels",
            "footsteps" when surface.Length>0 && !SingleContact.IsMatch(evidence) => surface+"steps",
            _ => cue
        };
        var variation = layer.Variation ?? new SoundVariation(4,17,.9,1.05);
        if (SlowSound.IsMatch(evidence)) variation = variation with { MinRate=.84, MaxRate=.92 };
        else if (FastSound.IsMatch(evidence)) variation = variation with { MinRate=1.09, MaxRate=1.18 };
        return layer with
        {
            Files = SoundPlayback.BundledClips(clip), Variation = variation,
            Gain = layer.Gain * (surface=="soft" ? .62 : 1),
            Pulses = pair && clip.EndsWith("heeltap",StringComparison.Ordinal) && layer.Repeat=="once" ? 2 : 0
        };
    }
}
