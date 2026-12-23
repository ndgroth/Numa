using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    private const string PageCount = @"two|three|four|five|six|seven|eight|nine|ten|[2-9]|[1-9]\d+|a few|several|many|a couple of";
    private static readonly Regex PageSequence = Clue(
        @"\b(?:(?:turns|turned|turning) (?:over |back )?(?:the |his |her |their )?(?:(?:" + PageCount +
        @") )?(?:pages|sheets|page after page)|" +
        @"(?:leafed|leafing|flipped|flipping|riffled|riffling|thumbed|thumbing) (?:back )?through " +
        @"(?:the |a |his |her |their )?(?:(?:" + PageCount + @") )?(?:book|notebook|ledger|journal|pages|sheets|magazine)|" +
        @"(?:pages|sheets) (?:kept turning|turned one by one|turned in succession))\b");
    private const string VisualMedium = @"photo(?:graph)?s?|pictures?|portrait|poster|illustration|screen|tablet|e-reader|digital|online|website|browser|web";
    private static readonly Regex OnScreenOrInPicture = Clue(@"\b(?:" + VisualMedium + @")\b");
    private static readonly Regex NotPhysical = Clue(
        @"\b(?:" + VisualMedium + @"|silently|pretend(?:ed|ing)?|" +
        @"imagined|recalled|remembered|used to|had once|dream(?:t|ed)?|instructions?|told|asked|ordered|supposed|meant|wanted|planned|" +
        @"never|without|not|no sound)\b");
    private static readonly Regex CountedPulses = Clue(
        @"\b(?:(?<two>twice|(?:a couple of|two|2) (?:times|rings|pages|sheets))|" +
        @"(?<four>four|five|six|seven|eight|nine|ten|[4-9]|[1-9]\d+) (?:times|rings|pages|sheets))\b");
    private static readonly Regex SingleRing = Clue(
        @"\b(?:once|single ring|first ring|took the call|hung up|picked (?:it |the (?:phone|receiver) )?up|" +
        @"silenced|interrupted|declined|rejected|disconnected|rang off|busy (?:signal|tone)|unavailable tone|rang to (?:say|ask))\b");
    private static readonly Regex Answered = Clue(@"\banswered\b");
    private static readonly Regex Unanswered = Clue(
        @"\b(?:unanswered|no(?:body| one) answered|ignored (?:it|the call)|(?:did not|didn['’]t) answer|let (?:it|the phone) ring|" +
        @"until (?:the )?ringing stopped|rang out)\b");
    private static readonly Regex ContinuingRing = Clue(
        @"\b(?:kept ringing|still ringing|was ringing|rang repeatedly|ringing again and again|rang and rang|" +
        @"rang (?:twice|(?:two|three|four|five|six|seven|eight|nine|ten|\d+) times))\b");
    private static readonly Regex DistantRing = Clue(
        @"\b(?:(?:distant|faraway) (?:phone|telephone)|(?:rang|ringing) (?:in the distance|far away|at the far end))\b");
    private static readonly Regex DigitalPages = Clue(@"^\s+(?:on|in|of) (?:a |the |her |his |their )?(?:screen|tablet|phone|browser|e-reader|website)\b");
    private static readonly SoundVariation RingSpacing = new(1.65,2.5,.87,1,.99,1.01);
    private static readonly SoundVariation PageSpacing = new(1,1.6,.72,1,.94,1.06);

    private static IEnumerable<PassageSound> RepeatedPageTurns(string audible)
    {
        foreach (Match turn in PageSequence.Matches(audible))
        {
            if (!AudibleOccurrence(audible,turn)) continue;
            // A new action can still be on the same screen.
            var before = audible.AsSpan(Math.Max(0,turn.Index-120)..turn.Index);
            before = before[(before.LastIndexOfAny(".!?;\n")+1)..];
            var clause = audible.AsSpan(ClauseStart(audible, turn.Index, 120)..turn.Index);
            if (NotPhysical.IsMatch(clause) || OnScreenOrInPicture.IsMatch(before[..^clause.Length]) ||
                DigitalPages.IsMatch(audible.AsSpan(turn.Index+turn.Length))) continue;
            yield return new(turn.Index,turn.Length,"paper");
        }
    }

    // Keep these counted events when a palette replaces a bundled single sound.
    // Counts for impacts inside a complete recorded performance remain separate.
    internal static bool IsPageOrRingSeries(SoundLayer layer) =>
        layer is { Kind:"effect", Repeat:"once", Pulses:>=2 and <=4, Performance:null } &&
        (layer.Variation == PageSpacing || layer.Variation == RingSpacing);

    internal static void ApplyRecurrence(SoundFrame frame,List<SoundLayer> layers,Func<string,string?>? recording)
    {
        if (frame.AtRest || frame.KeepExpositionQuiet || frame.EnvironmentChange || frame.EnvironmentKind=="quiet") return;
        static bool Ring(SoundAnchor a) => a.Design is { } design && ObjectClip(design.Description)=="phonering";
        string? visible = null;
        for (var i=0; i<layers.Count; i++)
        {
            var layer = layers[i];
            if (layer.Kind!="effect" || layer.Performance != null || CueId(layer.Key) is not ("paper" or StorySound.Custom) ||
                SoundPerformances.PreparedFor(frame,layer) != null) continue;
            var anchor = frame.Anchors.FirstOrDefault(a=>a.Key==layer.Key);
            if (anchor is null || recording?.Invoke(anchor.Cue) != null) continue;
            var phone = Ring(anchor);
            if (!phone && anchor.Cue!="paper") continue;
            // Two nearby authored onsets already provide separate audible contacts.
            var nearby = frame.Anchors.Any(a=>a.Key!=anchor.Key && Math.Abs(a.Word-anchor.Word)<=28 &&
                (phone ? Ring(a) : a.Cue=="paper"));
            var text = anchor.Evidence;
            var gain = layer.Gain;
            if (phone)
            {
                // The caller can be identified in the next sentence. Use only
                // the visible page, never the rest of the chapter or recent turns.
                visible ??= CurrentSoundText(frame);
                var at = visible.IndexOf(text,StringComparison.Ordinal);
                if (at>=0 && at==visible.LastIndexOf(text,StringComparison.Ordinal))
                {
                    var end = Math.Min(visible.Length,at+text.Length+120);
                    var paragraph = visible.IndexOf('\n',at,end-at);
                    if (paragraph>=0) end=paragraph;
                    text = visible[at..end];
                    var start = Math.Max(0,at-70);
                    var before = visible.AsSpan(start,at-start);
                    start += before.LastIndexOfAny(".!?;\n")+1;
                    if (NotPhysical.IsMatch(visible.AsSpan(start,at-start)))
                    {
                        layers.RemoveAt(i--);
                        continue;
                    }
                    if (DistantRing.IsMatch(visible.AsSpan(start,end-start))) gain *= .52;
                }
            }
            int pulses = nearby ? 1 : RecurrenceCount(text,phone);
            if (pulses>1)
                layers[i] = layer with { Repeat="once", Pulses=pulses, Variation=phone ? RingSpacing : PageSpacing, Gain=gain };
            else if (layer.Repeat=="random")
                layers[i] = layer with { Repeat="once", Pulses=1, Variation=null };
        }
    }

    private static int RecurrenceCount(string text,bool phone)
    {
        if (phone)
        {
            if (SingleRing.IsMatch(text)) return 1;
            var unanswered = Unanswered.Match(text);
            foreach (Match answer in Answered.Matches(text))
                if (!unanswered.Success || answer.Index < unanswered.Index || answer.Index >= unanswered.Index+unanswered.Length)
                    return 1;
            if (!IsStillAudible(text) && !unanswered.Value.EndsWith("stopped",StringComparison.OrdinalIgnoreCase)) return 1;
            if (!ContinuingRing.IsMatch(text)) return unanswered.Success ? 2 : 1;
        }
        else if (!PageSequence.IsMatch(text) || NotPhysical.IsMatch(text) || !IsStillAudible(text)) return 1;
        var count = CountedPulses.Match(text);
        return count.Groups["two"].Success ? 2 : count.Groups["four"].Success ? 4 : 3;
    }
}
