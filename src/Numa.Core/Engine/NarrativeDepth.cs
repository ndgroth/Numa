namespace Numa.Core;

// The thread journal is a subset of the existing per-character history. Each
// update is immutable, hence a fork excludes every later cost or resolution.
public static partial class NarrativeDepth
{
    private static CharacterExperience? Latest(Reading state,string actor,string key)=>
        state.ExperienceHistory.FindLast(e=>e.Narrative!=null && e.ActorId==actor && e.Key==key);

    internal static IEnumerable<CharacterExperience> Current(Reading state,string? actor=null)
    {
        if(state.ExperienceHistory.Count==0)yield break;
        var seen=new HashSet<(string,string)>();
        for(int i=state.ExperienceHistory.Count-1;i>=0;i--)
        {
            var e=state.ExperienceHistory[i];
            if(e.Narrative!=null && (actor==null || actor==e.ActorId) && seen.Add((e.ActorId,e.Key)))yield return e;
        }
    }

    private static bool Safe(BookEdition book,Scene scene,Reading state,string text)=>
        text.Length is >0 and <=240 && !text.Any(char.IsControl) && PassageSafety.Allows(book,scene,state,text);

    internal static Reading Record(BookEdition book,Scene origin,Scene destination,Reading before,Reading next,StoryAction action)
    {
        if(before.Branch!=null || ReadingWorld.Position(before)>=0 || action.Id=="reader-detour")return next;
        var rules=origin.World?.Narrative;
        var receipts=new List<CharacterExperience>();
        var actor=origin.ViewpointId;
        var arrival=destination.At(next);
        void Add(string viewer,string key,string status,ThreadRecord note)
        {
            // A deadline can expire while its owner is elsewhere. The private
            // status changes, but only a present owner receives the line now.
            bool show=arrival.ViewpointId==viewer && arrival.Interventions.Count==0 &&
                arrival.Id!="choose-viewpoint" && viewer!="source-narrator";
            receipts.Add(new(next.Revision,next.Minute,arrival.Id,viewer,key,"narrative",status,null)
                {Narrative=note with {VisibleToReader=show},SourceRevision=note.Opened});
        }

        if(next.Minute>before.Minute)
            foreach(var held in Current(before))
                if(held is {State:"open",Narrative:{Due:{ } due,OnExpiry:{ } expiry} note} && due<=next.Minute)
                    Add(held.ActorId,held.Key,"expired",note with {Line=expiry,Due=null,OnExpiry=null});

        if(rules?.Any(r=>r.ActionId==action.Id)==true &&
            (!origin.Actions.Contains(action) || !Eligible(origin,before,action)))
            throw new InvalidOperationException("The selected action is not available here.");
        if(rules!=null)
            foreach(var cue in rules.Where(r=>r.ActionId==action.Id))
            {
                if(cue.Kind=="seed")
                {
                    int? due=cue.WithinMinutes is int minutes ? (int)Math.Min(int.MaxValue,next.Minute+(long)minutes) : null;
                    Add(actor,cue.Key,"open",new(cue.Text,cue.Text,next.Revision){Due=due,OnExpiry=cue.OnExpiry});
                    continue;
                }
                var existing=Latest(before,actor,cue.Key);
                if(existing?.Narrative is not { } last || existing.State!=(cue.RequiresStatus ?? "open") ||
                    receipts.Any(r=>r.Key==cue.Key && r.ActorId==actor))
                    throw new InvalidOperationException("The earlier choice no longer supports this outcome.");
                var status=cue.Kind switch { "abandon"=>"abandoned","resolve" or "ending"=>"resolved",_=>"open" };
                Add(actor,cue.Key,status,last with {Line=cue.Text,
                    Costs=cue.Kind=="cost"?[..last.Costs,CostId(before,origin,action)]:last.Costs,
                    Due=status=="open"?last.Due:null,OnExpiry=status=="open"?last.OnExpiry:null});
            }

        // Older packages already bind actions through topics. A later, distinct
        // act can recall one after the short suggestion window has rolled off.
        if(action.Topic is { } topic && origin.Interventions.Count==0 && actor==arrival.ViewpointId &&
            actor!="source-narrator" && origin.Id!="choose-viewpoint" &&
            rules?.Any(r=>r.ActionId==action.Id)!=true &&
            origin.Actions.Any(a=>a.Id==action.Id && a.Label==action.Label && a.Topic==topic) &&
            Safe(book,origin,before,action.Label))
        {
            string key="automatic/"+topic;
            var earlier=Latest(before,actor,key);
            if(earlier==null)
                Add(actor,key,"open",new(action.Label,action.Label,next.Revision){Automatic=true});
            else if(earlier.Narrative is { } old && old.Line!=action.Label)
                Add(actor,key,"open",old with {Line=action.Label});
        }
        if(before.Revision>=128 && ReaderIntentions.Available(origin,before) && actor==arrival.ViewpointId &&
            arrival.Interventions.Count==0 && !arrival.Ending && !action.IsReaderControl &&
            rules?.Any(r=>r.ActionId==action.Id)!=true)
            foreach(var (key,note) in Revivals(book,origin,before,next,action).Take(4))
                Add(actor,key,"open",note);


        if(receipts.Count==0)return next;
        var result=next with {ExperienceHistory=[..next.ExperienceHistory,..receipts]};
        int shown=0;
        for(int i=next.ExperienceHistory.Count;i<result.ExperienceHistory.Count;i++)
        {
            var entry=result.ExperienceHistory[i];
            if(entry.Narrative is {VisibleToReader:true} info &&
                (!Safe(book,arrival,result,info.Line) || !Safe(book,arrival,result,info.Title) || !info.Automatic && ++shown>4))
                result.ExperienceHistory[i]=entry with {Narrative=info with {VisibleToReader=false}};
        }
        return result;
    }

