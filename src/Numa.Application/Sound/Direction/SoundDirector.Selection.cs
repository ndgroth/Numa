using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class SoundDirector
{
    internal static string? RecordingGesture(SoundAnchor anchor,out string? material)
    {
        material=null;
        var cue=anchor.Cue;
        var text=anchor.Evidence;
        bool Has(string word)=>text.Contains(word,StringComparison.OrdinalIgnoreCase);
        if (cue=="footsteps")
        {
            var step=FootworkDetails(cue,text);
            if (step.Source!="footsteps" || step.Scuff || step.Tap || MultipleWalkers.IsMatch(text) ||
                Boots.IsMatch(text) || BareFeet.IsMatch(text) || Has("single") || Has("one step")) return null;
            material=step.Material;
            return material==null ? null : "footsteps";
        }
        return cue switch
        {
            "paper" when Has("unfold")=>"unfold",
            "paper" when Has("fold")=>"fold",
            "paper" when Has("crumpl")=>"crumple",
            "paper" when Has("page") && (Has("turn") || Has("flip"))=>"pageturn",
            "paper" when Has("rustl") || Has("sheet") && Has("lift")=>"paper",
            "door" or "drawer" when Has("open") && !Has("slam") && !Has("knock")=>cue+"open",
            "door" or "drawer" when (Has("shut") || Has("closed")) && !Has("slam")=>cue+"close",
            "keys" when Has("unlock") || Has("turned")=>"unlock",
            "keys" when Has("keys") && (Has("jingl") || Has("clink") || Has("ring"))=>"keys",
            "glass" when !Has("broke") && !Has("shatter") && Has("clink")=>"glass",
            "chair" when Has("chair") && !Has("fell")=>"chair",
            "fabric" when Has("leather")=>"leather",
            "fabric" when Has("shirt") || Has("cotton") || Has("linen") || Has("sleeve")=>"fabric",
            "custom" when anchor.Design?.Description=="ceramic clink"=>"ceramic",
            "shuffle" when Has("shoe") || Has("foot")=>"shuffle",
            _=>null
        };
    }

    internal static FoleyNeed? TakeRequest(string scene,SoundAnchor anchor)
    {
        var (key,cue,_,evidence,design)=anchor;
        if (evidence.Length is 0 or > 600 || anchor.ContactContinues) return null;
        if (cue is "heels" or "footsteps" or "heeltap" or "shuffle")
            return DirectContact(ImportScanner.Steps(scene,key,cue,evidence) with { Gain=.43 },evidence);
        if (cue==StorySound.Custom)
        {
            // Precise built-in effects already include the right gesture/count.
            if (design==null || design.Mode!="once" || ObjectClip(design.Description)!=null) return null;
            return Detection.Describe(scene,key,design.Description);
        }
        if (cue is not ("paper" or "drawer" or "door" or "keys" or "bell" or "glass" or "pour"))
            return null;
        var need=Detection.Refine(scene,key,new(0,evidence.Length,cue),evidence,evidence,evidence);
        if (need!=null) return cue=="door" ? DirectContact(need,evidence) : need;
        return cue switch
        {
            "bell"=>new(scene,key,"bell",BellDescription(evidence),2,false,Gain:.42),
            "door" when evidence.Contains("open",StringComparison.OrdinalIgnoreCase) =>
                new(scene,key,"door","door opening",2,false,Gain:.45),
            "door" when evidence.Contains("closed",StringComparison.OrdinalIgnoreCase) ||
                        evidence.Contains("shut",StringComparison.OrdinalIgnoreCase) =>
                new(scene,key,"door","door shutting",2,false,Gain:.45),
            _=>null
        };
    }
}
