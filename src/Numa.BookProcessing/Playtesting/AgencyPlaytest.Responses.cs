using Numa.Core;

namespace Numa.BookStudio;

// Keep only proof of an observed outcome. The trait, interpretation and profile
// never enter the published action, its receipt or the verification report.
public sealed record ResponseCoverage(int Version,int Compiled,IReadOnlyList<ResponseTrial> Trials);
public sealed record ResponseTrial(string Id,string Status,bool Opportunity=false)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool RecallPlayed { get; init; }
}

internal sealed partial class AgencyPlaytest
{
    internal static ResponseCoverage? CheckResponses(StoryPackage package,CancellationToken token)
    {
        if (package.Book.Responses is not { Count:>0 } responses) return null;
        var playback=new AgencyPlaytest(package);
        var trials=new List<ResponseTrial>();
        foreach (var response in StudioSource.Sample(responses,16))
        {
            token.ThrowIfCancellationRequested();
            trials.Add(playback.TestResponse(response,token));
        }
        return new(1,responses.Count,trials);
    }

    private ResponseTrial TestResponse(CharacterResponse response,CancellationToken token)
    {
        var cause=book.FindScene(response.Cause.SceneId)!;
        var status="unreached";
        foreach (var origin in Visits(cause,token).Take(2))
        {
            var before=ReadingControls.AfterInterventions(cause,StoryEngine.Available(book,origin));
            if (before.FirstOrDefault(a=>a.Id==response.Cause.ActionId) is not {} action ||
                Play(book,origin,action) is not {} state) { status="unavailable"; continue; }
            if (state.Turns[^1].Response?.Witnesses.Contains(response.ActorId)!=true)
            { status="unwitnessed"; continue; }
            var observed=state.Revision;
            if (response.Cause!=response.Effect)
            {
                var effect=Reach(state,response.Effect,token);
                if (effect==null) { status="effect unavailable"; continue; }
                state=effect;
            }
            if (state.Turns[^1].Response is not { } trace || trace.ResponseId!=response.Id ||
                trace.CauseRevision!=observed) { status="no matching reply"; continue; }
            var restored=EditionPlaytest.Restore(state);
            var saved=restored.Turns[^1];
            if (saved.Response?.ResponseId!=response.Id || saved.Response.CauseRevision!=observed ||
                saved.Passage!=state.Turns[^1].Passage || !saved.Passage.Contains(response.Passage,StringComparison.Ordinal))
                return new(response.Id,"reload mismatch");
            return new(response.Id,"observed",response.Opportunity is {} follow && Reach(restored,follow,token)!=null)
            {
                RecallPlayed=response.Recall is {} recall && ReachCue(restored,recall,token)
            };
        }
        return new(response.Id,status);
    }

    private bool ReachCue(Reading state,ResponseRecall recall,CancellationToken token)
    {
        var result=Reach(state,recall.SceneId,menu=>StoryEngine.MatchAction(menu,recall.Label),token);
        if (result==null) return false;
        var reopened=EditionPlaytest.Restore(result);
        return reopened.Turns[^1].OfferRevision==state.Revision && reopened.Turns[^1].Passage==recall.Passage &&
            !StoryEngine.Available(book,reopened).Any(a=>a.Id==result.Turns[^1].ActionId);
    }

    private Reading? Reach(Reading state,StoryTrigger target,CancellationToken token) =>
        Reach(state,target.SceneId,_=>target.ActionId,token);

    private Reading? Reach(Reading state,string sceneId,Func<IReadOnlyList<StoryAction>,string?> identify,
        CancellationToken token)
    {
        for (int step=0;step<=Horizon;step++)
        {
            token.ThrowIfCancellationRequested();
            var scene=book.FindScene(state.SceneId)!;
            if (scene.Ending) break;
            var menu=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,state));
            if (scene.Id==sceneId)
            {
                var match=identify(menu);
                return menu.FirstOrDefault(a=>a.Id==match) is {} act ? Play(book,state,act) : null;
            }
            if (Forward(book,scene,menu,null,sceneId) is not {} next ||
                Play(book,state,next) is not {} advanced) break;
            state=advanced;
        }
        return null;
    }
}
