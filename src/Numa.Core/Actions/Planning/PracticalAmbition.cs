using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed partial record Initiative
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PracticalAmbition? Ambition { get; init; }
}

// The private reasons for acting belong to the authoring draft. A published
// rule identifies only the alternatives, the local opportunity and the
// reader actions whose provenance the engine must check.
public sealed record PracticalAmbition(string Competition,string RivalId,string Method,
    StoryTrigger Encourage,StoryTrigger? Followup=null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviousCompetition { get; init; }
}

internal sealed partial class AmbitionIndex
{
    private sealed record Party(string InitialId,StoryEventRule Claim,StoryAction Signal,StoryAction Followup)
    {
        internal PracticalAmbition Aim => Claim.Initiative!.Ambition!;
        internal string Actor => Claim.ActorId;
    }

    private sealed record Side(Party Own,Party Rival);
    private readonly Dictionary<string,Side> plans=new(StringComparer.Ordinal);
    private readonly Dictionary<StoryTrigger,Side> actions=[];

    internal static AmbitionIndex? Validate(BookEdition book,IReadOnlyDictionary<string,Scene> scenes)
    {
        var rules=book.EventRules.Where(r=>r.Initiative?.Ambition!=null).ToArray();
        if (rules.Length==0 && !book.EventRules.Any(r=>r.Initiative?.Relay?.Circle!=null)) return null;
        if (book.FormatVersion<BookEdition.AmbitionFormat || rules.Any(r=>r.PlanId==null ||
            r.Initiative!.Ambition!.Competition is not {Length:>0 and <=100} id ||
            string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl)))
            throw new BookValidationException("A practical ambition requires a format 41 decision.");
        var result=new AmbitionIndex();
        var opportunities=new HashSet<(string,string)>();
        foreach (var group in rules.GroupBy(r=>r.Initiative!.Ambition!.Competition))
        {
            var parties=group.GroupBy(r=>r.PlanId!).Select(p=>ValidateParty(book,scenes,p))
                .OrderBy(p=>p.Claim.Delay).ToArray();
            if (parties is not [var first,var second] || first.Actor==second.Actor ||
                first.Aim.RivalId!=second.Actor || second.Aim.RivalId!=first.Actor ||
                first.Claim.SiteSceneId!=second.Claim.SiteSceneId || first.Claim.Topic!=second.Claim.Topic ||
                first.Aim.Followup!.SceneId!=second.Aim.Followup!.SceneId ||
                second.Claim.Delay!=first.Claim.Delay+1 || first.Signal.WitnessSummary==second.Signal.WitnessSummary ||
                first.Signal.Add[0]!=second.Signal.Add[0] || first.Followup.Add[0]!=second.Followup.Add[0] ||
                first.Signal.Add[0]==first.Followup.Add[0] ||
                first.Followup.Passage==second.Followup.Passage ||
                first.Claim.Discoveries.Last().Text==second.Claim.Discoveries.Last().Text ||
                !opportunities.Add((first.Claim.SiteSceneId,StoryEngine.MatchText(first.Claim.Topic!))))
                throw new BookValidationException("A resource needs two different competitors at the same encounter.");
            Register(first,second);
            Register(second,first);
        }
        var actors=result.plans.Values.ToDictionary(s=>(s.Own.Aim.Competition,s.Own.Actor));
        result.LinkExperiences(book,scenes,actors);
        result.LinkCircles(book,scenes,actors);
        return result;

