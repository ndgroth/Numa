namespace Numa.Core;

// Return the result of a short proof, never a playable alternative edition.
// Both paths begin with the same reading and follow the same onward choices.
public sealed record ResponseRehearsal(string Status,bool Suggested=false,bool Replayed=false,
    bool ControlExcluded=false,int Steps=0)
{
    public static ResponseRehearsal Test(BookEdition book,Reading opening,CharacterResponse proposal,
        string controlId,IReadOnlyList<string> onward,CancellationToken token=default)
    {
        if (proposal.Recall is not {} recall || proposal.Cause!=proposal.Effect || proposal.Opportunity!=null ||
            opening.SceneId!=proposal.Cause.SceneId || proposal.Cause.ActionId==controlId ||
            opening.BookId!=book.Id || opening.Edition!=book.Edition || onward.Count>128 ||
            opening.Turns.Count>4096 || opening.Branch!=null) return new("unavailable");
        var trial=book.WithTrialResponse(proposal);
        Reading? Play(Reading state,string id)
        {
            token.ThrowIfCancellationRequested();
            var scene=trial.FindScene(state.SceneId)!;
            var choices=ReadingControls.AfterInterventions(scene,StoryEngine.Available(trial,state));
            var choice=choices.FirstOrDefault(c=>c.Id==id);
            if (choice==null || ReadingControls.AtIntervention(scene,id)) return null;
            var next=StoryEngine.Apply(trial,state,id);
            return next.Branch==null && ReadingWorld.Position(next)<0 && next.Turns[^1].ActionId==id ? next : null;
        }
        try
        {
            if (Play(opening,proposal.Cause.ActionId) is not {} chosen ||
                Play(opening,controlId) is not {} other) return new("unavailable");
            if (chosen.Turns[^1].Response?.ResponseId!=proposal.Id) return new("reply not witnessed");
            if (other.Turns[^1].Response?.ResponseId==proposal.Id) return new("control also triggered");
            int reply=chosen.Revision;
            foreach (var id in onward)
            {
                if (Play(chosen,id) is not {} next) return new("route unavailable");
                chosen=next;
                if (other.SceneId!=next.Turns[^1].FromSceneId)
                {
                    if (other.SceneId!=next.SceneId) return new("paths separated");
                    continue;
                }
                if (Play(other,id) is not {} parallel) return new("control unavailable");
                other=parallel;
            }
            if (chosen.SceneId!=recall.SceneId || other.SceneId!=chosen.SceneId) return new("paths separated");
            var pool=StoryEngine.Available(trial,chosen);
            var match=StoryEngine.MatchAction(pool,recall.Label);
            if (match==null || !pool.Any(a=>a.Id==match && a.RememberedResponse==reply))
                return new("cue unavailable");
            var suggested=StoryEngine.Suggest(trial,chosen).Any(a=>a.Id==match);
            bool excluded=StoryEngine.MatchAction(StoryEngine.Available(trial,other),recall.Label)==null;
            var played=Play(chosen,match);
            if (played==null || !ResponseIndex.MatchesRecall(proposal,played.Turns[^1],reply))
                return new("choice unavailable");
            var restored=System.Text.Json.JsonSerializer.Deserialize<Reading>(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(played))!;
            bool saved=ResponseIndex.MatchesRecall(proposal,restored.Turns[^1],reply) &&
                !StoryEngine.Available(trial,restored).Any(a=>a.RememberedResponse==reply);
            return new(saved && excluded ? "verified" : "inconclusive",suggested,saved,excluded,onward.Count);
        }
        catch (InvalidOperationException) { return new("unavailable"); }
    }
}
