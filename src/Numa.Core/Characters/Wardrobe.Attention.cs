namespace Numa.Core;

// An editor connects the details that compete for a particular character's
// attention. An ordinary material or a feeling label never creates a link.
public sealed record WearAttention(string Group,string Pull);
public sealed record AttentionDecision(string Kind,string Evidence,int? Minutes=null)
{
    internal bool Redirects => Kind is "focus" or "avoid" or "release";
}

internal sealed record WearDirection(string Article,string Encounter,string Group,Scene Origin,
    StoryAction Action,AttentionDecision Decision);

public sealed partial class Scene
{
    internal IReadOnlyDictionary<(string Scene,string Action),WearDirection>? WearDirections { get; set; }
}

public static partial class Wardrobe
{
    public static bool RequiresAttentionFormat(PhysicalProfile? body) =>
        body?.Wardrobe?.Any(item=>item?.Reminders?.Any(r=>r?.Attention!=null ||
            r?.Associations?.Any(a=>a?.Pull!=null)==true)==true)==true ||
        body?.Demands?.Any(d=>d?.Wear?.Attention!=null)==true;

    private static bool ValidPull(string value) => value is "ordinary" or "drawn" or "reluctant";

    private static bool ValidAttention(WearRequirement rule,Wearable[] matches)
    {
        if (rule.Attention is not {} choice) return true;
        return matches.Length==1 && ObservationOnly(rule) && rule.Encounter==null && !rule.Unresolved &&
            rule.Recall!=null && matches[0].Reminders?.Any(r=>r.Encounter==rule.Recall && r.Attention!=null)==true &&
            Short(choice.Evidence,240) && choice.Evidence.Length>=3 &&
            (choice.Kind is "focus" or "avoid" ? choice.Minutes is >=1 and <=1440 :
                choice.Minutes==null && choice.Kind is "release" or "focused" or "avoided" or "uncertain");
    }

    private static void BindAttention(IReadOnlyList<Scene> scenes)
    {
        foreach (var route in scenes.Where(s=>RequiresAttentionFormat(s.World?.Body))
            .GroupBy(s=>(s.ViewpointId,s.HistoryScope)))
        {
            var directions=new Dictionary<(string,string),WearDirection>();
            foreach (var scene in route)
            {
                var body=scene.World!.Body!;
                scene.WearDirections=directions;
                foreach (var demand in body.Demands)
                {
                    if (demand.Wear is not { Attention:{ Redirects:true } step } wear) continue;
                    var item=body.Wardrobe!.First(w=>w.Key==wear.Key);
                    var memory=item.Reminders!.First(r=>r.Encounter==wear.Recall);
                    var action=scene.Actions.First(a=>a.Id==demand.ActionId);
                    if (action.Participation!=null || ReadingControls.Utility(action) || action.IsIncidental)
                        throw new BookValidationException($"'{scene.Id}' needs a separate authored decision to direct attention.");
                    directions.Add((scene.Id,demand.ActionId),
                        new(item.Key,memory.Encounter,memory.Attention!.Group,scene,action,step));
                }
            }
        }
    }

    private readonly record struct Candidate(string Article,WearReminder Memory,int Revision,string Pull)
    {
        internal string Group => Memory.Attention!.Group;
    }

    private enum AttentionState { Noticed, Background, Uncertain, Focused, Avoided }

    // A changed contact cancels the link. A focus cannot resurrect a missed
    // encounter, overcome a barrier or cross to a different observer's route.
    private static (WearDirection? Direction,int? Revision) Direction(Scene scene,Reading state,string group)
    {
        if (scene.WearDirections is not { Count:>0 } sources) return default;
        for (int i=state.Turns.Count-1;i>=Math.Max(0,state.Turns.Count-4096);i--)
        {
            var turn=state.Turns[i];
            if (turn.Wear?.Direction is not {} kind ||
                !sources.TryGetValue((turn.FromSceneId,turn.ActionId),out var source) || source.Group!=group) continue;
            if (kind!=source.Decision.Kind || kind=="release" || source.Origin.Chapter>scene.Chapter ||
                turn.Revision!=i+1 || turn.Revision>state.Revision || turn.Minute>state.Minute ||
                state.Minute-turn.Minute>=source.Decision.Minutes ||
                !PersonalSignal.Performed(source.Origin,source.Action,turn)) return default;
            return (source,turn.Revision);
        }
        return default;
    }

