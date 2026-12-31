using System.Text.Json;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class StoryWriter
{
    internal sealed record CorrectArrival : IAgentQuestion<SavedRun>;
    internal sealed record DirectArrival(RecordedTurn Step) : IAgentQuestion<SavedRun>;
    internal sealed record EarlierDecisions : IAgentQuestion<IReadOnlyList<ContinuityEvent>>;
    private sealed record TraceCauses : IAgentQuestion<IReadOnlySet<int>>;
    internal sealed record VisibleThreads : IAgentQuestion<string[]>;
    private sealed record PresentOpportunities : IAgentQuestion<string[]>;
    private sealed record CharacterVoice : IAgentQuestion<string>;
    private sealed record CheckCorrection(JsonElement Evidence) : IAgentQuestion<bool>;
    private sealed record CheckBeat(DirectorOpportunity Cue,string Text) : IAgentQuestion<bool>;

    // Each phase has a separate read-only view of its actual head. The
    // questioner cannot choose an edition, a viewpoint or a different page.
    internal static void RegisterEvidence(AgentBus bus,PublishedBook book,SavedRun save)
    {
        var scene=book.Scene(save.State.SceneId);
        bus.Handle<TraceCauses,IReadOnlySet<int>>(AgentDirectory.TraceCauses,
            (_,_,ct)=>
            {
                ct.ThrowIfCancellationRequested();
                return ValueTask.FromResult(ContinuityHistory.CausalTurns(book,save));
            });
        bus.Handle<EarlierDecisions,IReadOnlyList<ContinuityEvent>>(AgentDirectory.EarlierDecisions,
            async (memory,_,token)=>
            {
                token.ThrowIfCancellationRequested();
                // Only the continuity audit can need a label that was passed over.
                var causes=await memory.AskAsync(new TraceCauses(),token);
                return ContinuityHistory.Match(book,save,scene.Passage,
                    performedOnly:memory.Sender!=AgentRole.Continuity,causalTurns:causes);
            });
        bus.Handle<PresentOpportunities,string[]>(AgentDirectory.PresentOpportunities,
            (_,_,_)=>ValueTask.FromResult(ReadingIntelligence.VisibleThreads(book,save,scene)));
        bus.Handle<VisibleThreads,string[]>(AgentDirectory.VisibleThreads,
            async (manager,_,ct)=>
            {
                var opportunities=await manager.AskAsync(new PresentOpportunities(),ct);
                var threads=NarrativeThreads.Snapshot(book.Book,scene,save.State)
                    .Where(t=>t.Kind!="intention").ToArray();
                return threads.Where(t=>t.Open && t.State==NarrativeThreadState.Resurfacing)
                    .Select(t=>t.Development ?? t.Label).Concat(opportunities)
                    .Concat(threads.Where(t=>t.Open && t.State!=NarrativeThreadState.Dormant)
                        .Select(t=>t.Development ?? t.Label))
                    .Where(s=>s.Length is >=6 and <=180 && !s.Any(char.IsControl) &&
                        PassageSafety.Allows(book.Book,scene,save.State,s))
                    .Distinct(StringComparer.Ordinal).Take(4).ToArray();
            });
        bus.Handle<CharacterVoice,string>(AgentDirectory.CharacterVoice,
            (_,_,_)=>ValueTask.FromResult(VoiceFor(book,save,scene)));
    }

    internal void RegisterArrival(AgentBus bus,PublishedBook book,SavedRun save,GenerationSettings settings)
    {
        RegisterEvidence(bus,book,save);
        if (settings.ReconcilePassages)
        {
            bus.Handle<CorrectArrival,SavedRun>(AgentDirectory.CorrectArrival,
                async (editor,_,_)=>await ReconcileAsync(book,save,editor));
            bus.AllowInference<CorrectArrival>(1);
            bus.Handle<CheckCorrection,bool>(AgentDirectory.CheckCorrection,
                async (_,question,_)=>Positive(await AskWritingAsync(StoryTask.Reasoning,CheckCorrections,
                    question.Evidence,180),PassageReconciliation.Tests));
            bus.AllowInference<CheckCorrection>(1);
        }
        if (settings.LiteraryDirector)
        {
            NarrativeOpportunities.Register(bus,book,save);
            ReadingQuality.Register(bus,book,save);
            bus.Handle<DirectArrival,SavedRun>(AgentDirectory.DirectArrival,
                async (director,request,_)=>await DirectAsync(book,save,request.Step,director));
            bus.AllowInference<DirectArrival>(1);
            bus.Handle<CheckBeat,bool>(AgentDirectory.CheckBeat,
                async (_,question,_)=>await LiteraryDirector.VerifyAsync(AgentAsync,question.Cue,question.Text));
            bus.AllowInference<CheckBeat>(1);
        }
    }
}
