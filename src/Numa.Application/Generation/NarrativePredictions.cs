using Numa.Core;

namespace Numa.Web.Services;

// Keep only pre-review numeric evidence across the await. The forecast never
// goes into a provider prompt and cannot approve a draft, edit or utterance.
internal static partial class NarrativePredictions
{
    private static PredictionEngine? Active(PredictionTask task) =>
        ReadingWork.Current?.Predictions is { } engine && engine.Enabled(task) ? engine : null;

    private static float Scale(int value,int upper) => Math.Clamp((float)value/upper,0,1);

    internal static bool SameScope(BookEdition edition,Scene current,string site,string? counterpart=null) =>
        edition.FindScene(site) is {} source && source.ViewpointId==current.ViewpointId &&
        source.HistoryScope==current.HistoryScope && source.Interventions.Count==0 &&
        edition.ProfileIdentities.At(current.ViewpointId,counterpart,source.Chapter)==
            edition.ProfileIdentities.At(current.ViewpointId,counterpart,current.Chapter);

    // Abstain when even one item used by the existing checker can describe a
    // previous holder of this role. Filtering only the features would still
    // label them with a verdict derived from the other person's sample.
    internal static bool SameHistory(BookEdition edition,Scene scene,Reading state,string? counterpart=null) =>
        state.BookId==edition.Id && state.Edition==edition.Edition && state.SceneId==scene.Id &&
        state.Branch==null && ReadingWorld.Position(state)<0 &&
        state.Turns.TakeLast(12).All(t=>SameScope(edition,scene,t.FromSceneId,counterpart) &&
            SameScope(edition,scene,t.SceneId,counterpart));

    private static float Coverage(HashSet<string> terms,string text)
    {
        var source=ContinuityHistory.Words(text).Distinct(StringComparer.Ordinal).ToArray();
        return source.Length==0 ? 0 : (float)source.Count(terms.Contains)/source.Length;
    }

    internal sealed class Forecast(PredictionEngine engine,PredictionTask task,float[] features,double baseline)
    {
        internal PredictionAnswer Answer { get; }=engine.Ask(task,features,baseline);

        internal void Complete(bool observed) =>
            engine.Observe(task,features,observed ? 1 : 0,baseline);
    }

    internal static Forecast? Draft(string draft,string outcome,int attempt,bool speech)
    {
        const PredictionTask task=PredictionTask.DraftRejection;
        if (Active(task) is not { } engine) return null;
        var terms=ContinuityHistory.Words(draft).ToHashSet(StringComparer.Ordinal);
        // Only drafts which already passed all local guards reach this review.
        return new(engine,task,[
            Scale(draft.Length,WritingContract.MaximumCharacters),
            Scale(outcome.Length,WritingContract.MaximumCharacters),
            Scale(Math.Abs(draft.Length-outcome.Length),Math.Max(1,Math.Max(draft.Length,outcome.Length))),
            Coverage(terms,outcome),speech ? 1 : 0,attempt>1 ? 1 : 0
        ],0);
    }

    internal static Forecast? Continuity(int lines,IReadOnlyList<ContinuityEvent> history,
        int visibleConditions,int links)
    {
        const PredictionTask task=PredictionTask.ContinuityRisk;
        if (Active(task) is not { } engine || history.Count==0) return null;
        return new(engine,task,[
            Scale(lines,16),Scale(history.Count,32),Scale(history.Count(e=>e.Causal),history.Count),
            Scale(visibleConditions,6),Scale(history.Count(e=>e.NotChosen.Length>0),history.Count),Scale(links,16)
        ],links>0 ? 1 : 0);
    }

    internal static Forecast? Response(int characters,int memories,int reactions,int conditions,
        bool seesSpeaker,bool signal)
    {
        const PredictionTask task=PredictionTask.CharacterResponse;
        if (Active(task) is not { } engine) return null;
        return new(engine,task,[
            Scale(characters,600),Scale(memories,8),Scale(reactions,8),Scale(conditions,8),
            seesSpeaker ? 1 : 0,signal ? 1 : 0
        ],1);
    }

    internal sealed class MemoryRanking(PredictionEngine engine,float[][] features,int[] order)
    {
        internal MemoryCandidate[] Apply(MemoryCandidate[] entries) => order.Select(i=>entries[i]).ToArray();

        // One grouped label for the winner among the alternatives shown.
        // Losing a comparison does not imply the evidence was irrelevant.
        internal void Accepted(int slot)
        {
            var winner=order[slot];
            engine.ObserveBatch(features.Select((row,i)=>new PredictionSample(PredictionTask.MemoryRelevance,
                row,i==winner ? 1 : 0,i==0 ? 1 : 0)).ToArray());
        }
    }

    // Restrict learned ordering to the confirmed memory agent. Explicit
    // comparisons and action discovery must keep their original ordering.
    internal static MemoryRanking? Memories(string passage,MemoryCandidate[] entries)
    {
        const PredictionTask task=PredictionTask.MemoryRelevance;
        if (entries.Length<2 || AgentBus.Current?.Role!=AgentRole.Memory || Active(task) is not { } engine)
            return null;
        var terms=ContinuityHistory.Words(passage).ToHashSet(StringComparer.Ordinal);
        var first=entries.Min(c=>c.Revision);
        var span=Math.Max(1L,(long)entries.Max(c=>c.Revision)-first);
        var features=entries.Select((c,i)=>
        {
            var words=ContinuityHistory.Words(c.Evidence).ToHashSet(StringComparer.Ordinal);
            var shared=words.Count(terms.Contains);
            return new float[] {Coverage(terms,c.Cue),Scale(shared,Math.Max(1,words.Count)),
                Scale(shared,Math.Max(1,terms.Count)),Scale(c.Evidence.Length,240),
                (float)((long)c.Revision-first)/span,Scale(i,entries.Length-1)};
        }).ToArray();
        var scores=features.Select((row,i)=>engine.Ask(task,row,i==0 ? 1 : 0)).ToArray();
        var order=Enumerable.Range(0,entries.Length);
        if (scores.All(score=>score.Learned)) order=order.OrderByDescending(i=>scores[i].Score);
        return new(engine,features,order.ToArray());
    }
}
