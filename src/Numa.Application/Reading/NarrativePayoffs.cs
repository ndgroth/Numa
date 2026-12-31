using Numa.Core;

namespace Numa.Web.Services;

internal static class NarrativePayoffs
{
    internal sealed record Rank(IReadOnlyList<NarrativeProposal> Candidates) :
        IAgentQuestion<IReadOnlyList<NarrativeProposal>>;

    internal static void Register(AgentBus bus,PublishedBook book,SavedRun save)
    {
        bus.Handle<AgentContinuity.FollowUp,IReadOnlyList<AgentCheckpoint>>(AgentDirectory.FollowUp, (_,_,_)=>ValueTask.FromResult(AgentContinuity.From(book,save)));
        bus.Handle<Rank,IReadOnlyList<NarrativeProposal>>(AgentDirectory.Rank, async (agent,question,ct)=>
            {
                ct.ThrowIfCancellationRequested();
                var previous=(await agent.AskAsync(new AgentContinuity.FollowUp(),ct))
                    .Where(e=>e.To==AgentNames.Display(AgentRole.Payoff)).ToLookup(e=>e.Turn);
                var scene=book.Scene(save.State.SceneId);
                var state=save.State;
                var recent=save.Moments.SkipLast(1).TakeLast(48).Select(m=>m.Direction)
                    .OfType<DirectionReceipt>().Where(d=>d.Actor==scene.ViewpointId && d.Revision<state.Revision &&
                        book.Book.FindScene(d.Scene)?.HistoryScope==scene.HistoryScope && d.Technique!="none").ToArray();
                var used=recent.SelectMany(d=>d.SupportingTurns ?? (d.EarlierTurn is int t ? [t] : Array.Empty<int>()))
                    .ToHashSet();
                var graph=ReadingKnowledge.Causes(book,save);
                var threads=NarrativeThreads.Snapshot(book.Book,scene,state)
                    .Where(t=>t.Kind!="intention" && t.Open && !t.Missed).ToArray();
                int Merit(NarrativeProposal idea)
                {
                    if (idea.EarlierTurn is not int at) return idea.Technique=="omission" ? 1 : 2;
                    var age=state.Revision-at;
                    if (age<6 || used.Contains(at) || idea.SupportingTurns?.Any(used.Contains)==true) return -1;
                    var promised=threads.Any(t=>t.IntroducedAt==at || t.LastChangedAt==at);
                    int variety=recent.TakeLast(2).Count(d=>d.Technique==idea.Technique);
                    if (age<12 && previous[at].Any(e=>e.From==AgentNames.Display(AgentRole.Journal))) return -1;
                    if (previous[at].Any(e=>e.From==AgentNames.Display(AgentRole.Social))) promised=true;
                    return 2+Math.Min(age/8,5)+Math.Min(graph.Weight(at),6)+(promised ? 4 : 0)+
                        (idea.Technique=="pattern" ? 4 : 0)+(idea.Anchors.Length>0 ? 6 : 0)-variety*3;
                }
                IReadOnlyList<NarrativeProposal> eligible=question.Candidates.Select(c=>(Cue:c,Score:Merit(c)))
                    .Where(p=>p.Score>0).OrderByDescending(p=>p.Score).Select(p=>p.Cue)
                    .DistinctBy(c=>c.Evidence).Take(36).ToArray();
                return eligible;
            });
    }
}
