using Numa.Core;

namespace Numa.Intelligence;

public sealed record ConsequenceAssessment(int DirectChanges,int SecondaryChanges,int Invalidated,
    int Unaffected,int Alternatives,int Irreversible,IReadOnlyList<int> AffectedChapters)
{
    public int Revision {get;init;}
    public int Version {get;init;}=1;
    public bool Truncated {get;init;}
}

// Evaluate only a resolved step. Forecast effects are private scheduling
// hints, never evidence for advancing a world, issuing an offer or writing prose.
public static class ConsequenceSimulator
{
    public static ConsequenceAssessment Compare(BookEdition book,Reading before,Reading confirmed,
        CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if (before.Id==Guid.Empty || before.Id!=confirmed.Id || before.BookId!=book.Id ||
            confirmed.BookId!=book.Id || before.Edition!=book.Edition || confirmed.Edition!=book.Edition ||
            confirmed.Revision!=before.Revision+1 || confirmed.Turns.LastOrDefault() is not {} turn ||
            turn.Revision!=confirmed.Revision || turn.FromSceneId!=before.SceneId ||
            turn.SceneId!=confirmed.SceneId || turn.Minute!=confirmed.Minute || before.Minute>confirmed.Minute ||
            book.FindScene(before.SceneId) is not {} from || book.FindScene(confirmed.SceneId) is not {} here)
            throw new InvalidOperationException("Consequence review requires consecutive states of one reading.");
        if (here.ViewpointId!=from.ViewpointId || here.HistoryScope!=from.HistoryScope ||
            book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter)!=book.ProfileIdentities.At(from.ViewpointId,null,from.Chapter) ||
            confirmed.Branch!=null || before.Branch!=null ||
            !AuthorialIntegrity.CanRewrite(book,from) || !AuthorialIntegrity.CanRewrite(book,here))
            return new(0,0,0,0,0,0,[]){Revision=turn.Revision};
        var changes=turn.Audit?.Changes.Where(c=>c.KnownTo.Contains(from.ViewpointId) && c.Kind!="scene").ToArray() ?? [];
        var direct=changes.Count(c=>c.CauseRevision==turn.Revision);
        var secondary=changes.Length-direct;
        var facts=before.Facts.ToHashSet(StringComparer.Ordinal);
        facts.SymmetricExceptWith(confirmed.Facts);
        var pending=confirmed.Events.Where(e=>e.Outcome==EventOutcome.Pending && e.CauseRevision==turn.Revision)
            .Select(e=>e.RuleId).ToHashSet(StringComparer.Ordinal);
        var permanent=confirmed.Events.Count(e=>e.Outcome==EventOutcome.Applied && e.ResolvedRevision==turn.Revision &&
            book.EventsById.TryGetValue(e.RuleId,out var r) && r.Permanent);
        permanent+=confirmed.PersonalItems.Count(i=>i.Consumed && before.PersonalItems.Exists(p=>p.Id==i.Id && !p.Consumed));
        var affected=new HashSet<int>();
        var lost=new HashSet<(string Scene,string Action)>();
        var replacements=new HashSet<(string Scene,string Action)>();
        var prior=BookDependencies.Trace(book,before,from,token);
        var next=BookDependencies.Trace(book,confirmed,here,token);
        var pool=prior.Concat(next).Where(d=>d.Chapter>=here.Chapter)
            .Select(d=>d.SceneId).Distinct(StringComparer.Ordinal).Take(129).ToArray();
        int unaffected=0;
        bool clipped=false;
        var oldFacts=before.Facts.ToHashSet(StringComparer.Ordinal);
        var newFacts=confirmed.Facts.ToHashSet(StringComparer.Ordinal);
        foreach (var id in pool.Take(128))
        {
            token.ThrowIfCancellationRequested();
            if (book.FindScene(id) is not {} site || !ChapterPlan.Supported(book,site)) continue;
            bool changed=SceneContinuity.ArrivalIndex(site,before)!=SceneContinuity.ArrivalIndex(site,confirmed) ||
                !(SceneContinuity.ChangedClaims(site,before) ?? []).SequenceEqual(SceneContinuity.ChangedClaims(site,confirmed) ?? []);
            clipped|=site.Actions.Count>128;
            var gained=new List<StoryAction>();
            bool Gate(StoryAction action,Reading state,HashSet<string> held)=>StoryEngine.IsEligible(action,held) &&
                SceneContinuity.Matches(action.Held,state) && action.SituationRequires.All(r=>Situations.Meets(state,r,site.ViewpointId));
            foreach (var action in site.Actions.Take(128))
            {
                bool was=Gate(action,before,oldFacts),now=Gate(action,confirmed,newFacts);
                if (was==now) continue;
                changed=true;
                if (was) lost.Add((id,action.Id)); else gained.Add(action);
            }
            if (book.AuthorPolicy is { Reconvergence:true } policy)
                foreach (var alt in gained)
                    if (policy.RoutePurposes.TryGetValue(alt.Id,out var goal) &&
                        lost.Any(l=>l.Scene==id && policy.RoutePurposes.GetValueOrDefault(l.Action)==goal))
                        replacements.Add((id,alt.Id));
            if (changed || next.Any(d=>d.SceneId==id && d.CauseRevision==turn.Revision))
                affected.Add(site.Chapter);
            else unaffected++;
        }
        // Three bounded passes include secondary event dependencies even
        // where the real event is still contingent on a later decision.
        var linked=new HashSet<string>(StringComparer.Ordinal);
        for (int depth=0;depth<3;depth++)
        {
            var step=book.EventRules.Where(r=>!linked.Contains(r.Id) && (pending.Contains(r.Id) ||
                r.AfterEvent!=null && linked.Contains(r.AfterEvent) || r.Requires.Any(facts.Contains) ||
                r.Forbids.Any(facts.Contains) || r.Maintain.Any(facts.Contains))).Take(64).ToArray();
            if (step.Length==0) break;
            foreach (var rule in step)
            {
                token.ThrowIfCancellationRequested();
                linked.Add(rule.Id);
                facts.UnionWith(rule.Add);
                facts.UnionWith(rule.Remove);
                if (book.FindScene(rule.SiteSceneId) is {} site && site.ViewpointId==here.ViewpointId &&
                    site.HistoryScope==here.HistoryScope && site.Chapter>=here.Chapter &&
                    book.ProfileIdentities.At(site.ViewpointId,null,site.Chapter)==book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter))
                    affected.Add(site.Chapter);
            }
        }
        return new(direct,secondary+linked.Count,lost.Count,unaffected,replacements.Count,permanent,
            affected.Order().Take(48).ToArray()) { Revision=confirmed.Revision,
            Truncated=clipped || pool.Length>128 || affected.Count>48 || linked.Count>=64 };
    }
}