        void Register(Party actor,Party other)
        {
            var side=new Side(actor,other);
            if (!result.plans.TryAdd(actor.Claim.PlanId!,side) ||
                !result.actions.TryAdd(actor.Aim.Encourage,side) ||
                !result.actions.TryAdd(actor.Aim.Followup!,side))
                throw new BookValidationException("Each practical goal needs its own plan and reader actions.");
        }
    }

    private static Party ValidateParty(BookEdition book,IReadOnlyDictionary<string,Scene> scenes,
        IGrouping<string,StoryEventRule> plan)
    {
        var site=scenes[plan.First().SiteSceneId];
        var first=plan.First();
        var aim=first.Initiative!.Ambition!;
        var methods=plan.ToLookup(r=>r.Initiative!.Ambition!.Method);
        if (plan.Count()!=3 || book.Plans[plan.Key].Count()!=3 ||
            methods["claim"].ToArray() is not [var claim] || methods["help"].Count()!=1 ||
            methods["withdraw"].Count()!=1 ||
            !PlainSite(site) || first.ActorId==site.ViewpointId || aim.RivalId==first.ActorId ||
            !site.People.Any(p=>p.Id==first.ActorId) || !site.People.Any(p=>p.Id==aim.RivalId) ||
            first.Topic is not {Length:>0} || string.IsNullOrWhiteSpace(first.Topic) ||
            first.Delay is <1 or >61 || !first.Permanent || first.OnEntry is not [var at] || at!=site.Id ||
            aim.Encourage==null || aim.Encourage.SceneId!=site.Id ||
            claim.Initiative!.Ambition!.Followup is not {} next ||
            !scenes.TryGetValue(next.SceneId,out var later) || !PlainSite(later) ||
            later.ViewpointId!=site.ViewpointId || later.Chapter<=site.Chapter ||
            !SamePlace(site,later) ||
            !site.Passage.Contains(first.Topic,StringComparison.OrdinalIgnoreCase) ||
            !later.Passage.Contains(first.Topic,StringComparison.OrdinalIgnoreCase) ||
            !site.Actions.Any(a=>a.To!=null) || !later.Actions.Any(a=>a.To!=null) ||
            site.Actions.Find(a=>a.Id==aim.Encourage.ActionId) is not {} signal ||
            later.Actions.Find(a=>a.Id==next.ActionId) is not {} follow ||
            !PlainMove(signal) || signal.WitnessSummary!=signal.Passage || signal.Audible ||
            !PlainMove(follow) || follow.WitnessSummary!=null ||
            !PrivateFlag(signal) || !PrivateFlag(follow) ||
            plan.Any(rule=>!PlainRule(rule) || rule.Topic!=first.Topic ||
                rule.Initiative!.Ambition!.RivalId!=aim.RivalId ||
                rule.Initiative.Ambition.Encourage!=aim.Encourage ||
                rule.Initiative.Ambition.Competition!=aim.Competition ||
                rule.Initiative.Ambition.PreviousCompetition!=aim.PreviousCompetition ||
                rule.Witnesses is not [var witness] || witness!=aim.RivalId ||
                rule.Discoveries.Count!=(rule==claim ? 2 : 1) ||
                rule!=claim && rule.Initiative.Ambition.Followup!=null ||
                rule.Discoveries[0].SceneId!=site.Id ||
                rule.Discoveries.Any(d=>d.Sense!="sight" || d.Requires is {Count:>0} || d.Interrupt) ||
                book.EventChildren[rule.Id].Any()) || claim.Discoveries[1].SceneId!=later.Id)
            throw new BookValidationException($"'{plan.Key}' requires a local ambition with an independent, observable outcome.");
        return new(first.Id,claim,signal,follow);

        bool PrivateFlag(StoryAction action) => book.Facts.Any(f=>f.Id==action.Add[0] && f.Kind=="event" &&
            !f.ReaderVisible && f.KnownTo is [var actor] && actor==site.ViewpointId);
    }

    private static bool PlainSite(Scene site) => !site.Ending && site.HistoryScope==null &&
        site.ReplyReturn==null && site.Interventions.Count==0 && site.ViewpointId!="source-narrator";

    private static bool PlainRule(StoryEventRule rule) =>
        rule.Initiative is { Inquiry:null,Request:null,MessageId:null,ResponseId:null,AfterResult:null,
            Alignment:null,Relay:null,Resumption:null,GraceMinutes:0 } &&
        rule.Trigger==null && rule.AfterEvent==null && rule.Exchange==null && rule.Strategy==null &&
        rule.Fulfils==null && rule.Contest==null && rule.Forecast==null && rule.Preference==null &&
        rule.Practice==null && rule.Reactions==null && rule.Add.Count==0 && rule.Remove.Count==0 &&
        rule.SituationChanges.Count==0 && rule.Witnesses.Count==1;

    private static bool PlainMove(StoryAction action) =>
        action.To==null && action.Minutes==0 && action.Timing==null && action.HistoryReturn==null &&
        action.Add is [var once] && action.Forbids is [var guard] && guard==once &&
        action.Remove.Count==0 && action.Handoff==null && action.Account==null && action.Object==null &&
        action.Message==null && action.Speech.Count==0 && action.Exchange==null && action.Inspection==null &&
        action.Team==null && action.Transfer==null && action.EmotionalEffect==null && action.SituationChanges.Count==0;
}
