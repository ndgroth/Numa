namespace Numa.Core;

public static partial class Negotiations
{
    // Judge what the other participant could verify. Inability carries
    // no blame. A known lie costs more than a reported lapse of memory.
    internal static SocialAttitude Judgment(SocialAttitude before,string status) => status switch
    {
        "fulfilled" => SocialDynamics.Adjust(before,trust:1,resentment:-1),
        "forgotten" => SocialDynamics.Adjust(before,trust:-1,resentment:1),
        "refused" => SocialDynamics.Adjust(before,trust:-2,resentment:2),
        "delegated" => SocialDynamics.Adjust(before,reputation:-1),
        "false-claim" => SocialDynamics.Adjust(before,trust:-2,suspicion:2,resentment:2),
        _ => before
    };

    internal static bool Willing(Reading state,string viewer,string party) =>
        SocialDynamics.Attitude(state,viewer,party).Willingness >= -2;

    // A creditor may know that a deadline passed without knowing whether
    // the work was done. Use the same evidence as their public account.
    internal static bool HasKnownBreach(Reading state, string creditor, string debtor) =>
        Latest(state, creditor).Any(duty => duty.Creditor == creditor && duty.Debtor == debtor &&
            (duty.Status is "broken" or "forgotten" or "refused" or "contradicted" or "false-claim" ||
             duty.Status == "overdue" && ReadingReview.PublicStatus(state, creditor, duty) == "overdue"));

    // Infer only one unambiguous tangible result. A job involving several
    // independent outcomes requires a specific, authored role binding.
    private static string? ResultFor(BookEdition book,Scene scene,string debtor,string terms)
    {
        if (scene.ViewpointId!=debtor || scene.ReplyReturn != null) return null;
        var actions=scene.Actions.Concat(book.Rules.Where(r=>r.AppliesTo(scene)).Select(r=>r.Action));
        var named=actions.Where(a=>a.Aliases.Append(a.Label).Any(s=>
            StoryEngine.MatchText(s)==StoryEngine.MatchText(terms))).Take(2).ToArray();
        return named is [var action] && action.Add is [var id] &&
            book.FactsById.TryGetValue(id,out var fact) && fact.Kind is "event" or "condition" ? id : null;
    }

    internal static Reading BindRole(Reading state,Scene scene,TeamOperation role)
    {
        var worker=scene.ViewpointId;
        var duty=Latest(state).FirstOrDefault(p=>p.Debtor==worker && p.Creditor==role.PartnerId &&
            p.Status=="accepted" && StoryEngine.MatchText(p.Terms)==StoryEngine.MatchText(role.Task));
        if (duty==null || Cooperation.Latest(state,worker,role.Project,role.Role) is not { } assignment) return state;
        int? deadline=assignment.Deadline;
        if (deadline==null || duty.Deadline<deadline) deadline=duty.Deadline;
        return Record(state,scene.Id,duty with { ResultFact=assignment.ResultFact ?? duty.ResultFact, Deadline=deadline });
    }

    internal static Reading CloseRole(Reading state,string sceneId,int origin)
    {
        var duty=Latest(state).FirstOrDefault(p=>p.Origin==origin);
        return duty!=null && Open(duty) ? Record(state,sceneId,duty with { Status="expired" }) : state;
    }

    internal static Reading ReleaseRole(Reading state,string sceneId,string speaker,int origin)
    {
        var duty=Latest(state,speaker).FirstOrDefault(p=>p.Origin==origin);
        if (duty is not { Status:"accepted" or "claimed" or "disputed" }) return state;
        // A release can end the creditor's expectation without changing the
        // debtor's private record of a result the creditor hasn't seen.
        var shared=Latest(state).First(p=>p.Origin==origin)==duty;
        return Record(state,sceneId,duty with { Status="released", Audience=shared ? duty.Audience : [speaker] });
    }

