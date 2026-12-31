using Numa.Core;

namespace Numa.Web.Services;

public sealed record AgentCheckpoint(int Turn,int Chapter,string From,string To,string Purpose);

// Rebuild handoffs from already committed story receipts. A second durable
// event log would keep obsolete forks alive and duplicate private text.
internal static class AgentContinuity
{
    internal sealed record FollowUp : IAgentQuestion<IReadOnlyList<AgentCheckpoint>>;

    internal static IReadOnlyList<AgentCheckpoint> From(PublishedBook book,SavedRun save)
    {
        if (save.EditionDigest!=book.Digest || save.State.BookId!=book.Book.Id ||
            save.State.Edition!=book.Book.Edition || save.State.Branch!=null ||
            book.Book.FindScene(save.State.SceneId) is not {} here ||
            !AuthorialIntegrity.CanRewrite(book.Book,here) || save.Moments.Count==0 ||
            save.Moments[^1].SceneId!=here.Id || save.Moments[^1].ViewpointId!=here.ViewpointId) return [];
        var owner=book.Book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter);
        var list=new List<AgentCheckpoint>();
        for (int i=save.Moments.Count-1;i>=Math.Max(1,save.Moments.Count-128) && list.Count<64;i--)
        {
            if (RecordedTurn.At(book.Book,save,i) is not { SameViewpoint:true } step ||
                !step.HasVerifiedOrigin(book.Book,save) || step.Origin.ViewpointId!=here.ViewpointId ||
                step.Origin.HistoryScope!=here.HistoryScope || step.Destination.HistoryScope!=here.HistoryScope ||
                step.After is not { Detour:null,ReadThrough:null } || step.After.Minute!=step.Turn.Minute ||
                book.Book.ProfileIdentities.At(here.ViewpointId,null,step.Origin.Chapter)!=owner ||
                book.Book.ProfileIdentities.At(here.ViewpointId,null,step.Destination.Chapter)!=owner ||
                !AuthorialIntegrity.CanRewrite(book.Book,step.Origin) ||
                !AuthorialIntegrity.CanRewrite(book.Book,step.Destination)) continue;
            void Emit(AgentRole from,AgentRole to,string purpose)
            {
                if (list.Count<64)
                    list.Add(new(step.Number,step.Origin.Chapter,AgentNames.Display(from),AgentNames.Display(to),purpose));
            }
            if (step.After.Direction is {Version:1} d && d.Actor==here.ViewpointId &&
                d.Revision==step.Number && d.Scene==step.After.SceneId && d.EarlierTurn>0 && d.EarlierTurn<step.Number)
                Emit(AgentRole.Director,AgentRole.Payoff,"Avoid repeating a callback");
            if (step.After.Reflection is {Version:1} entry && entry.Actor==here.ViewpointId &&
                entry.Revision==step.Number && entry.Minute==step.After.Minute && entry.Chapter==step.Origin.Chapter)
                Emit(AgentRole.Journal,AgentRole.Payoff,"Allow a reflection to settle");
            if (step.After.Repair?.Revision==step.Number)
                Emit(AgentRole.Continuity,AgentRole.LongForm,"Compare the revised passage");
            if (step.Turn.Audit is not {} audit || audit.Actor!=here.ViewpointId) continue;
            var changes=audit.Changes.Where(c=>c.KnownTo.Contains(here.ViewpointId)).Select(c=>c.Kind).ToHashSet();
            if (changes.Overlaps(["item","fact","situation"]))
                Emit(AgentRole.World,AgentRole.Causality,"Revalidate downstream conditions");
            if (changes.Overlaps(["belief","social","participation","trait"]))
                Emit(AgentRole.Social,AgentRole.Payoff,"Check an earlier relationship change");
        }
        return list;
    }
}