    // Compare only meanings that the observer can currently substantiate.
    // Ties require a decision. Array order and article keys never break them.
    private static AttentionState Selection(Scene scene,Reading state,Candidate target,out int? redirected)
    {
        var (direction,revision)=Direction(scene,state,target.Group);
        redirected=null;
        bool Chosen(Candidate candidate) => direction!=null && direction.Article==candidate.Article &&
            direction.Encounter==candidate.Memory.Encounter && revision>candidate.Revision &&
            state.Turns[revision.Value-1].Wear!.EarlierRevision==candidate.Revision;
        if (Chosen(target))
        {
            redirected=revision;
            return direction!.Decision.Kind=="focus" ? AttentionState.Focused : AttentionState.Avoided;
        }
        if (target.Pull=="reluctant") return AttentionState.Background;
        bool tied=false;
        foreach (var item in scene.World!.Body!.Wardrobe!)
        foreach (var rival in item.Reminders ?? [])
        {
            if (rival.Attention?.Group!=target.Group ||
                item.Key==target.Article && rival.Encounter==target.Memory.Encounter) continue;
            if (AvailableMeaning(item,scene,state,rival.Scope,rival.Encounter,null,false,out var entry)==null ||
                entry is not {} candidate) continue;
            if (Chosen(candidate))
            {
                if (direction!.Decision.Kind=="focus") return AttentionState.Background;
                // Looking away from a rival can be the reason this meaning
                // finally comes into view. Retain the actual cause for review.
                if (candidate.Pull=="drawn" || candidate.Pull==target.Pull) redirected=revision;
                continue;
            }
            if (candidate.Pull=="drawn" && target.Pull=="ordinary") return AttentionState.Background;
            if (candidate.Pull==target.Pull) tied=true;
        }
        if (!tied) return AttentionState.Noticed;
        redirected=null;
        return AttentionState.Uncertain;
    }

    internal static bool DirectedChoice(Scene scene,Wearable article,WearReminder reminder,int encounter,
        Turn earlier,out string? evidence)
    {
        evidence=null;
        if (earlier.Wear is not { Direction:"focus" or "avoid",EarlierRevision:{} source } receipt ||
            reminder.Attention==null || scene.WearDirections?.GetValueOrDefault((earlier.FromSceneId,earlier.ActionId))
                is not {} choice || choice.Group!=reminder.Attention.Group || choice.Decision.Kind!=receipt.Direction ||
            !PersonalSignal.Performed(choice.Origin,choice.Action,earlier)) return false;
        evidence=choice.Decision.Evidence;
        if (choice.Article==article.Key && choice.Encounter==reminder.Encounter) return source==encounter;
        return receipt.Direction=="avoid" && scene.World?.Body?.Wardrobe?.Any(item=>item.Key==choice.Article &&
            item.Reminders?.Any(r=>r.Encounter==choice.Encounter && r.Attention?.Group==choice.Group)==true)==true;
    }

    private static bool AttentionAllows(Wearable item,Scene scene,Reading state,WearRequirement rule,
        AttentionDecision choice)
    {
        var reminder=item.Reminders!.First(r=>r.Encounter==rule.Recall);
        if (AvailableMeaning(item,scene,state,reminder.Scope,reminder.Encounter,rule.AssociationKey,false,out var entry)==null ||
            entry is not {} candidate) return false;
        var selected=Selection(scene,state,candidate,out _);
        return choice.Kind switch
        {
            "focus" => selected!=AttentionState.Focused,
            "avoid" => selected!=AttentionState.Avoided,
            "release" => selected is AttentionState.Focused or AttentionState.Avoided,
            "focused" => selected==AttentionState.Focused,
            "avoided" => selected==AttentionState.Avoided,
            "uncertain" => selected==AttentionState.Uncertain,
            _ => false
        };
    }
}
