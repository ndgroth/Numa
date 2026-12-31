using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    private static readonly Regex Hypothetical = Clue(@"\b(?:" + Conditional + @"|as though)\b");
    private static readonly Regex DistantView = Clue(
        @"\b(?:in the distance|far (?:away|off)|across the (?:bay|valley|river|harbou?r)|through (?:the |her |his |my |their )?(?:binoculars|telescope|spyglass)|(?:miles?|kilometres?) away)\b");
    private static readonly Regex VisualAction = Clue(
        @"\b(?:saw|see|watch(?:ing|ed|es)?|observed|spotted|visible|made out|make out)\b");
    private static readonly Regex HeardAction = Clue(
        @"\b(?:heard|hear|audible|rang|echoed|resounded|sound of|reached (?:us|him|her|them|me))\b");

    // Apply the same veto to stored placements and new detections. Look only
    // back to the start of the clause and through the cited action itself.
    internal static bool UnheardAction(string text, int start, int length)
    {
        if (start < 0 || length <= 0 || start > text.Length - length) return true;
        var left = ClauseStart(text, start, 125);
        var clause = text.AsSpan(left, start + length - left);
        if (Hypothetical.IsMatch(clause)) return true;
        return DistantView.IsMatch(clause) && VisualAction.IsMatch(clause) && !HeardAction.IsMatch(clause);
    }

    private static readonly Regex BuoyBell = Clue(@"\bbuoys?\b");
    private static readonly Regex DoorBell = Clue(@"\b(?:doorbell|door)\b");
    private static readonly Regex ShipBell = Clue(@"\b(?:ship|shipboard|aboard|vessel)\b");

    private static string BellDescription(string span) =>
        BuoyBell.IsMatch(span) ? "floating buoy bell" :
        DoorBell.IsMatch(span) ? "single doorbell chime" :
        ShipBell.IsMatch(span) ? "ship bell" : "single bell chime";

    private static readonly Regex Boots = Clue(@"\b(?:boots?|booted)\b");
    private static readonly Regex BareFeet = Clue(@"\b(?:barefoot(?:ed)?|bare (?:feet|foot|soles))\b");
    private static readonly Regex AboveListener = Clue(@"\b(?:overhead|above|upstairs|ceiling|(?:below|beneath) (?:the )?decks?)\b");
    private static readonly Regex ShipSteps = Clue(@"\b(?:ship|shipboard|aboard|vessel|(?:below|beneath) (?:the )?decks?)\b");
    private static readonly Regex MultipleWalkers = Clue(@"\b(?:two pairs of|two (?:women|men|people|walkers)|both walked)\b");

    // Only fixed acoustic terms leave the scanner. No prose or actor names.
    private static string StepDescription(string sound, string context) =>
        (MultipleWalkers.IsMatch(context) ? "two walkers " : "") +
        (Boots.IsMatch(context) ? "boot " : BareFeet.IsMatch(context) ? "barefoot " : "") + sound +
        (AboveListener.IsMatch(context) ? " overhead" : "") + (ShipSteps.IsMatch(context) ? " aboard a ship" : "");

    internal static bool MoreSpecific(string broad, string? detail) =>
        detail != null && ObjectClip(detail) switch
        {
            "handbell" or "handbelltriple" or "liftchime" or "phonering" => broad == "bell",
            "clockchime" => broad is "bell" or "clock",
            "doorknock" => broad == "door",
            "glassbreak" => broad == "glass",
            "typing" => broad == "keys",
            "papertap" or "receipt" => broad == "paper",
            _ => false
        };

    private static IEnumerable<PassageSound> DistinctActions(List<PassageSound> sounds)
    {
        var designs = sounds.Where(s => s.Cue == StorySound.Custom && s.Design != null).ToArray();
        foreach (var sound in sounds)
        {
            if (designs.Any(d => Overlaps(sound,d) && MoreSpecific(sound.Cue,d.Design!.Description))) continue;
            if (sound is { Cue: StorySound.Custom, Design: { } design } && designs.Any(d =>
                Overlaps(sound,d) && d.Design!.Description == design.Description &&
                (d.Length > sound.Length || d.Length == sound.Length && d.Start < sound.Start))) continue;
            yield return sound;
        }
    }
}
