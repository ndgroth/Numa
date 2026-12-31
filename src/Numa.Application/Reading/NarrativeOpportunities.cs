using Numa.Core;

namespace Numa.Web.Services;

internal sealed record NarrativeProposal(string Technique,string Evidence,int? EarlierTurn)
{
    internal int[]? SupportingTurns { get; init; }
    internal int[] Anchors { get; init; }=[];
}

// Every proposal needs an anchor on the reached page. No encounter with
// a rejected branch, unpublished ending or hypothetical outcome is evidence.
internal static class NarrativeOpportunities
{
    internal sealed record Find : IAgentQuestion<IReadOnlyList<NarrativeProposal>>;
    private sealed record Unanswered : IAgentQuestion<IReadOnlyList<ReadingOmission>>;
    private sealed record WitnessedDifferences : IAgentQuestion<IReadOnlyList<string>>;

    internal static void Register(AgentBus bus,PublishedBook book,SavedRun save)
    {
        NarrativePayoffs.Register(bus,book,save);
        bus.Handle<WitnessedDifferences,IReadOnlyList<string>>(AgentDirectory.WitnessedDifferences, (_,_,_)=>ValueTask.FromResult(
                DramaticIrony.Contrasts(book.Book,book.Scene(save.State.SceneId),save.State)));
        bus.Handle<Unanswered,IReadOnlyList<ReadingOmission>>(AgentDirectory.Unanswered, (_,_,_)=>ValueTask.FromResult(ReadingOmissions.Find(book,save)));
        bus.Handle<Find,IReadOnlyList<NarrativeProposal>>(AgentDirectory.Find, async (agent,_,token)=>
            {
                var history=await agent.AskAsync(new StoryWriter.EarlierDecisions(),token);
                var missed=await agent.AskAsync(new Unanswered(),token);
                var scene=book.Scene(save.State.SceneId);
                var prior=save.Moments.SkipLast(1).TakeLast(96).Select(m=>m.Direction)
                    .OfType<DirectionReceipt>().Where(c=>c.Actor==scene.ViewpointId).ToArray();
                var earned=history.Where(e=>save.State.Revision-e.Revision>=6 && e.Chapter<scene.Chapter &&
                    !prior.Any(p=>p.EarlierTurn==e.Revision || p.SupportingTurns?.Contains(e.Revision)==true)).ToArray();
                var causes=ReadingKnowledge.Causes(book,save);
                var candidates=new List<NarrativeProposal>();
                foreach (var contrast in await agent.AskAsync(new WitnessedDifferences(),token))
                    candidates.Add(new("contrast",contrast,null));
                foreach (var e in earned.OrderByDescending(c=>c.Causal)
                    .ThenByDescending(c=>causes.Weight(c.Revision)).ThenBy(c=>c.Revision))
                    candidates.Add(new("return",e.Outcome,e.Revision) { Anchors=e.CausalStarts });
                // Two confirmed decisions that independently mention the same
                // distinctive concern can support a joint recollection.
                var vocabulary=ContinuityHistory.Words(scene.Passage)
                    .Except(ContinuityHistory.Words(scene.ViewpointName ?? "")).ToHashSet(StringComparer.Ordinal);
                var recurrent=earned.SelectMany(e=>ContinuityHistory.Words(e.Outcome).Where(vocabulary.Contains)
                        .Distinct().Select(word=>(word,e))).GroupBy(x=>x.word)
                    .Where(g=>g.Count() is >=2 and <=4).Select(g=>g.Select(x=>x.e).OrderBy(x=>x.Revision).ToArray())
                    .FirstOrDefault(items=>items[0].Chapter<items[^1].Chapter && items[0].Outcome!=items[^1].Outcome &&
                        items[0].Outcome.Length+items[^1].Outcome.Length<450);
                if (recurrent!=null)
                    candidates.Insert(0,new("pattern",recurrent[0].Outcome+" "+recurrent[^1].Outcome,recurrent[0].Revision)
                        {SupportingTurns=[recurrent[0].Revision,recurrent[^1].Revision]});

                foreach (var item in missed.Where(m=>m.Status is "repeated" or "expired" or "declined" &&
                    m.LastTurn<save.State.Revision && m.Label.Length<=150 && !m.Label.Any(char.IsControl) &&
                    ContinuityHistory.Words(m.Label).Distinct().Count(vocabulary.Contains)>=2 &&
                    PassageSafety.Allows(book.Book,scene,save.State,m.Label)).Take(2))
                {
                    var evidence=item.Status switch
                    {
                        "expired"=>"The opportunity expired: ",
                        "declined"=>"Explicitly declined at that encounter: ",
                        _=>"Offered more than once and passed over on those occasions: "
                    };
                    candidates.Add(new("omission",evidence+item.Label,null));
                }
                return await agent.AskAsync(new NarrativePayoffs.Rank(candidates),token);
            });
    }
}
