namespace Numa.Core;

// Private, reconstructed progress. Started and Updated cite confirmed turns.
// Progress counts witnessed steps rather than predicting a percent complete.
public sealed record PersonalProject(string Goal,string Status,string Strategy,int Started,int Updated,
    int Progress,int? Deadline,string? Relationship)
{
    public bool UnderPressure(int minute) => Status is "active" or "blocked" or "adapting" &&
        Deadline is int due && due-(long)minute is >=0 and <=15;
}

public static partial class ProfileTimeline
{
    public static IReadOnlyList<PersonalProject> Projects(BookEdition book,Reading state,string actor,string? other=null) =>
        CanConsider(book,state,actor,other,out var here)
            ? ProjectHistory(book,state,here,actor,other,Intentions(book,state,actor,other)) : [];

    private static PersonalProject[] ProjectHistory(BookEdition book,Reading state,Scene here,string actor,string? other,
        IReadOnlyList<ProfileIntention> plans)
    {
        if (state.Revision==0 || ReaderIntentions.Freedom(state)!=NarrativeFreedom.Free ||
            !AuthorialIntegrity.CanInitiate(book,here,actor) ||
            other!=null && AuthorialIntegrity.CharacterProtected(book,other)) return [];
        var result=new List<PersonalProject>();
        if (state.SocialHistory.Count!=0 && Review(book,state,actor,other) is { } review)
            result.AddRange(review.ProjectCommitments(actor,other));
        if (state.SocialHistory.Count!=0)
            result.AddRange(CommunicationProjects(book,state,here,actor,other));
        if (state.Events.Count!=0)
        {
            bool Confirmed(StoryOccurrence e)
            {
                if (!ConfirmedActivity(book,state,here,actor,other,e)) return false;
                var rule=book.EventsById[e.RuleId];
                return rule.ActorId==actor || rule.Strategy?.DelegateTo==actor;
            }
            var events=state.Events.TakeLast(512).Where(Confirmed)
                .OrderBy(e=>e.ResolvedRevision).ThenBy(e=>e.ResolvedMinute).ThenBy(e=>e.ResolutionOrder).ToArray();
            if (events.Length>0)
            {
                result.AddRange(RoutineProjects(book,state,actor,events,plans));
                result.AddRange(StrategyProjects(book,state,actor,other,events));
            }
        }
        return result.OrderByDescending(p=>p.UnderPressure(state.Minute))
            .ThenByDescending(p=>p.Status is "blocked" or "adapting" or "active")
            .ThenByDescending(p=>p.Updated).ThenBy(p=>p.Goal,StringComparer.Ordinal).Take(8).ToArray();
    }

    private static IEnumerable<PersonalProject> RoutineProjects(BookEdition book,Reading state,string actor,
        StoryOccurrence[] events,IReadOnlyList<ProfileIntention> plans)
    {
        var ledger=state.SituationHistory.TakeLast(512).Where(s=>s.Cause==SituationCause.Event && !s.Observation &&
            s.KnownTo.Contains(actor)).Select(s=>(s.SourceId,s.SceneId,s.SituationId,s.Revision,s.Minute)).ToHashSet();
        foreach (var group in events.GroupBy(e=>e.RuleId))
        {
            var rule=book.EventsById[group.Key];
            if (rule.ActorId!=actor || rule.Routine==null || rule.Recurrence is not { } cycle ||
                rule.SituationChanges is not [var charge]) continue;
            var attempts=group.Where(e=>e.Outcome==EventOutcome.Applied &&
                ledger.Contains((rule.Id,rule.SiteSceneId,charge.SituationId,e.ResolvedRevision!.Value,e.DueMinute)) ||
                e is { Outcome:EventOutcome.Cancelled, NoticedMissingTool:true } && rule.Routine.ToolId!=null)
                .DistinctBy(e=>e.DueMinute).ToArray();
            if (attempts.Length==0) continue;
            var latest=attempts[^1];
            var first=attempts[0].ResolvedRevision!.Value;
            var last=latest.ResolvedRevision!.Value;
            int done=attempts.Count(e=>e.Outcome==EventOutcome.Applied);
            bool missed=latest.NoticedMissingTool;
            var help=missed ? plans.FirstOrDefault(p=>p.Kind=="recover-tool" && p.Status=="fulfilled" &&
                p.OriginRevision>=first && p.OriginRevision<=last) : null;
            // A request for help changes the strategy, not the custody of the
            // tool. Only a later, separately recorded shift increments progress.
            if (help!=null && DeliveredInitiatives(state,actor).TryGetValue((help.TargetId,help.OriginRevision),out var speech))
                last=Math.Max(last,speech.Revision);
            int? deadline=state.Events.TakeLast(512).FirstOrDefault(e=>e.RuleId==rule.Id &&
                e.Outcome==EventOutcome.Pending && e.CauseRevision<=state.Revision && e.DueMinute>state.Minute &&
                e.DueMinute==(long)latest.DueMinute+cycle.EveryMinutes)?.DueMinute;
            string status=done>=cycle.Occurrences ? "completed" : attempts.Length>=cycle.Occurrences ? "failed" :
                missed ? help==null ? "blocked" : "adapting" : done<attempts.Length ? "adapting" : "active";
            string method=status switch
            {
                "completed"=>"finish scheduled work", "failed"=>"stop after missed work",
                "blocked"=>"recover equipment", "adapting" when missed=>"seek help",
                "adapting"=>"resume work", _=>"follow schedule"
            };
            yield return new("maintain routine",status,method,first,last,done,deadline,help==null ? null : "cooperation");
        }
    }

