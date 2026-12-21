namespace Numa.Core;

public static partial class Cooperation
{
    private static bool Open(TeamState role) => role.Status is "accepted" or "offered" or "countered";

    private static bool Closed(Reading state,TeamState role) => role.Deadline <= state.Minute ||
        role.UntilFact != null && state.Facts.Contains(role.UntilFact);

    private static int? Deadline(Reading state,int? delay) => delay is int duration
        ? (int)Math.Min(int.MaxValue,state.Minute+(long)duration) : null;

    private static IEnumerable<(string Actor,TeamState Role)> Roles(Reading state) =>
        state.SocialHistory.AsEnumerable().Reverse().Where(c=>c.Revision<=state.Revision && c.Minute<=state.Minute && c.Team!=null)
            .Select(c=>(Actor:c.ActorId,Role:c.Team!)).DistinctBy(c=>(c.Actor,c.Role.Project,c.Role.Role));

    // Withdrawal ends the outstanding work in each participant's account.
    // One of them may have already finished out of the other's sight.
    internal static Reading Withdraw(Reading state,string sceneId,string speaker,int? agreementId,TeamState? selected=null)
    {
        var changes=Roles(state).Where(pair=>Open(pair.Role) && (agreementId is int origin
                ? pair.Role.AgreementId==origin
                : selected!=null && pair.Role.Project==selected.Project && pair.Role.Role==selected.Role))
            .Select(pair=>new SocialChange(state.Revision,sceneId,pair.Role.Project,pair.Actor,
                pair.Actor==pair.Role.Worker ? pair.Role.Partner : pair.Role.Worker,"team")
            {
                Minute=state.Minute, Team=pair.Role with { Status="withdrawn", ProposedBy=speaker }
            }).ToArray();
        return changes.Length==0 ? state : state with {SocialHistory=[..state.SocialHistory,..changes]};
    }

    internal static Reading EventResult(Scene site,Reading state,StoryEventRule rule,Func<string,bool> witnessed)
    {
        foreach (var (worker,role) in Roles(state))
        {
            if (worker!=rule.ActorId || worker!=role.Worker || role.Status!="accepted" ||
                role.ResultFact==null || !rule.Add.Contains(role.ResultFact) || state.Minute>role.Deadline ||
                state.Minute<role.AvailableFrom) continue;
            state=Apply(site,state,new(role.Project,role.Role,"contribute",rule.Intention),
                worker:worker,witness:witnessed(role.Partner));
        }
        return state;
    }

    private static Reading Expire(Scene scene,Reading state)
    {
        // Both participants know the agreed window. A deadline expiring
        // does not establish a deliberate refusal or an unseen failure.
        var changes=Roles(state).Where(pair=>Open(pair.Role) && Closed(state,pair.Role))
            .Select(pair=>new SocialChange(state.Revision,scene.Id,pair.Role.Project,pair.Actor,
                pair.Actor==pair.Role.Worker ? pair.Role.Partner : pair.Role.Worker,"team")
            {
                Minute=Math.Min(state.Minute,pair.Role.Deadline ?? state.Minute),
                Team=pair.Role with { Status="expired" }
            }).ToArray();
        if (changes.Length==0) return state;
        foreach (var entry in changes.Where(c=>c.Team!.AgreementId!=null && c.ActorId==c.Team.Worker))
            state=Negotiations.CloseRole(state,scene.Id,entry.Team!.AgreementId!.Value);
        return state with {SocialHistory=[..state.SocialHistory,..changes]};
    }
}
