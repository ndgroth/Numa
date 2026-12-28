using Numa.Core;

namespace Numa.BookStudio;

// Keep this material separate from the adapted scenes sent for prose review.
// All references here use scene order and one-based choices within a role.
public sealed record PrivateDecision(string Viewpoint,int Order)
{
    public InteriorMoment? Moment { get; init; }
    public int? EarlierOrder { get; init; }
    public int? ActAfterOrder { get; init; }
    public int? ActChoice { get; init; }
    public ExpectationCondition? ActCondition { get; init; }
    public PersonalPlan? Expectation { get; init; }
    public PrivateAttentionPlan? Attention { get; init; }
    public AttentionCondition? ActAttention { get; init; }
    public PrivateAdaptationPlan? Adaptation { get; init; }
    public AdaptationCondition? ActAdaptation { get; init; }
    public IntendedImpression? Purpose { get; init; }
    public SuspectedDiscovery? Suspicion { get; init; }
    public ReactionPlan? Reaction { get; init; }
}

public sealed record IntendedImpression(int Choice,string Cue,string Impression);
public sealed record PrivateAttentionPlan(string Sense,string Linger,string Redirect,IReadOnlyList<AttentionFollowUp> Decisions)
{
    public string? Conceal { get; init; }
    public string? PersonId { get; init; }
    public string? BlockedBy { get; init; }
    public AttentionRecall? Recall { get; init; }
}
public sealed record AttentionRecall(int Order,int Choice,string Cue,string Changed,int? WithinMinutes);
public sealed record AttentionFollowUp(int Choice,AttentionCondition Condition);
public sealed record PriorEncounter(int Order,int Choice,string Cue,string Effect,string Meaning);
public sealed record AdaptationFollowUp(int Choice,AdaptationCondition Condition);
public sealed record PrivateAdaptationPlan(string Routine,int FamiliarAfter,int SensitiveAfter,int? RecoveryMinutes,
    IReadOnlyList<PriorEncounter> Occasions,IReadOnlyList<SelfAssessment> Positions,
    IReadOnlyDictionary<string,string>? Reflections,IReadOnlyList<AdaptationFollowUp> Decisions);
public sealed record ExpectedDecision(int Choice,ExpectationCondition Condition);
public sealed record PersonalPlan(IReadOnlyList<PriorEncounter> Encounters,IReadOnlyList<ExpectedDecision> Decisions)
{
    public IReadOnlyDictionary<string,string>? Reflections { get; init; }
}

public sealed record ReactionPlan(int Choice,string ActorId,string Topic,string Evidence,string Signal,
    string Aim,int Value,string Caution,int Reserve,int Delay,int FollowAfter,string Resource,
    int Budget,int Expense,string Preparation,string Completion,string Defer,int ReturnOrder,
    string Trace,string OtherTrace,int TraceChoice,int OtherChoice)
{
    public int CompletionTrust { get; init; }
    public int DeferralTrust { get; init; }
}

internal sealed class PrivateDecisions
{
    private readonly Dictionary<string,InteriorMoment> moments = [];
    private readonly Dictionary<string,string> actions = [];
    private readonly Dictionary<string,ExpectationCondition> conditions = [];
    private readonly Dictionary<string,AttentionCondition> attention = [];
    private readonly Dictionary<string,AdaptationCondition> adaptation = [];
    private readonly Dictionary<string,string> traces = [];
    private readonly Dictionary<string,string> signals = [];
    internal string? Signal(string action) => signals.GetValueOrDefault(action);
    internal InteriorMoment? At(string scene) => moments.GetValueOrDefault(scene);
    internal string? Act(string action) => actions.GetValueOrDefault(action);
    internal ExpectationCondition? Condition(string action) => conditions.GetValueOrDefault(action);
    internal AttentionCondition? Focus(string action) => attention.GetValueOrDefault(action);
    internal AdaptationCondition? Assessment(string action) => adaptation.GetValueOrDefault(action);
    internal string? Observe(string action) => traces.GetValueOrDefault(action);

