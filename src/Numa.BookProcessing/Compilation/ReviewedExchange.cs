using Numa.Core;

namespace Numa.BookStudio;

public sealed record ConfrontationDraft(string Trigger,int DestinationOrder,string ItemId,int RouteChoice,
    int ResistChoice,string Attempt,int SummonOrder,int AnswerChoice,string Summons,
    int DelayMinutes,int ExpiresMinutes,bool RequirePrivacy)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ConfrontationStepDraft>? Steps { get; init; }
}

public sealed record ConfrontationStepDraft(int Order,int RouteChoice,int ResistChoice);

public sealed record ReviewedExchange(string Viewpoint,int Order,ExchangeRule Rule)
{
    public int? LaterOrder { get; init; }
    public int? LaterChoice { get; init; }
    public string? Stage { get; init; }
    public string? Fingerprint { get; init; }
    public ConfrontationDraft? FollowThrough { get; init; }
    public int? PhysicalChoice { get; init; }

    public ReviewedExchange Bind(StudioDraft draft)
    {
        if (FollowThrough?.Steps is {} steps && (steps.Count is 0 or >ConfrontationPlan.MaximumSteps ||
            steps.Any(s=>s==null))) throw new InvalidDataException("Review up to twelve additional travel choices.");
        var source=draft.Scenes.SingleOrDefault(s=>s.Order==Order && s.Viewpoint==Viewpoint) ??
            throw new InvalidDataException("This exchange needs its original speaker scene.");
        var later=LaterOrder is int order ? draft.Scenes.SingleOrDefault(s=>s.Order==order && s.Viewpoint==Viewpoint) : null;
        var choice=LaterChoice is >0 ? later?.Choices.ElementAtOrDefault(LaterChoice.Value-1) : null;
        return this with { Fingerprint=ManuscriptCast.Hash(new
        {
            Viewpoint,Order,source.Chapter,source.Passage,source.Present,source.Participants,source.Evidence,
            source.InterventionAfter,source.ContentNotice,Attention=source.World?.Social?.Attention,
            Rule,LaterOrder,LaterChoice,Stage,LaterChapter=later?.Chapter,choice,FollowThrough,PhysicalChoice,
            Physical=PhysicalChoice is >0 ? source.Choices.ElementAtOrDefault(PhysicalChoice.Value-1) : null,
            Reality=Rule.Appraisal==null ? null : source.World?.Reality,
            Sites=FollowThrough is {} plan ? draft.Scenes.Where(s=>s.Viewpoint==Viewpoint &&
                (s.Order==Order || s.Order==plan.DestinationOrder || s.Order==plan.SummonOrder ||
                 plan.Steps?.Any(p=>p?.Order==s.Order)==true))
                .Select(s=>plan.Steps==null
                    ? (object)new {s.Order,s.Chapter,s.Location,s.PlaceId,s.Passage,s.Choices,s.Participants,s.Evidence}
                    : new {s.Order,s.Chapter,s.Location,s.PlaceId,s.Passage,s.Choices,s.Participants,s.Evidence,
                        s.World,s.Present,s.Possessions,s.Details})
                .ToArray() : null
        }) };
    }
}

internal sealed class ExchangeBindings
{
    private readonly Dictionary<string,List<ExchangeRule>> replies=new(StringComparer.Ordinal);
    private readonly Dictionary<string,ExchangeCondition> consequences=new(StringComparer.Ordinal);
    private readonly Dictionary<string,int> constraints=new(StringComparer.Ordinal);
    internal int? Constraint(string action)=>constraints.TryGetValue(action,out var number) ? number : null;
    internal IReadOnlyList<ExchangeRule>? In(string scene)=>replies.GetValueOrDefault(scene);
    internal ExchangeCondition? For(string action)=>consequences.GetValueOrDefault(action);

