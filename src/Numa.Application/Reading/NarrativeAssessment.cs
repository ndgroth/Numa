using Numa.Core;

namespace Numa.Web.Services;

public sealed record NarrativeBeat(int Turn,int Chapter,int Tension,int Intensity,bool Consequence,
    bool Voluntary,bool Encounter,bool Callback);
public sealed record NarrativeAssessment(IReadOnlyList<NarrativeBeat> Beats,int OpenThreads,int ResolvedThreads,
    int ReturningCharacters,int ActiveThemes,int SignificantChoices,int StalledTurns,string Advice,bool Preserve)
{
    public NarrativeForecast Forecast { get; }=NarrativeForecast.Measure(Beats);
    internal static NarrativeAssessment Assess(PublishedBook book,SavedRun save,IReadOnlyList<LiteraryFinding> quality)
    {
        var state=save.State;
        var scene=book.Scene(state.SceneId);
        var owner=book.Book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter);
        var beats=new List<NarrativeBeat>();
        var cast=new HashSet<string>();
        var returning=new HashSet<string>();
        int stalled=0,pressure=0,significant=0;
        if (state.BookId==book.Book.Id && state.Edition==book.Book.Edition && save.EditionDigest==book.Digest &&
            state.Revision==state.Turns.Count && save.Moments.Count==state.Revision+1 && state.Branch==null)
        for (int i=Math.Max(1,state.Revision-47);i<=state.Revision;i++)
        {
            if (RecordedTurn.At(book.Book,save,i) is not {SameViewpoint:true} step ||
                !step.HasVerifiedOrigin(book.Book,save) || step.Origin.ViewpointId!=scene.ViewpointId ||
                step.Origin.HistoryScope!=scene.HistoryScope || step.Destination.HistoryScope!=scene.HistoryScope ||
                book.Book.ProfileIdentities.At(scene.ViewpointId,null,step.Origin.Chapter)!=owner ||
                book.Book.ProfileIdentities.At(scene.ViewpointId,null,step.Destination.Chapter)!=owner ||
                step.After.Detour!=null || step.After.ReadThrough!=null || step.Origin.Interventions.Count!=0 ||
                !AuthorialIntegrity.CanRewrite(book.Book,step.Origin)) continue;
            var t=step.Turn;
            var seen=t.Audit?.Changes.Where(c=>c.KnownTo.Contains(scene.ViewpointId))
                .Select(c=>c.Kind).Distinct().Take(24).ToArray() ?? [];
            var consequence=seen.Any(k=>k is not ("scene" or "clock" or "attempt"));
            bool voluntary=ReadingContext.IsDecision(book.Book,step.Origin,step.Before,step.After,t) &&
                (step.Typed || t.Offered is {Count:>1});
            if (voluntary && consequence) significant++;
            stalled=consequence || t.FromSceneId!=t.SceneId ? 0 : stalled+1;
            var emotional=seen.Count(k=>k is "trait" or "belief" or "social" or "development" or "participation");
            bool blocked=ActionTiming.WasInterrupted(t) || t.Attempt?.Result is "partial" or "failure";
            bool quiet=step.Origin.Actions.Any(a=>a.Id==t.ActionId && a.Quiet);
            pressure=Math.Clamp(pressure+(blocked ? 3 : 0)+(seen.Contains("event") ? 2 : 0)+
                (emotional>0 ? 1 : 0)-(quiet ? 3 : !blocked ? 1 : 0),0,10);
            foreach (var speech in (step.After.GeneratedSpeech ?? t.Speech ?? []).Take(32))
                if (speech.CharacterId!=scene.ViewpointId && !cast.Add(speech.CharacterId)) returning.Add(speech.CharacterId);
            beats.Add(new(i,step.Origin.Chapter,pressure,Math.Min(10,emotional*3+(blocked?2:0)),consequence,
                voluntary,t.Speech?.Count>0 || t.ObservedExchange!=null,step.After.Direction?.EarlierTurn!=null));
        }
        var threads=NarrativeThreads.Snapshot(book.Book,scene,state).Where(t=>t.Kind!="intention").ToArray();
        int open=threads.Count(t=>t.Open),resolved=threads.Length-open;
        int themes=StoryEngine.CurrentBeats(book.Book,state).Count(b=>b.ReaderVisible);
        var recent=beats.TakeLast(8).ToArray();
        bool preserve=recent.Count(b=>b.Callback)>=2 || LongFormEditor.PreferSource(quality) ||
            !AuthorialIntegrity.CanRewrite(book.Book,scene);
        string advice=preserve ? "Keep the author’s wording." :
            recent.Count(b=>b.Intensity>=5 || b.Tension>=6)>=3 ? "Allow a quieter beat when circumstances permit." :
            stalled>=4 ? "Prefer an available way forward over a repeated exchange." :
            recent.Length>=5 && recent.Count(b=>b.Consequence)>=5 ? "Give existing consequences room to register." :
            scene.Ending ? "Preserve genuine uncertainty at the close." :
            open>=3 ? "Favor a witnessed loose end over a new mystery." :
            themes>0 ? "Keep the current theme implicit in an established detail." :
            "Let the current scene set the pace.";
        return new(beats,open,resolved,returning.Count,themes,significant,stalled,advice,preserve);
    }
}