    // Only consult the matching older history when an actual change renews it.
    // Preview may already have compacted the prior prose and generated labels.
    private static IEnumerable<(string Key,ThreadRecord Note)> Revivals(BookEdition book,Scene origin,
        Reading before,Reading next,StoryAction action)
    {
        bool Different(int revision)
        {
            if(revision<=0 || revision>before.Revision-127)return false;
            var prior=before.Turns[revision-1];
            return (prior.ActionId!=action.Id || prior.FromSceneId!=origin.Id) &&
                book.FindScene(prior.FromSceneId) is {Interventions.Count:0} former &&
                former.ViewpointId==origin.ViewpointId;
        }
        var actor=origin.ViewpointId;
        if(action.IsConcept)
        {
            var change=next.Concepts.LastOrDefault();
            if(change is {ActorId:var owner,Revision:var r} && r==next.Revision && owner==actor &&
                before.Concepts.FindLast(c=>c.Origin==change.Origin && c.ActorId==actor &&
                    c.Basis!="reader correction") is { } prior && Different(prior.Revision) &&
                ReadingConcepts.Visible(origin,next).FirstOrDefault(c=>c.Id==change.Origin) is { } card)
                yield return ("automatic/concept/"+change.Origin,new(card.Label,card.Value,prior.Revision){Automatic=true});
            yield break;
        }
        if(!Safe(book,origin,before,action.Label))yield break;
        if(action.ItemUpdate is { } item && before.Directives.FindLast(d=>d.Kind=="focus" && d.ItemId==item.Id &&
            d.ActorId==actor) is { } focus && Different(focus.Revision))
            yield return ("automatic/item/"+focus.Revision,new(item.Name,action.Label,focus.Revision){Automatic=true});

        if(!origin.Actions.Any(a=>a.Id==action.Id && a.Label==action.Label))yield break;
        bool OwnChange(SituationRecord s)=>s.Cause==SituationCause.Action && !s.Observation &&
            s.KnownTo.Contains(actor) && s.Revision>0 && s.Revision<=next.Revision &&
            book.FindScene(next.Turns[s.Revision-1].FromSceneId)?.ViewpointId==actor;
        foreach(var entry in next.SituationHistory.Skip(before.SituationHistory.Count).Where(OwnChange))
            if(before.SituationHistory.FindLast(s=>s.SituationId==entry.SituationId && OwnChange(s)) is { } prior &&
                Different(prior.Revision) && book.SituationsById.TryGetValue(entry.SituationId,out var definition))
                yield return ("automatic/situation/"+entry.SituationId,new(definition.Label,action.Label,prior.Revision){Automatic=true});

        foreach(var entry in next.DevelopmentHistory.Skip(before.DevelopmentHistory.Count))
            if(entry.ActorId==actor && entry.ActionId==action.Id &&
                before.DevelopmentHistory.FindLast(d=>d.ActorId==actor && d.Key==entry.Key &&
                    book.FindScene(d.SceneId)?.HistoryScope==origin.HistoryScope) is { } prior &&
                Different(prior.Revision) && before.Turns[prior.Revision-1].ActionId==prior.ActionId &&
                book.FindScene(prior.SceneId)?.Actions.Find(a=>a.Id==prior.ActionId) is { } former)
                yield return ("automatic/practice/"+entry.Key,new(former.Label,action.Label,prior.Revision){Automatic=true});
    }

