using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    // The terms are local sound descriptions. Never interpret book text or
    // a provider's search phrase as an asset path.
    internal static string? ObjectClip(string description) => description switch
    {
        "keyboard typing" or "light keyboard tapping" or "computer keyboard typing" => "typing",
        "phone vibrating twice" or "two short phone vibrations" => "phonebuzz",
        "phone ringing" or "telephone ringing" => "phonering",
        "phone notification" or "double notification tone" => "notification",
        "elevator chime" or "lift bell" => "liftchime",
        "handset click" or "latch click" or "mechanical click" or "switch clicking" => "switchclick",
        "wooden mallet knocking" or "intermittent knocking on wood" => "mallet",
        "ceramic clink" or "china tapping" => "ceramic",
        "glass breaking" or "breaking glass" => "glassbreak",
        "paper rattling" => "receipt",
        "rubber squeak" or "latex squeak" => "squeak",
        "small object dropping" => "objectdrop",
        "heels pivoting" => "pivot",
        "cutlery clinking" => "cutlery",
        "truck driving away" => "departure",
        "tires crunching over gravel" or "tyres crunching over gravel" => "gravel",
        "car passing" => "passingcar",
        "brief rush of air" => "hotair",
        "vacuum cleaner" => "vacuum",
        "rain on plastic" => "raindrops",
        "downpipe rushing" => "downpipe",
        "brief running tap" => "shortrinse",
        "sliding panel" => "drawer",
        "handbell ringing" => "handbell",
        "three handbell rings" => "handbelltriple",
        "window tapping" => "windowtap",
        "single tabletop tap" => "tabletap",
        "door knock" => "doorknock",
        "light clink of glassware" => "glass",
        "electrical hum" => "lamp",
        "leather creaking" => "leather",
        "water dripping" => "dripping",
        "paper tapping" => "papertap",
        "metal tapping" => "metaltap",
        "pencil tapping" => "penciltap",
        "dull impact" => "thud",
        "short crack" => "creaksnap",
        "three soft tones" => "threebeeps",
        "telephone busy tone" => "busytone",
        "clock chiming" => "clockchime",
        "group applause" => "applause",
        _ => null
    };

    private static readonly Regex FigurativeSwallow = Clue(@"\bswallow(?:ed|s|ing)? (?:the |her |his |my |their |a )?(?:words?|answer|reply|pride|objection|anger|protest|laughter|tears|fear)\b");
    private static readonly Regex SilentChair = Clue(@"\b(?:(?:indicated|pointed (?:at|to)|beside|waiting on|hung .{0,35} over) (?:the |his |her |a )?chair|(?:set|placed|laid) (?:it|them) on (?:the |a )?(?:table|desk))\b");
    private static readonly Regex DigitalPaper = Clue(@"\b(?:digital (?:page|file|record)|(?:screen|file) (?:displayed|showed|saved|kept)|(?:swiped|scrolled) (?:to |through )?(?:the )?page)\b");
    private static readonly Regex OtherClick = Clue(@"\b(?:click(?:ed|ing)?|handset|latch|receiver|switch)\b");
    private static readonly Regex SoloLaugh = Clue(@"\b(?:(?:she|he|woman|man) (?:laughed|giggled|chuckled|snickered)|(?:his|her) laugh|(?:laughed|chuckled) (?:once |quietly )?at (?:himself|herself))\b");
    private static readonly Regex SharedLaugh = Clue(@"\b(?:together|with them|with (?:his|her) friends|they|crowd|everyone|both|guests)\b");
    private static readonly Regex MasculineLaugh = Clue(@"\b(?:(?:he|man|boy) (?:laughed|giggled|chuckled|snickered)|his (?:\w+ )?laugh(?:ter)?|laugh (?:that )?he (?:used|gave|let out))\b");
    private static readonly Regex OtherDoorSource = Clue(@"\b(?:headboard|bed frame|phone|telephone|handset|hung up|called (?:her|him|them) back)\b");
    private static readonly Regex OtherSeat = Clue(@"\b(?:bed|bedframe|mattress|floorboards?) (?:creaked|squeaked|groaned)\b");
    private static readonly Regex DeviceKey = Clue(@"\b(?:(?:calculator|keyboard|typewriter|keypad|piano) keys?|(?:pressed|tapped|worked|punched|hit) (?:a |the |its |two )?keys?)\b");
    private static readonly Regex StationaryFootwear = Clue(
        @"\b(?:(?:was|is) (?:a |one )?(?:short |narrow |single |stone |wooden )*step (?:into|to|up|down)|" +
        @"(?:took off|removed|pulled off|slipped off|unfastened) (?:a |one |both |her |his |their |the )?(?:boots?|shoes?|heels?|pumps?|stilettos?)|" +
        @"(?:legs?|knees?) (?:gave (?:out|way)|buckled|collapsed))\b");

    // Older automatic analyses sometimes assigned a familiar sound to a
    // related noun. Discard only explicit contradictions and allow the more
    // specific event to be inferred at the same position.
    private static bool FitsPhysicalEvent(string passage, string audible, PassageSound cue, IReadOnlySet<string>? feminineNames, ManuscriptRules rules)
    {
        if ((StorySound.Effects.Contains(cue.Cue) || cue.Cue == StorySound.Custom) &&
            UnheardAction(passage, cue.Start, cue.Length)) return false;
        if (cue.Design is not null || cue.Cue is not ("swallow" or "chair" or "paper" or "snap" or "laughter" or "femalelaugh" or "keys" or "bell" or "glass" or "road" or "machine" or "washer" or
            "door" or "footsteps" or "heels" or "heeltap" or "stepstop") ||
            cue.Start<0 || cue.Length<1 || cue.Start>passage.Length-cue.Length) return true;
        var evidence = passage.Substring(cue.Start,cue.Length);
        return cue.Cue switch
        {
            "footsteps" or "heels" or "heeltap" or "stepstop" =>
                !audible.AsSpan(cue.Start,cue.Length).IsWhiteSpace() && AudibleOccurrence(audible,cue.Start) &&
                !StationaryFootwear.IsMatch(evidence) && !rules.Matches("single tabletop tap", evidence),
            "machine" or "washer" => !audible.AsSpan(cue.Start,cue.Length).IsWhiteSpace() && AudibleOccurrence(audible,cue.Start),
            "door" => !rules.Matches("door knock", evidence) && (!OtherDoorSource.IsMatch(evidence) ||
                evidence.Contains("door",StringComparison.OrdinalIgnoreCase)),
            "keys" => !DeviceKey.IsMatch(evidence) && !rules.ObjectSounds(evidence).Any(),
            "femalelaugh" => !MasculineLaugh.IsMatch(evidence),
            "swallow" => !FigurativeSwallow.IsMatch(evidence),
            "chair" => !SilentChair.IsMatch(evidence) && !OtherSeat.IsMatch(evidence),
            "paper" => !DigitalPaper.IsMatch(evidence),
            "snap" => !OtherClick.IsMatch(evidence) || evidence.Contains("finger",StringComparison.OrdinalIgnoreCase),
            "laughter" => SharedLaugh.IsMatch(evidence) ||
                !SoloLaugh.IsMatch(evidence) && !(feminineNames is not null && NamedLaughter(evidence,feminineNames).Any()),
            _ => !rules.ObjectSounds(evidence).Any()
        };
    }
}
