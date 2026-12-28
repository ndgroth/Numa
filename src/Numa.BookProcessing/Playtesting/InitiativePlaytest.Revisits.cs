using Numa.Core;

namespace Numa.BookStudio;

// Counts are by plan, including when several actions compete on the same
// return. Different waits can produce different tactics for a single plan.
public sealed record GoalRevisitCoverage(int Version,int Proposed,int Reached,int Applied,int Withheld,
    int Inquiries,int Observations,int Reports);

internal sealed partial class AgencyPlaytest
{
    // Use the ordinary continuation and turn checks on the original role.
    // A branch or a different viewpoint cannot fill a gap in the route.
    internal static Reading? FollowTo(BookEdition book,Reading state,Scene target,CancellationToken token)
    {
        var seen=new HashSet<string>(StringComparer.Ordinal);
        for (int step=0;step<=ApproachLimit(book);step++)
        {
            token.ThrowIfCancellationRequested();
            var scene=book.FindScene(state.SceneId)!;
            if (scene.Ending || !SameRoute(scene,target) || scene.Chapter>target.Chapter ||
                !seen.Add(scene.Id)) break;
            if (scene.Id==target.Id) return state;
            if (step==ApproachLimit(book) || Forward(book,scene,StoryEngine.Available(book,state),null,target.Id) is not {} action ||
                Play(book,state,action) is not {} next) break;
            state=next;
        }
        return null;
    }
}

internal sealed partial class InitiativePlaytest
{
    private enum Tactic { Withhold, Ask, Observe, Report }
    private sealed class Revisit(StoryEventRule earlier,StoryEventRule[] options)
    {
        internal StoryEventRule Earlier { get; }=earlier;
        internal string Destination { get; }=options[0].SiteSceneId;
        internal Dictionary<string,StoryEventRule> Options { get; }=options.ToDictionary(r=>r.Id);
        internal bool Tried,Reached;
        internal HashSet<Tactic> Applied { get; }=[];
    }

    private readonly Revisit[] revisits;
    private readonly ILookup<string,Revisit> revisitSites;

    private static Revisit[] RevisitPlans(BookEdition book)
    {
        if (book.FormatVersion<BookEdition.ResumptionFormat) return [];
        var rules=book.EventRules.ToDictionary(r=>r.Id);
        return book.EventRules.Where(r=>r.Initiative?.Resumption!=null)
            .GroupBy(r=>(r.PlanId,Single:r.PlanId==null ? r.Id : null))
            .Select(g=>new Revisit(rules[g.First().Initiative!.Resumption!.EarlierRuleId],g.ToArray())).ToArray();
    }

    private GoalRevisitCoverage? Coverage()
    {
        if (revisits.Length==0) return null;
        int Count(Tactic tactic) => revisits.Count(r=>r.Applied.Contains(tactic));
        return new(1,revisits.Length,revisits.Count(r=>r.Reached),revisits.Count(r=>r.Applied.Count>0),
            Count(Tactic.Withhold),Count(Tactic.Ask),Count(Tactic.Observe),Count(Tactic.Report));
    }

    // A focused authoring preflight can start from approved scenario openings.
    // The full edition report instead reuses its own principal visits.
    internal static GoalRevisitCoverage? RehearseRevisits(StoryPackage package,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var run=new InitiativePlaytest(package.Book);
        var probe=new AgencyPlaytest(package);
        foreach (var group in run.revisitSites)
        {
            var site=package.Book.FindScene(group.Key)!;
            foreach (var visit in probe.HistoryVisits(site,token))
            {
                run.ProbeRevisits(visit,site,token);
                if (group.All(r=>r.Tried)) break;
            }
        }
        return run.Coverage();
    }

    private void ProbeRevisits(Reading state,Scene scene,CancellationToken token)
    {
        foreach (var plan in revisitSites[scene.Id])
        {
            if (plan.Tried) continue;
            token.ThrowIfCancellationRequested();
            var first=state.Events.FindIndex(e=>e.RuleId==plan.Earlier.Id && e.Outcome==EventOutcome.Pending &&
                e.CauseRevision==state.Revision && e.CauseMinute==state.Minute);
            if (first<0) continue;
            plan.Tried=true;
            var target=book.FindScene(plan.Destination)!;
            var waiting=EditionPlaytest.Restore(state);

            // Walk once just after the question, then after each actual
            // retry (at most one alternate contact and one inspection).
            var current=first;
            for (int step=0;step<3;step++)
            {
                token.ThrowIfCancellationRequested();
                var due=waiting.Events[current].DueMinute;
                waiting=EditionPlaytest.Restore(Advance(waiting,due,token));
                if (waiting.SceneId!=scene.Id || waiting.Minute!=due ||
                    waiting.Events[current].Outcome!=EventOutcome.Applied) break;
                if (AgencyPlaytest.FollowTo(book,waiting,target,token) is {} arrival)
                    ProbeArrival(plan,EditionPlaytest.Restore(arrival),first,token);
                var retry=waiting.Events.FindIndex(e=>e.ParentOccurrence==current &&
                    e.Outcome==EventOutcome.Pending && e.DueMinute>waiting.Minute &&
                    book.EventRules.Any(r=>r.Id==e.RuleId && r.ActorId==plan.Earlier.ActorId &&
                        r.SiteSceneId==scene.Id && r.Initiative?.Inquiry?.Topic==plan.Earlier.Topic));
                if (retry<0) break;
                current=retry;
            }
        }
    }