    private static Reading Judge(Reading state,string sceneId,Agreement duty,string status,bool disclosed)
    {
        var outcome=duty with { Status=status, Audience=disclosed ? duty.Audience : [duty.Debtor] };
        var result=Record(state,sceneId,outcome);
        if (!disclosed) return result;
        var before=SocialDynamics.Attitude(result,duty.Creditor,duty.Debtor);
        var after=Judgment(before,status);
        if (after==before) return result;
        var verdict=new SocialChange(state.Revision,sceneId,result.SocialHistory[^1].Key,duty.Creditor,duty.Debtor,"reaction")
            { Minute=state.Minute,Response=status,Attitude=after };
        return result with { SocialHistory=[..result.SocialHistory,verdict] };
    }

    private static Reading? ResolvedDuty(BookEdition book,Scene scene,Reading state,Agreement duty,Turn turn,bool witnessed)
    {
        if (turn.ActionId is "reader:instruction" or "reader-detour" or "speak-to-character") return null;
        var id=ActionTiming.SelectedActionId(turn);
        var action=scene.Actions.Find(a=>a.Id==id) ?? book.Rules.Find(r=>r.Action.Id==id && r.AppliesTo(scene))?.Action;
        if (action==null) return null;
        var team=action.Team;
        var role=team==null ? null : Cooperation.Latest(state,duty.Debtor,team.Project,team.Role);
        var linked=role is { Status:"accepted" } && role.Worker==duty.Debtor && role.Partner==duty.Creditor &&
            role.AgreementId==duty.Origin;
        bool outcome=duty.ResultFact is { } result ? action.Add.Contains(result) :
            StoryEngine.MatchText(turn.Label)==StoryEngine.MatchText(duty.Terms) || linked && team?.Kind=="contribute";
        if (ActionTiming.WasInterrupted(turn) || turn.Attempt?.Result is "failure" or "partial")
            return outcome ? Judge(state,scene.Id,duty,"prevented",witnessed) : null;
        if (linked && team?.Kind is "prevented" or "forgot" or "refuse" or "delegate" or "withdraw")
        {
            string status=team.Kind switch
            {
                "forgot"=>"forgotten", "refuse"=>"refused", "delegate"=>"delegated", "withdraw"=>"released", _=>"prevented"
            };
            // Admissions and delegation require a conversation at eligibility.
            var next=Judge(state,scene.Id,duty,status,witnessed || team.Kind!="prevented");
            if (team.DelegateId is not { } person) return next;
            return Record(next,scene.Id,duty with { Origin=next.SocialHistory.Count+1, Created=state.Revision,
                MessageId=null, Proposer=duty.Debtor, Debtor=person, DelegatedBy=duty.Debtor,
                Status="accepted", Audience=[person,duty.Creditor] });
        }
        return outcome && (duty.ResultFact==null || state.Facts.Contains(duty.ResultFact))
            ? Judge(state,scene.Id,duty,"fulfilled",witnessed) : null;
    }

    internal static Reading EventResult(BookEdition book,Scene site,Reading state,StoryEventRule rule,int minute,
        string? traveller=null)
    {
        if (state.SocialHistory.Count==0) return state;
        var result=state with { Minute=minute };
        bool Observed(string observer) => observer != traveller &&
            (rule.Witnesses.Contains(observer) || observer==site.ViewpointId &&
                rule.Discoveries.Any(d=>d.SceneId==site.Id)) &&
            EventConsequences.Witnessed(book,site,result,observer);
        foreach (var duty in Latest(result).Where(p=>p.Debtor==rule.ActorId &&
            p.Status is "accepted" or "claimed" or "disputed" && !(p.Deadline<minute) &&
            p.ResultFact!=null && rule.Add.Contains(p.ResultFact)))
        {
            bool witnessed=duty.Audience.Contains(duty.Creditor) && Observed(duty.Creditor);
            result=Judge(result,site.Id,duty,"fulfilled",witnessed);
        }
        result=Cooperation.EventResult(site,result,rule,Observed);
        return result with { Minute=state.Minute };
    }
}
