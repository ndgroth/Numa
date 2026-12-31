using Numa.Core;
using System.Runtime.CompilerServices;

namespace Numa.Web.Services;

internal static class ReadingQuality
{
    private static readonly ConditionalWeakTable<SavedRun,ConditionalWeakTable<BookEdition,Lazy<IReadOnlyList<LiteraryFinding>>>> Assessments=new();

    internal static IReadOnlyList<LiteraryFinding> Evaluate(PublishedBook book,SavedRun save)
    {
        if (book.Digest!=save.EditionDigest) return [];
        return Assessments.GetOrCreateValue(save).GetValue(book.Book,
            _=>new(()=>Measure(book,save))).Value;
    }

    private static IReadOnlyList<LiteraryFinding> Measure(PublishedBook book,SavedRun save)
    {
        var state=save.State;
        if (state.BookId!=book.Book.Id || state.Edition!=book.Book.Edition || save.EditionDigest!=book.Digest ||
            state.Turns.Count!=state.Revision || save.Moments.Count!=state.Revision+1 ||
            state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            book.Book.FindScene(state.SceneId) is not {} here || here.Interventions.Count!=0 ||
            save.Moments[^1].SceneId!=here.Id) return [];
        var owner=book.Book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter);
        var samples=new List<EditorialSample>();
        // Keep the near window dense. Sample the rest across the length of
        // this reading, even after hundreds of decisions. No future text.
        var remaining=Math.Max(0,state.Revision-64);
        var indices=Enumerable.Range(0,Math.Min(state.Revision,64)).Select(i=>state.Revision-i)
            .Concat(Enumerable.Range(0,Math.Min(64,remaining)).Select(i=>remaining-i*(remaining-1)/Math.Max(1,Math.Min(63,remaining-1))));
        foreach (var i in indices)
        {
            if (RecordedTurn.At(book.Book,save,i) is not { SameViewpoint:true } step ||
                step.Origin.ViewpointId!=here.ViewpointId || step.Origin.HistoryScope!=here.HistoryScope ||
                step.Destination.HistoryScope!=here.HistoryScope ||
                book.Book.ProfileIdentities.At(here.ViewpointId,null,step.Origin.Chapter)!=owner ||
                book.Book.ProfileIdentities.At(here.ViewpointId,null,step.Destination.Chapter)!=owner ||
                step.After.Detour!=null || step.Origin.Interventions.Count>0 ||
                !AuthorialIntegrity.CanRewrite(book.Book,step.Origin) ||
                !AuthorialIntegrity.CanRewrite(book.Book,step.Destination)) continue;
            if (step.After is not { Source:"authored" or "ai", Expansion:null,Wording:null,ReadThrough:null } ||
                step.Typed || step.Turn.Passage.Length is 0 or >2400 || step.Destination.Interventions.Count>0 ||
                ContinuityHistory.DeliveredOutcome(book.Book,save,step,i) is not {Length:>0 and <=2400} delivered) continue;
            var spoken=step.After.GeneratedSpeech ?? step.Turn.Speech;
            string? speaker=spoken is [{ } single] && single.Length>=delivered.Length-2 ? single.CharacterId : null;
            samples.Add(new(step.Origin.Chapter,step.Origin.Id,new(i,delivered,step.Turn.Passage,speaker,
                step.After.Direction?.EarlierTurn!=null || step.After.Connections is {Count:>0},
                step.Origin!=step.Destination || step.Turn.Audit?.Changes.Any(change=>change.Kind!="clock" &&
                    change.KnownTo.Contains(here.ViewpointId))==true)));
        }
        samples.Reverse();
        var near=samples.Where(s=>s.Passage.Revision>state.Revision-64).Select(s=>s.Passage).ToArray();
        return [..LiteraryQuality.Evaluate(near,NarrativeThreads.Snapshot(book.Book,here,state)
            .Count(thread=>thread.State==NarrativeThreadState.Dormant)),..LongFormEditor.Review(samples,here.Chapter,here.Id)];
    }

    internal static string Guidance(IReadOnlyList<LiteraryFinding> findings) =>
        findings.Count==0 ? "" : "\n"+string.Join(" ",findings.Select(f=>f.Guidance).Distinct().Take(2));

    internal sealed record EvaluatePassages : IAgentQuestion<IReadOnlyList<LiteraryFinding>>;
    private sealed record CompareChapters : IAgentQuestion<IReadOnlyList<LiteraryFinding>>;

    internal static void Register(AgentBus bus,PublishedBook book,SavedRun save)
    {
        var assessment=new Lazy<IReadOnlyList<LiteraryFinding>>(()=>Evaluate(book,save));
        bus.Handle<CompareChapters,IReadOnlyList<LiteraryFinding>>(AgentDirectory.CompareChapters, (_,_,token)=>
            {
                token.ThrowIfCancellationRequested();
                return ValueTask.FromResult(assessment.Value);
            });
        bus.Handle<EvaluatePassages,IReadOnlyList<LiteraryFinding>>(AgentDirectory.EvaluatePassages, (quality,_,token)=>
                quality.AskAsync(new CompareChapters(),token));
    }
}