    private void ProbeArrival(Revisit plan,Reading arrival,int first,CancellationToken token)
    {
        var index=arrival.Events.FindIndex(e=>e.Outcome==EventOutcome.Pending && e.ParentOccurrence==first &&
            e.CauseRevision==arrival.Revision && e.CauseMinute==arrival.Minute &&
            plan.Options.ContainsKey(e.InitialRule ?? e.RuleId));
        if (index<0 || !HasConversation(plan,arrival,first,arrival.Events[index])) return;
        plan.Reached=true;
        var pending=arrival.Events[index];
        var after=EditionPlaytest.Restore(Advance(arrival,pending.DueMinute,token));
        if (after.SceneId!=plan.Destination || after.Minute!=pending.DueMinute ||
            after.Events[index] is not { Outcome:EventOutcome.Applied } done ||
            done.CauseRevision!=arrival.Revision || done.CauseMinute!=arrival.Minute ||
            done.ResolvedMinute!=after.Minute || done.ResolvedRevision!=after.Revision ||
            done.ConsultationIndex!=pending.ConsultationIndex || !HasConversation(plan,after,first,done) ||
            !plan.Options.TryGetValue(done.RuleId,out var option)) return;

        // A tentative choice can change at the deadline. Count only the
        // executed rule, with the corresponding saved evidence.
        var actor=option.ActorId;
        bool Local(SocialChange change) => change.ActorId==actor && change.Key==option.Topic &&
            change.SceneId==plan.Destination && change.Revision==after.Revision && change.Minute==after.Minute;
        var initiative=option.Initiative!;
        if (initiative.Inquiry is { SourceId:{} contact })
        {
            if (after.SocialHistory.Any(s=>Local(s) && s.Kind=="consultation" && s.SubjectId==contact &&
                s.Response is "answered" or "unanswered")) plan.Applied.Add(Tactic.Ask);
        }
        else if (initiative.Inquiry is {} inspection)
        {
            if (after.CharacterMemories.Any(m=>m.CharacterId==actor && m.SubjectId==actor && m.Topic==option.Topic &&
                m.Kind=="account-observed" && m.SceneId==plan.Destination && m.ObservedAt==after.Minute &&
                m.Revision==after.Revision && m.Item==inspection.Observation)) plan.Applied.Add(Tactic.Observe);
        }
        else if (initiative.Relay is {} relay)
        {
            if (after.SocialHistory.Any(s=>Local(s) && s.Kind=="relay" && s.SubjectId==relay.ToId &&
                s.EvidenceSource!=null && after.CharacterMemories.Any(m=>m.SceneId==plan.Destination &&
                    m.Revision==s.Revision && m.ReceivedAt==s.Minute && m.CharacterId==relay.ToId &&
                    m.ReportedBy==actor && m.Topic==s.Key && m.EvidenceSource==s.EvidenceSource &&
                    m.Kind is "account-heard" or "account-correction" && !m.Confidential)))
                plan.Applied.Add(Tactic.Report);
        }
        else if (!after.SocialHistory.Any(s=>Local(s) && s.Kind is "consultation" or "relay"))
            plan.Applied.Add(Tactic.Withhold);
    }

    private static bool HasConversation(Revisit plan,Reading state,int first,StoryOccurrence resumed)
    {
        if (resumed.ParentOccurrence!=first || first>=state.Events.Count ||
            state.Events[first] is not { Outcome:EventOutcome.Applied,ResolvedRevision:{} revision,ResolvedMinute:{} minute } e ||
            e.RuleId!=plan.Earlier.Id || revision>=resumed.CauseRevision || minute>resumed.CauseMinute ||
            resumed.ConsultationIndex is not int id || id<0 || id>=state.SocialHistory.Count) return false;
        var receipt=state.SocialHistory[id];
        return receipt.Kind=="consultation" && receipt.SceneId==plan.Earlier.SiteSceneId &&
            receipt.ActorId==plan.Earlier.ActorId && receipt.SubjectId==plan.Earlier.Initiative!.Inquiry!.SourceId &&
            receipt.Key==plan.Earlier.Topic && receipt.Revision==revision && receipt.Minute==minute &&
            receipt.Response is "answered" or "unanswered";
    }
}