    internal static IEnumerable<(int Revision,ArcPosition Position)> Remembered(BookEdition book,Reading state)
    {
        if(book.FindScene(state.SceneId)?.At(state) is not { } scene || !ReaderIntentions.Available(scene,state) ||
            state.Turns.LastOrDefault()?.ActionId=="reader-detour")yield break;
        foreach(var entry in Current(state,scene.ViewpointId))
        {
            if(entry.Narrative is not { } note)continue;
            if(entry.State!="open" && entry.Revision!=state.Revision || note.Automatic &&
                (note.Title==note.Line || entry.Revision<=state.Revision-128))continue;
            bool dormant=entry.Revision<=state.Revision-128;
            if(dormant && (note.Due==null || note.Due>state.Minute+15L))continue;
            if(!Safe(book,scene,state,note.Line) || !Safe(book,scene,state,note.Title))continue;
            var mark=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(entry.Key));
            yield return (entry.Revision,new ArcPosition("thread-"+Convert.ToHexString(mark.AsSpan(0,8)),
                note.Title,entry.State,note.Line,true){Kind="emergent"});
        }
    }

    internal static IEnumerable<string> Observations(BookEdition book,Scene scene,Reading state)
    {
        if(scene.Id!=state.SceneId || scene.Interventions.Count>0 || state.Branch!=null)return [];
        return state.ExperienceHistory.AsEnumerable().Reverse().TakeWhile(e=>e.Revision==state.Revision)
            .Where(e=>e.ActorId==scene.ViewpointId && e.SceneId==scene.Id &&
                e.Narrative is {VisibleToReader:true,Automatic:false} && Safe(book,scene,state,e.Narrative.Line))
            .Select(e=>e.Narrative!.Line).Distinct().Take(4);
    }

    // Only impressions this reader has actually encountered under a different
    // viewpoint. This is a separate journal projection, never provider context.
    public static IReadOnlyList<string> ReaderRecollection(BookEdition book,Reading state)
    {
        if(state.BookId!=book.Id || state.Edition!=book.Edition || state.Branch!=null ||
            book.FindScene(state.SceneId) is not { } scene || !ReaderIntentions.Available(scene,state))return [];
        var results=new List<string>();
        var noted=new HashSet<int>();
        foreach(var entry in state.ExperienceHistory.TakeLast(256).Reverse())
        {
            if(entry.ActorId==scene.ViewpointId || entry.Revision<=0 || entry.Revision>state.Turns.Count ||
                entry.Narrative is not { VisibleToReader:true } note)continue;
            var turn=state.Turns[entry.Revision-1];
            if(turn.Revision!=entry.Revision || turn.SceneId!=entry.SceneId ||
                book.FindScene(turn.FromSceneId) is not {Interventions.Count:0} then ||
                then.ViewpointId!=entry.ActorId)continue;
            if(note.Automatic && !then.Actions.Any(a=>a.Id==turn.ActionId && a.Label==turn.Label))continue;
            string line=note.Automatic?turn.Label:note.Line;
            if(line.Length is 0 or >240 || line.Any(char.IsControl))continue;
            results.Add($"Turn {entry.Revision} · {line}");
            noted.Add(entry.Revision);
            if(results.Count>=6)break;
        }
        // Earlier editions lack explicit plot tags. The reader can still
        // remember the actual choices they made at this shared location.
        // Never reconstruct a passage from unused labels or private metadata.
        if(results.Count<6 && scene.PlaceId!=null)
            foreach(var turn in state.Turns.TakeLast(128).Reverse())
            {
                if(noted.Contains(turn.Revision) || turn.Label.Length is 0 or >160 || turn.Label.Any(char.IsControl) ||
                    book.FindScene(turn.FromSceneId) is not {Interventions.Count:0} then ||
                    then.PlaceId!=scene.PlaceId || then.ViewpointId==scene.ViewpointId ||
                    then.ViewpointId=="source-narrator" || then.Id=="choose-viewpoint" ||
                    book.FindScene(turn.SceneId)?.ViewpointId!=then.ViewpointId ||
                    !then.Actions.Any(a=>a.Id==turn.ActionId && a.Label==turn.Label))continue;
                results.Add($"Turn {turn.Revision} · {turn.Label}");
                if(results.Count>=6)break;
            }
        return results;
    }
}