    internal ExchangeBindings(StudioDraft draft,IEnumerable<string> roles)
    {
        if (draft.Exchanges is not {} rules) return;
        if (rules.Count is <1 or >2048 || rules.Any(r=>r?.Rule==null))
            throw new InvalidDataException("Review up to 2,048 conversations per book.");
        var routes=roles.ToHashSet(StringComparer.Ordinal);
        var sites=draft.Scenes.GroupBy(s=>s.Viewpoint).SelectMany(g=>g.OrderBy(s=>s.Order)
            .Select((s,index)=>(Scene:s,Id:EditionCompiler.RouteSceneId(s.Viewpoint,index))))
            .ToDictionary(x=>(x.Scene.Viewpoint,x.Scene.Order));
        foreach (var item in rules)
        {
            if (!routes.Contains(item.Viewpoint) || item.Viewpoint==FullBookCompiler.BaselineId ||
                !sites.TryGetValue((item.Viewpoint,item.Order),out var site) ||
                site.Scene.Evidence.Count==0 || !site.Scene.Participants.Any(p=>p.PersonId==item.Rule.TargetId &&
                    p.CanConverse && p.Evidence.Count!=0))
                throw new InvalidDataException("Select a cited local conversation partner on a playable character route.");
            if (item.Fingerprint!=item.Bind(draft).Fingerprint)
                throw new InvalidDataException("The listener, evidence, response or later decision changed. Review the exchange again.");
            if (!replies.TryGetValue(site.Id,out var list)) replies.Add(site.Id,list=[]);
            if (item.Rule.FollowThrough!=null)
                throw new InvalidDataException("Use scene orders and reviewed choices to bind a confrontation.");
            var rule=item.Rule;
            if (item.FollowThrough is {} plan)
            {
                if (!sites.TryGetValue((item.Viewpoint,plan.DestinationOrder),out var destination) ||
                    !sites.TryGetValue((item.Viewpoint,plan.SummonOrder),out var contact) ||
                    destination.Scene.Evidence.Count==0 || contact.Scene.Evidence.Count==0 ||
                    (plan.RouteChoice==0)!=(plan.ResistChoice==0) ||
                    plan.Steps is {Count:0 or >ConfrontationPlan.MaximumSteps})
                    throw new InvalidDataException("Choose a cited destination and a later conversation on this route.");
                string Bind((AdaptedScene Scene,string Id) spot,int number,string stage)
                {
                    if (number<1 || number>spot.Scene.Choices.Count)
                        throw new InvalidDataException("Choose an existing route, resistance or summons decision.");
                    var key=EditionCompiler.RouteChoiceId(spot.Id,number);
                    var gate=new ExchangeCondition(site.Id,list.Count+1,stage);
                    if (!consequences.TryAdd(key,gate) &&
                        !(stage is "resist" or "summoned" && consequences[key]==gate))
                        throw new InvalidDataException("Each consequence needs its own choice.");
                    return key;
                }
                ConfrontationStep Step(ConfrontationStepDraft step)
                {
                    if (step==null || !sites.TryGetValue((item.Viewpoint,step.Order),out var stop) ||
                        stop.Scene.Evidence.Count==0 || stop.Scene.Order<item.Order ||
                        !stop.Scene.Present.Contains(rule.TargetId))
                        throw new InvalidDataException("Each approach needs a cited scene with the same participant.");
                    string stage=step.Order==plan.SummonOrder && step.RouteChoice==plan.AnswerChoice ?
                        "summoned" : "go";
                    return new(stop.Id,Bind(stop,step.RouteChoice,stage),Bind(stop,step.ResistChoice,"resist"));
                }
                rule=rule with {FollowThrough=new(plan.Trigger,destination.Id,plan.ItemId,
                    plan.RouteChoice==0 ? null : Bind(site,plan.RouteChoice,"go"),
                    plan.ResistChoice==0 ? null : Bind(site,plan.ResistChoice,"resist"),
                    plan.Attempt,contact.Id,Bind(contact,plan.AnswerChoice,"summoned"),plan.Summons,
                    plan.DelayMinutes,plan.ExpiresMinutes,plan.RequirePrivacy)
                    {Steps=plan.Steps?.Select(Step).ToArray()}};
            }
            list.Add(rule);
            if (item.PhysicalChoice is int attempt && (rule.Appraisal?.Capability==null ||
                attempt<1 || attempt>site.Scene.Choices.Count ||
                !constraints.TryAdd(EditionCompiler.RouteChoiceId(site.Id,attempt),list.Count)))
                throw new InvalidDataException("Choose a distinct physical action that depends on this ability.");
            if (item.LaterOrder==null && item.LaterChoice==null && item.Stage==null) continue;
            if (item.LaterOrder is not int order || order<=item.Order || item.LaterChoice is not int choice ||
                !sites.TryGetValue((item.Viewpoint,order),out var later) || later.Scene.Evidence.Count==0 ||
                site.Scene.Chapter>=later.Scene.Chapter || choice<1 || choice>later.Scene.Choices.Count ||
                string.IsNullOrWhiteSpace(item.Stage) ||
                !consequences.TryAdd(EditionCompiler.RouteChoiceId(later.Id,choice),new(site.Id,list.Count,item.Stage)))
                throw new InvalidDataException("Choose a distinct decision in a later cited chapter and the exchange that earns it.");
        }
    }
}
