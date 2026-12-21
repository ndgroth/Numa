using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    private sealed partial class ImportScanner
    {
        private static readonly Regex Annoyance=Clue(@"\b(?:impatien\w*|annoy\w*|frustrat\w*|irritat\w*|exasperat\w*)\b");
        private static readonly Regex Comfort=Clue(@"\b(?:comfort\w*|relax\w*|contentment|satisfaction|pleasure|delight|relief)\b");
        private static readonly Regex Clothing=Clue(@"\b(?:leather|silk|stockings|pantyhose|nylons|pvc|vinyl)\b");
        private static readonly Regex GarmentAction=Clue(
            @"\b(?:creak\w*|squeak\w*|brush(?:ed|ing)|rustl\w*|swish\w*|crisp sound|shift(?:ed|ing)|flex(?:ed|ing)|" +
            @"(?:un)?cross(?:ed|ing) (?:one |her |his |their )?(?:legs?|knees))\b");
        private static readonly Regex HandAction=Clue(
            @"\b(?:slapped (?:him|her|them|me|[\p{L}]+) (?:hard |lightly )?(?:across|on|in) (?:the |her |his |their )?(?:face|cheek)|" +
            @"(?:drumm(?:ed|ing)|tapp(?:ed|ing)) (?:her |his |their |long |polished ){0,3}(?:finger)?nails (?:on|against) (?:the |a )?(?:hard |glass |marble |wooden |polished ){0,2}(?:table|desk|counter|surface|wood|glass|marble)|" +
            @"(?:finger)?nails (?:drummed|tapped|drumming|tapping) (?:on|against) (?:the |a )?(?:hard |glass |marble |wooden ){0,2}(?:table|desk|counter|surface|wood|glass|marble))\b");

        private static FoleyNeed? Gesture(Scene scene,string key,PassageSound sound,string span,string context,string audible)
        {
            bool Has(string word) => context.Contains(word,StringComparison.OrdinalIgnoreCase);
            FoleyNeed Action(string source,string style,string description,int seconds=2,string? material=null,double level=.43) =>
                new(scene.Id,key,source,description,seconds,false,Style:style,Material:material,CanGenerate:true,Gain:level);
            if (sound.Cue=="snap" && Has("finger"))
                return Action("finger","single","one crisp human finger snap",1);
            if (sound.Cue is "whip" or "crop")
            {
                var style=Has("crack") ? "crack" : Has("swish") || Has("slash") ? "slash" : "impact";
                var action=Action(sound.Cue,style,$"one dry {sound.Cue} {style} on a padded practice target",style=="impact" ? 1 : 2);
                var count=ImpactPulses(sound.Cue,span);
                // Some scores already enumerate the second strike separately.
                if (count>1 && !(scene.PassageSounds ?? []).Any(s=>s.Cue==sound.Cue && s.Start>sound.Start &&
                    s.Start<sound.Start+650 && ImpactContinuation.IsMatch(audible.Substring(s.Start,s.Length))))
                    action=action with { Contacts=count };
                return action;
            }
            if (sound.Cue==StorySound.Custom && HandAction.IsMatch(span))
            {
                if (Has("slapped")) return Action("slap",Has("lightly") ? "soft" : "single","one theatrical face slap",1);
                var surface=Has("marble") ? "marble" : Has("wood") ? "wood" : Has("glass") ? "glass" : null;
                return Action("nails","drumming","impatient fingernails drumming on a "+(surface ?? "hard")+" surface",4,surface);
            }
            if (sound.Cue==StorySound.Custom && sound.Design?.Description=="leather creaking")
                return Action("leather","creak","supple leather glove creaking",2,"leather");
            if (sound.Cue!="fabric") return null;
            if (span.Contains("peeled",StringComparison.OrdinalIgnoreCase) &&
                Latex.IsMatch(audible.AsSpan(Math.Max(0,sound.Start-112)..sound.Start)))
                return Action("latex","rub","gentle rubbing friction between two layers of latex clothing",2,"latex",.38);
            if (!GarmentAction.IsMatch(context) || Latex.IsMatch(context)) return null;
            if (Has("leather") || Has("glove") && Squeak.IsMatch(context))
            {
                if (Has("chair") || Has("sofa") || Has("seat"))
                    return Action("leather","seat","soft leather seat creak as weight shifts",3,"leather");
                if (Has("shift") || Has("turned"))
                    return Action("leather","shift","soft leather clothing creases as the wearer shifts position",3,"leather");
                return Action("leather","creak","supple leather creaking as it flexes",2,"leather");
            }
            if ((Has("pvc") || Has("vinyl")) && Has("boot"))
            {
                var style=Has("uncross") ? "uncrossing" : Has("cross") ? "crossing" : "flex";
                return Action("pvc",style,"glossy PVC boots creaking with a gentle leg movement, "+style,3,"pvc");
            }
            if (Has("silk") || Has("stocking") || Has("pantyhose") || Has("nylons"))
            {
                var hose=Has("stocking") || Has("pantyhose") || Has("nylons");
                var material=Has("silk") ? "silk" : "nylon";
                var garment=hose ? "stockings" : "blouse";
                return Action(material,garment,$"soft {material} {garment} brushing against fabric",2,material,.34);
            }
            return null;
        }
    }
}
