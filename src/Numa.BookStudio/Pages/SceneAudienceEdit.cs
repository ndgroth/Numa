using Numa.Core;

namespace Numa.BookStudio.Pages;

// One reviewed change at a time. The editor keeps incoming identities,
// other directions and physical barriers separate from this observation.
internal static class SceneAudienceEdit
{
    internal static AdaptedScene Apply(StudioDraft draft,AdaptedScene scene,IFormCollection form)
    {
        string Text(string key)=>form["audience."+key].ToString().Trim();
        if (Text("apply")!="yes") return scene;
        var id=Text("observer");
        var target=Text("target") is {Length:>0} name ? name : scene.Viewpoint;
        if (scene.Viewpoint==FullBookCompiler.BaselineId || id==scene.Viewpoint || id==target ||
            id==FullBookCompiler.BaselineId || !draft.Cast.Any(p=>p.Id==id) ||
            target!=scene.Viewpoint && !scene.Present.Contains(target))
            throw new InvalidDataException("Choose a cast member and a different participant in this scene.");
        if (!int.TryParse(Text("citation"),out int index) || index<0 || index>=scene.Evidence.Count ||
            Text("quote") is not {Length:>=6 and <=240} quote || quote.Any(char.IsControl) ||
            !scene.Evidence[index].Quote.Contains(quote,StringComparison.Ordinal) ||
            !scene.Passage.Contains(quote,StringComparison.Ordinal))
            throw new InvalidDataException("Cite 6–240 exact characters shared by this passage and its selected source evidence.");
        bool Set(string key,bool old) => Text(key) switch
        {
            ""=>old,"yes"=>true,"no"=>false,
            _=>throw new InvalidDataException("Choose whether the participant can watch or hear.")
        };
        bool entering=!scene.Present.Contains(id);
        if (entering && Text("present")!="yes")
            throw new InvalidDataException("Confirm the cited evidence that the new participant is physically present.");
        var citation=scene.Evidence[index] with { Quote=quote };
        var current=scene.Participants.SingleOrDefault(p=>p.PersonId==id) ?? new(id,false,null,[]);
        var sight=Set("sight",current.ObservesActions);
        var hearing=Set("hearing",current.HearsSpeech);
        var updated=current with
        {
            ObservesActions=sight,HearsSpeech=hearing,
            Evidence=current.Evidence.Contains(citation) ? current.Evidence : [..current.Evidence,citation]
        };
        scene=scene with
        {
            Present=entering ? [..scene.Present,id] : scene.Present,
            Participants=[..scene.Participants.Where(p=>p.PersonId!=id),updated]
        };
        var focus=Text("focus");
        if (focus=="") return scene;
        if (focus is not ("open" or "concealed" or "clear") || !sight && focus!="clear")
            throw new InvalidDataException("Deliberate attention requires a participant who can watch the action.");
        var world=scene.World ?? new();
        var social=world.Social ?? new();
        var rules=social.Attention?.ToList() ?? [];
        int at=rules.FindIndex(r=>r.Rule.ObserverId==id && r.Rule.SpeakerId==target);
        if (focus=="clear")
        {
            if (at<0 || rules[at].Rule.Focus==null)
                throw new InvalidDataException("Select an existing focus to clear.");
            var old=rules[at];
            rules[at]=old with {Rule=old.Rule with {Focus=null}};
        }
        else
        {
            var basis=at>=0 ? rules[at] : rules.FirstOrDefault(r=>r.Rule.ObserverId==id && r.Rule.SpeakerId==null);
            // Preserve the actual evidence for an existing barrier or acoustic restriction.
            if (basis!=null && basis.Rule.Evidence!=quote)
                throw new InvalidDataException("Use the existing attention citation so its physical restrictions keep their evidence.");
            var prior=basis?.Rule ?? new AttentionRule(id,quote);
            var authored=new CitedWorldRule<AttentionRule>(prior with {SpeakerId=target,Focus=focus},
                basis?.Basis ?? "inferred",citation);
            if (at<0) rules.Add(authored);
            else rules[at]=authored;
        }
        return scene with {World=world with {Social=social with {Attention=rules}}};
    }
}