    internal PrivateDecisions(StudioDraft draft,BookEdition book,IEnumerable<string> roles)
    {
        if (draft.PrivateDecisions is not {Count:>0} list) return;
        if (list.Count>1024 || list.Any(x=>x==null) || list.DistinctBy(x=>(x.Viewpoint,x.Order)).Count()!=list.Count)
            throw new InvalidDataException("Use one private decision per scene, up to 1024 per book.");
        var playable=roles.ToHashSet(StringComparer.Ordinal);
        var locations=draft.Scenes.GroupBy(s=>s.Viewpoint).SelectMany(g=>g.OrderBy(s=>s.Order)
            .Select((s,index)=>(Scene:s,Id:EditionCompiler.RouteSceneId(s.Viewpoint,index))))
            .ToDictionary(x=>(x.Scene.Viewpoint,x.Scene.Order));
        var resources=new Dictionary<(string,string),SituationDefinition>();
        foreach (var item in list)
        {
            var role=item.Viewpoint;
            (AdaptedScene Scene,string Id) AtOrder(int order) =>
                locations.TryGetValue((role,order),out var found) && playable.Contains(role) &&
                role!=FullBookCompiler.BaselineId && found.Scene.Evidence.Count>0 ? found :
                    throw new InvalidDataException($"Choose a cited character scene on the same route as scene {item.Order}.");
            string Action(int order,int number)
            {
                var (target,key)=AtOrder(order);
                if (number<1 || number>target.Choices.Count)
                    throw new InvalidDataException($"Choose an existing action in scene {order}.");
                return EditionCompiler.RouteChoiceId(key,number);
            }
            var (scene,id)=AtOrder(item.Order);
            if (item.Moment?.EarlierSceneId!=null || item.Moment?.Expectation!=null || item.Moment?.Attention!=null ||
                item.Moment?.Adaptation!=null || (item.Moment?.Kind=="adaptation")!=(item.Adaptation!=null) ||
                item.ActAdaptation!=null && (item.ActChoice==null || item.ActCondition!=null || item.ActAttention!=null) ||
                (item.Moment?.Kind=="attention")!=(item.Attention!=null) ||
                item.ActAttention!=null && (item.ActChoice==null || item.ActCondition!=null) ||
                item.Moment?.Purpose!=null || item.Moment?.Suspicion!=null ||
                (item.Moment?.Kind=="intended")!=(item.Purpose!=null) ||
                (item.Moment?.Kind=="guarded")!=(item.Suspicion!=null) ||
                (item.Moment?.Kind=="weighed")!=(item.Expectation!=null) ||
                item.ActCondition!=null && item.ActChoice==null || item.EarlierOrder is int earlier &&
                (item.Moment==null || earlier>=item.Order) || (item.ActAfterOrder==null)!=(item.ActChoice==null) ||
                item.ActAfterOrder>item.Order)
                throw new InvalidDataException("Connect a private moment to an earlier experience and a real action to this or an earlier moment.");
            void Gate(int choice,string source,ExpectationCondition? condition,AttentionCondition? path=null,
                AdaptationCondition? stance=null)
            {
                var action=Action(item.Order,choice);
                if (!actions.TryAdd(action,source))
                    throw new InvalidDataException("A choice can have only one private condition.");
                if (condition!=null) conditions.Add(action,condition);
                if (path!=null) attention.Add(action,path);
                if (stance!=null) adaptation.Add(action,stance);
            }
            PersonalSignal Bind(PriorEncounter entry)=>new(AtOrder(entry.Order).Id,
                Action(entry.Order,entry.Choice),entry.Cue,entry.Effect,entry.Meaning);
            PersonalAdaptation? arc=null;
            if (item.Adaptation is {} series)
            {
                if (item.EarlierOrder!=null || series.Occasions is not {Count:>=2 and <=8} ||
                    series.Occasions.Any(e=>e==null || e.Order>=item.Order) ||
                    series.Decisions is not {Count:<=6} || series.Decisions.Any(d=>d?.Condition==null))
                    throw new InvalidDataException("Cite two to eight earlier decisions and up to six consequences of a self-assessment.");
                var history=new RoutineHistory(series.Routine,series.FamiliarAfter,series.SensitiveAfter,
                    series.Occasions.Select(Bind).ToArray(),series.RecoveryMinutes);
                arc=new(history,series.Positions) { Reflections=series.Reflections };
                foreach (var response in series.Decisions) Gate(response.Choice,id,null,null,response.Condition);
            }
            PersonalExpectation? expectation=null;
            if (item.Expectation is {} plan)
            {
                if (item.EarlierOrder!=null || plan.Encounters is not { Count:>=2 and <=8 } ||
                    plan.Encounters.Any(e=>e==null || e.Order>=item.Order) ||
                    plan.Decisions is not { Count:<=5 } || plan.Decisions.Any(d=>d?.Condition==null))
                    throw new InvalidDataException("Choose two to eight earlier decisions and up to five distinct responses.");
                expectation=new(plan.Encounters.Select(Bind).ToArray()) { Reflections=plan.Reflections };
                foreach (var response in plan.Decisions) Gate(response.Choice,id,response.Condition);
            }
            SelectiveAttention? focus=null;
            if (item.Attention is {} detail)
            {
                if (item.EarlierOrder!=null || detail.Decisions is not {Count:<=6} ||
                    detail.Decisions.Any(d=>d?.Condition==null) || detail.Recall?.Order>=item.Order)
                    throw new InvalidDataException("Cite an earlier choice and up to six distinct consequences of attention.");
                focus=new(detail.Sense,detail.Linger,detail.Redirect)
                {
                    PersonId=detail.PersonId,BlockedBy=detail.BlockedBy,Conceal=detail.Conceal,
                    Memory=detail.Recall is {} recall ? new(new(AtOrder(recall.Order).Id,Action(recall.Order,recall.Choice)),
                        recall.Cue,recall.Changed,recall.WithinMinutes) : null
                };
                foreach (var response in detail.Decisions) Gate(response.Choice,id,null,response.Condition);
            }
            if (item.Moment is {} moment)
                moments.Add(id,moment with {EarlierSceneId=item.EarlierOrder is int past ? AtOrder(past).Id : null,
                    Purpose=item.Purpose is {} show ? new(Action(item.Order,show.Choice),show.Cue,show.Impression) : null,
                    Suspicion=item.Suspicion,Expectation=expectation,Attention=focus,Adaptation=arc});
            if (item.ActChoice is int selected && item.ActAfterOrder is int from)
                Gate(selected,AtOrder(from).Id,item.ActCondition,item.ActAttention,item.ActAdaptation);
            if (item.Purpose is {} impression)
                signals.Add(Action(item.Order,impression.Choice),impression.Cue);
            if (item.Reaction is not {} p) continue;
            var key=Action(item.Order,p.Choice);
            if (!signals.TryAdd(key,p.Signal) && signals[key]!=p.Signal)
                throw new InvalidDataException("A reaction and a private purpose sharing one gesture must cite the same visible words.");
            var later=AtOrder(p.ReturnOrder).Id;
            if (p.ReturnOrder<=item.Order || p.Budget is <0 or >1000000 || p.Expense is <1 or >1000000 ||
                p.Value is <1 or >100 || p.Reserve is <1 or >100 || p.Delay is <1 or >525600 ||
                p.FollowAfter is <1 or >525600 || !scene.Participants.Any(a=>a.PersonId==p.ActorId && a.ObservesActions) ||
                !traces.TryAdd(Action(p.ReturnOrder,p.TraceChoice),key+".follow") ||
                !traces.TryAdd(Action(p.ReturnOrder,p.OtherChoice),key+".defer"))
                throw new InvalidDataException("Choose a watching actor, bounded costs and delays, and two distinct decisions on a later return.");
            if (!resources.TryGetValue((p.ActorId,p.Resource),out var resource))
            {
                resource=new("reaction.reserve."+(resources.Count+1),p.ActorId,p.Resource)
                    {Minimum=0,InitialValue=p.Budget,KnownTo=[p.ActorId]};
                resources.Add((p.ActorId,p.Resource),resource);
                book.Situations.Add(resource);
            }
            else if (p.Budget!=resource.InitialValue)
                throw new InvalidDataException("Plans spending the same person's resource must share its initial amount.");
            StoryEventRule Rule(string stage,string seen,string? trace=null)
            {
                var follow=stage=="follow";
                var trust=follow ? p.CompletionTrust : stage=="defer" ? p.DeferralTrust : 0;
                var observations=new List<EventDiscovery> { new(id,seen){Sense="sight"} };
                if (trace!=null) observations.Add(new(later,trace){Sense="sight"});
                return new(key+"."+stage,follow ? null : new(id,key),p.ActorId,id,stage=="defer" ? p.Caution : p.Aim)
                {
                    Initiative=new(stage=="defer" ? p.Reserve : p.Value)
                    {
                        Reaction=new(stage,p.Signal), AfterResult=follow ? "completed" : null
                    },
                    PlanId=follow ? null : key+".response", AfterEvent=follow ? key+".prepare" : null,
                    SituationChanges=stage=="prepare" ?
                        [new(resource.Id){Delta=-p.Expense,KnownTo=[p.ActorId]}] : [],
                    Delay=follow ? p.FollowAfter : p.Delay, Permanent=true, Topic=p.Topic,
                    Reactions=trust==0 ? null : [new(role,seen,trust)],
                    Evidence=p.Evidence, Witnesses=[role], Discoveries=observations
                };
            }
            book.EventRules.AddRange([Rule("prepare",p.Preparation),Rule("defer",p.Defer,p.OtherTrace),
                Rule("follow",p.Completion,p.Trace)]);
        }
    }
}