    private static IEnumerable<PersonalProject> StrategyProjects(BookEdition book,Reading state,string actor,string? other,
        StoryOccurrence[] events)
    {
        var applied=events.Where(e=>e.Outcome==EventOutcome.Applied)
            .Select(e=>(e.RuleId,e.ResolvedRevision!.Value,e.ResolvedMinute!.Value)).ToHashSet();
        var changes=state.SocialHistory.TakeLast(512).Where(c=>c is { Kind:"strategy", Strategy:not null } &&
            c.ActorId==actor && applied.Contains((c.Strategy.RuleId,c.Revision,c.Minute)));
        foreach (var group in changes.GroupBy(c=>c.Key))
        {
            int started=0, updated=0, count=0, spent=0;
            string stage="start", method="continue the plan";
            string? relationship=null;
            foreach (var c in group)
            {
                var progress=c.Strategy!;
                var rule=book.EventsById[progress.RuleId];
                if (rule.Strategy is not { } step || step.Key!=c.Key || rule.SiteSceneId!=c.SceneId) continue;
                var recruited=step.DelegateTo==actor && progress.Stage=="recruited" && c.SubjectId==rule.ActorId;
                if (recruited ? count!=0 || progress.Spent!=0 :
                    rule.ActorId!=actor || step.From!=stage || progress.Spent!=spent+step.Cost ||
                    (progress.Stage!=step.To && !(progress.Stage=="abandoned" && progress.Spent>=step.Budget))) continue;
                if (started==0) started=c.Revision;
                updated=c.Revision;
                count++;
                spent=progress.Spent;
                stage=progress.Stage;
                if (recruited || step.DelegateTo!=null) relationship="cooperation";
                else if (rule.Initiative?.Alignment is { } side)
                    relationship=other==side.BackId ? "cooperation" : other==null || other==side.RivalId ? "competition" : null;
                method=stage switch
                {
                    "finished"=>"finish the plan", "abandoned"=>"stop at the cost limit",
                    "recruited"=>"take on delegated work", _ when step.DelegateTo!=null=>"share the work",
                    _ when rule.Initiative?.Inquiry!=null=>"seek information",
                    _ when step.Cost>0=>"revise after a setback", _=>"continue the plan"
                };
            }
            if (count==0) continue;
            var status=stage=="finished" ? "completed" : stage=="abandoned" ? "failed" :
                count>1 || spent>0 || relationship=="cooperation" ? "adapting" : "active";
            yield return new("pursue a plan",status,method,started,updated,count,null,relationship);
        }
    }

    private sealed partial class SocialReview
    {
        // Only a delivered acceptance starts a project. Omit private contract
        // terms, and follow only later receipts addressed to this participant.
        internal IEnumerable<PersonalProject> ProjectCommitments(string actor,string? other)
        {
            var known=changes.Where(c=>c is { Kind:"agreement", Promise:{ MessageId:null } duty } &&
                c.Response==duty.Status && c.ActorId==duty.Debtor && c.SubjectId==duty.Creditor &&
                duty.Audience.Contains(actor) && (actor==duty.Debtor || actor==duty.Creditor) &&
                (other==null || (actor==duty.Debtor ? duty.Creditor : duty.Debtor)==other));
            foreach (var pair in known.GroupBy(c=>(c.Promise!.Origin,c.ActorId,c.SubjectId)).TakeLast(24))
            {
                var first=pair.FirstOrDefault(c=>c.Response=="accepted" && c.Promise!.Audience.Contains(c.ActorId) &&
                    c.Promise.Audience.Contains(c.SubjectId) && At(c.Revision,c.SceneId) is { } source &&
                    AuthorialIntegrity.CanInitiate(book,source,actor) && Recognized(source,c.ActorId,c.SubjectId,c.Revision) &&
                    direct.Any(d=>d.Revision==c.Revision && (d.From==c.ActorId && d.To==c.SubjectId ||
                        d.From==c.SubjectId && d.To==c.ActorId)));
                if (first==null || AuthorialIntegrity.CharacterProtected(book,first.ActorId) ||
                    AuthorialIntegrity.CharacterProtected(book,first.SubjectId)) continue;
                var steps=pair.Where(c=>c.Revision>=first.Revision && c.Promise!.Terms==first.Promise!.Terms &&
                    At(c.Revision,c.SceneId) is { } source && Recognized(source,c.ActorId,c.SubjectId,c.Revision) &&
                    AuthorialIntegrity.CanInitiate(book,source,actor)).ToArray();
                if (steps.Length==0) continue;
                var current=steps[^1];
                var duty=current.Promise!;
                bool mine=actor==duty.Debtor;
                var status=ReadingReview.PublicStatus(state,actor,duty) switch
                {
                    "fulfilled"=>"completed", "broken" or "prevented" or "forgotten"=>"failed",
                    "expired" or "overdue"=>"expired", "claimed"=>"adapting", "disputed" or "unverified"=>"blocked",
                    "accepted"=>duty.Deadline<state.Minute ? "expired" : "active", _=>null
                };
                if (status==null) continue;
                string method=status switch
                {
                    "completed"=>"acknowledge completion", "failed" or "expired"=>"reconsider the commitment",
                    "blocked" or "adapting"=>"seek confirmation", _=>mine ? "fulfil the undertaking" : "await the result"
                };
                yield return new(mine ? "honour commitment" : "await commitment",status,method,
                    first.Revision,current.Revision,steps.Length,duty.Deadline,"cooperation");
            }
        }
    }
}
