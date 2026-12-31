using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    // Keep the original cue onset. A short physical qualifier can be visible
    // after that word, but the next page and the next clause are off limits.
    private const string ContactModifier =
        @"once|twice|thrice|(?:two|three|four|[234]) times|slowly|quickly|briskly|hurriedly|lightly|softly|quietly|gently|loudly|sharply|firmly|hard|nearby|close by|far away|in the distance";
    private static readonly Regex ContactLead = Clue(
        @"\b(?:(?:" + ContactModifier + @"|distant|faint|soft|gentle|loud|sharp|firm|quiet|slow|quick|brisk|hurried|rapid|measured|muffled|" +
        @"single|double|triple|two|three|four|a|an|the|her|his|their) )+\z");
    private static readonly Regex ContactTail = Clue(@"^(?: (?:" + ContactModifier + @")\b)+");
    private const string Floor =
        @"\b(?:marble|tiles?|tiled|stone|concrete|slate|granite|gravel|carpet(?:ing|ed)?|rug|runner|wood(?:en)?|hardwood|parquet|(?:floor)?boards?)\b";
    private static readonly Regex ContactSurface = Clue(
        @"^ (?:(?:on|against|across|over|along|where) )?(?:(?:the|a|an|bare|polished|soft|thick|hard) )*" + Floor);
    private static readonly Regex FloorWord = Clue(Floor);
    private static readonly Regex HeelWord = Clue(@"\b(?:heels?|stilettos?)\b");
    private static readonly Regex SingleContact = Clue(
        @"\b(?:(?:one|single|a|the|her|his|its|their) (?:\w+ ){0,2}heel\b|(?:one|single) (?:\w+ )?stiletto\b|(?:heel|stiletto) (?:clicked|tapped|clacked|rang|knocked|struck)|(?:one|single) (?:\w+ )?(?:tap|click|clack|knock)|once)\b");
    private static readonly Regex CountedContact = Clue(
        @"\b(?:twice|thrice|(?:double|triple|two|three|four|[234]) (?:\w+ ){0,2}(?:times|taps?|clicks?|clacks?|knocks?))\b");
    private static readonly Regex ShoeScrape = Clue(@"\b(?:scrap(?:e|ed|ing)|skid(?:ded|ding)?|scuff(?:ed|ing)?)\b");
    private static readonly Regex SetDown = Clue(@"\b(?:set|put|placed|laid|went) .{0,35}\bdown\b");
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

    private static int Repetitions(string evidence)
    {
        var count = CountedContact.Match(evidence);
        if (!count.Success) return 1;
        return count.Value.Split(' ', 2)[0].ToLowerInvariant() switch
        {
            "triple" or "thrice" or "three" or "3" => 3,
            "four" or "4" => 4,
            _ => 2
        };
    }

    internal static int ContactCount(string clip,string evidence) =>
        clip is "recordedchinaclick" or "recordeddoorknock" && Repetitions(evidence) is > 1 and var count ? count : 0;

    private static bool IsContact(string cue, string? design) =>
        Footwork(cue) || cue is "shuffle" or "door" || design == "door knock";

    private static readonly Regex FarContact = Clue(@"\b(?:distant|far away|in the distance)\b");
    private static readonly Regex NearContact = Clue(@"\b(?:nearby|close by)\b");
    private static double? ContactDistance(string evidence) =>
        FarContact.IsMatch(evidence) ? 16 : NearContact.IsMatch(evidence) ? 1 : null;

    internal static string ContactLevel(string evidence) =>
        LightContact.IsMatch(evidence) ? "light" : StrongContact.IsMatch(evidence) ? "strong" : "";

    private static FoleyNeed DirectContact(FoleyNeed need, string evidence)
    {
        var description = need.Description;
        if (need.Style == "knock")
        {
            var surface = evidence.Contains("metal door",StringComparison.OrdinalIgnoreCase) ? "metal" :
                evidence.Contains("wooden door",StringComparison.OrdinalIgnoreCase) ? "wood" : null;
            description = surface switch
            {
                "wood" => "one knock on a wooden door", "metal" => "one knock on a metal door", _ => description
            };
            need = need with { Contacts = Repetitions(evidence), Material = surface };
        }
        var strength = ContactLevel(evidence) switch { "light" => "soft ", "strong" => "firm ", _ => "" };
        if (strength.Length > 0)
            description = description.StartsWith("one ", StringComparison.Ordinal)
                ? description.Insert(4, strength) : strength + description;
        return need with
        {
            Description = description, Distance = ContactDistance(evidence),
            ContactIntervalMs = need.Contacts <= 1 ? need.ContactIntervalMs :
                SlowSound.IsMatch(evidence) ? 900 : FastSound.IsMatch(evidence) ? 360 : need.ContactIntervalMs
        };
    }

    internal static SoundLayer PositionContact(SoundFrame frame, SoundLayer layer, SoundAnchor anchor)
    {
        if (!IsContact(anchor.Cue, anchor.Design?.Description) || frame.Positions?.ContainsKey(anchor.Cue) == true ||
            ContactDistance(anchor.Evidence) is not double distance) return layer;
        var origin = layer.Space?.From ?? new SoundPosition(0, 1, "open");
        var path = layer.Space ?? new SoundPath(origin);
        return layer with { Space = path with { From = origin with { Metres = distance } } };
    }

    internal static string ContactEvidence(string cue, string? design, string text, int start, int end, int from, int through)
    {
        if (!IsContact(cue, design)) return text[start..end];
        var left = Math.Max(from, start - 60);
        if (left < start)
            foreach (var prefix in ContactLead.EnumerateMatches(text.AsSpan(left, start - left)))
                start = left + prefix.Index;
        return text[start..ContactEnd(cue, text, end, through)];
    }

    internal static bool ContactContinues(string cue, string? design, string text, int end, int through) =>
        through < text.Length && through - end < 88 && IsContact(cue, design) &&
        ContactEnd(cue, text, end, text.Length) > through;

    private static int ContactEnd(string cue, string text, int end, int through)
    {
        var limit = Math.Min(through, end + 88);
        end = Extend(ContactTail, end);
        if (Footwork(cue) || cue == "shuffle")
            end = Extend(ContactTail, Extend(ContactSurface, end));
        return end;

        int Extend(Regex pattern, int at)
        {
            foreach (var tail in pattern.EnumerateMatches(text.AsSpan(at, limit - at))) return at + tail.Length;
            return at;
        }
    }

    private sealed record Footfall(string Source, string? Material, string? Pace, bool Scuff, bool Tap, int Contacts);

    private static Footfall FootworkDetails(string cue, string evidence)
    {
        var material = FloorWord.Match(evidence).Value.ToLowerInvariant() switch
        {
            "" => null,
            "tile" or "tiles" or "tiled" => "tile",
            "slate" or "granite" => "stone",
            "carpet" or "carpeted" or "carpeting" or "rug" or "runner" => "carpet",
            "wooden" or "hardwood" or "parquet" or "board" or "boards" or "floorboard" or "floorboards" => "wood",
            var other => other
        };
        var pace = SlowSound.IsMatch(evidence) ? "slow" : FastSound.IsMatch(evidence) ? "brisk" : null;
        var heels = cue is "heels" or "heeltap" || HeelWord.IsMatch(evidence);
        var count = Repetitions(evidence);
        var scuff = cue == "shuffle" || ShoeScrape.IsMatch(evidence);
        var tap = !scuff && heels && (cue == "heeltap" || count > 1 || SingleContact.IsMatch(evidence));
        return new(heels ? "heels" : "footsteps", material, pace, scuff, tap, tap ? count : 1);
    }

    internal static SoundLayer FootworkRecording(SoundLayer layer, string cue, string evidence)
    {
        if (!Footwork(cue)) return layer;
        var step = FootworkDetails(cue, evidence);
        var surface = step.Material switch
        {
            "carpet" => "soft", "wood" => "wood", "marble" or "concrete" or "tile" or "stone" => "stone", _ => ""
        };
        var clip = step.Scuff ? "shuffle" : step.Tap ? surface+"heeltap" :
            step.Source == "heels" ? surface+"heels" : surface.Length > 0 ? surface+"steps" : "footsteps";
        var variation = layer.Variation ?? new SoundVariation(4,17,.9,1.05);
        if (step.Pace == "slow") variation = variation with { MinRate=.84, MaxRate=.92 };
        else if (step.Pace == "brisk") variation = variation with { MinRate=1.09, MaxRate=1.18 };
        return layer with
        {
            Files = SoundPlayback.BundledClips(clip), Variation = variation,
            Gain = layer.Gain * (surface=="soft" ? .62 : 1),
            Pulses = step.Contacts > 1 && layer.Repeat=="once" ? step.Contacts : 0
        };
    }
}
