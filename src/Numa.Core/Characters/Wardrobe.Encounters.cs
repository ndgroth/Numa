namespace Numa.Core;

// An encounter names an observed act in an authored outcome. The association
// at a later appearance is the current observer's reading of that act.
public sealed record WearEncounter(string Key, string Sense, string Evidence)
{
    public string? PartnerId { get; init; }
}

public sealed record WearReminder(string Encounter, PerceptionCue Cue)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WearAttention? Attention { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Scope { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ObjectAssociation>? Associations { get; init; }
    public SocialRequirement? Relationship { get; init; }
}

public sealed record WearReceipt(string? Encounter,int? EarlierRevision)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Direction { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? AttentionRevision { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? PrecedingRevision { get; init; }
}

public sealed record WearMovement(string Evidence)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WearFooting? Footing { get; init; }
    public string? Material { get; init; }
    public string? Environment { get; init; }
    public string? Skill { get; init; }
    public bool RequiresSkill { get; init; }
    public int ExtraEffort { get; init; }
    public int FreeGrips { get; init; }
}

internal sealed record WearSource(string Article, StoryTrigger Trigger, int Chapter, WearEncounter Encounter,
    string? Signature,string? Wearer,string? Material,string? Category,string? Place);

public sealed partial class Scene
{
    internal IReadOnlyDictionary<string,WearSource>? WearSources { get; set; }
}

public static partial class Wardrobe
{
    public static bool RequiresThematicFormat(PhysicalProfile? body) =>
        body?.Wardrobe?.Any(w => w?.Reminders != null) == true ||
        body?.Demands?.Any(d => d?.Wear is { Encounter:not null } or { Recall:not null } or { Movement:not null }) == true;

    private static bool ValidReminders(Wearable item) =>
        item.Reminders == null || item.Reminders is { Count: > 0 and <= 8 } reminders &&
        reminders.All(r => r?.Cue != null && Short(r.Encounter) && Cue(r.Cue) &&
            (r.Attention==null || Short(r.Attention.Group) && ValidPull(r.Attention.Pull)) &&
            r.Scope is null or "material" or "class" or "wearer" or "setting" &&
            (!item.Pictured || r.Cue.Sense=="sight") &&
            r.Cue.Evidence is { Length: >= 3 } && r.Cue.Text != item.Association?.Text && ValidAssociations(item,r) &&
            (!r.Cue.Sense.Equals("hearing",StringComparison.OrdinalIgnoreCase) || item.Sound != null)) &&
        reminders.DistinctBy(r => r.Encounter).Count() == reminders.Count &&
        reminders.DistinctBy(r => r.Cue.Text).Count() == reminders.Count;

    private static bool ValidEncounter(PhysicalProfile profile,WearRequirement rule,Wearable[] matches)
    {
        if (rule.Encounter is { } contact &&
            (!Short(contact.Key) || !Short(contact.Sense,40) || !Short(contact.Evidence,240) ||
             contact.Evidence.Length < 3 || contact.PartnerId != null && !Short(contact.PartnerId,200) ||
             matches.Length != 1 || contact.Sense.Equals("hearing",StringComparison.OrdinalIgnoreCase) &&
                 matches[0].Sound == null || rule.Recall == contact.Key)) return false;
        if (rule.Recall != null && (matches.Length != 1 ||
            matches[0].Reminders?.Any(r => r.Encounter == rule.Recall) != true)) return false;
        if (rule.AssociationKey!=null)
        {
            if (matches.Length!=1 || rule.Recall==null) return false;
            var variant=matches[0].Reminders?.FirstOrDefault(r=>r.Encounter==rule.Recall)?
                .Associations?.FirstOrDefault(a=>a.Key==rule.AssociationKey);
            if (variant==null || variant.State is "missing" or "expected" &&
                (rule.Movement!=null || rule.Encounter!=null || rule.MinimumRiseMm!=null ||
                 rule.MaximumRiseMm!=null || rule.BlockedCondition!=null || rule.Senses!=null)) return false;
        }
        return rule.Movement is not { } movement ||
            Short(movement.Evidence,240) && movement.Evidence.Length >= 3 &&
            (movement.Material == null || matches.Any(w => w.Material == movement.Material)) &&
            (movement.Environment == null || EnvironmentCondition.KnownKind(movement.Environment)) &&
            (movement.Skill == null || Short(movement.Skill,80)) &&
            (!movement.RequiresSkill || movement.Skill != null) &&
            movement.FreeGrips >= 0 && movement.FreeGrips <= profile.Grips &&
            movement.ExtraEffort >= 0 && movement.ExtraEffort <= profile.Endurance &&
            (movement.RequiresSkill || movement.FreeGrips > 0 || movement.ExtraEffort > 0 || movement.Footing != null) &&
            ValidFooting(profile,rule,movement,matches);
    }

    private static string? EncounterProblem(PhysicalProfile profile,string viewpoint,string passage,
        Func<string,bool> present,Func<string,string?>? outcome,Func<string,bool>? ability)
    {
        foreach (var article in profile.Wardrobe ?? [])
        foreach (var reminder in article.Reminders ?? [])
            if (reminder.Associations?.Any(a=>!passage.Contains(a.Cue.Evidence!,StringComparison.Ordinal) ||
                    passage.Contains(a.Cue.Text,StringComparison.Ordinal))==true ||
                !passage.Contains(reminder.Cue.Evidence!,StringComparison.Ordinal) ||
                passage.Contains(reminder.Cue.Text,StringComparison.Ordinal) ||
                reminder.Relationship is { } attitude && !SocialDynamics.ValidRequirement(viewpoint,attitude))
                return "Cite a present cue and keep the remembered interpretation out of the opening.";
        foreach (var demand in profile.Demands)
        {
            if (demand.Wear is not { } wear) continue;
            if (wear.Attention is {} decision && outcome?.Invoke(demand.ActionId)?
                .Contains(decision.Evidence,StringComparison.Ordinal)!=true)
                return "Cite the exact outcome of the decision that changes or depends on attention.";
            if (wear.Encounter is { } contact &&
                (outcome?.Invoke(demand.ActionId)?.Contains(contact.Evidence,StringComparison.Ordinal) != true ||
                 contact.PartnerId is { } partner && (partner == viewpoint || !present(partner))))
                return "An article encounter needs exact wording in the choice outcome and any named partner present.";
            if (wear.Movement is { } movement &&
                (!passage.Contains(movement.Evidence,StringComparison.Ordinal) ||
                 movement.Footing?.Practice is {} practice && !passage.Contains(practice.Evidence,StringComparison.Ordinal) ||
                 movement.Skill is { } skill && ability?.Invoke(skill) != true ||
                 profile.Wardrobe!.Any(w => wear.Accepts(w.Key) && w.WearerId != null && w.WearerId != viewpoint)))
                return "Cite the local movement constraint and use only this wearer's clothing and practised abilities.";
        }
        return null;
    }

    internal static void BindEncounters(IReadOnlyList<Scene> scenes)
    {
        var routes = new Dictionary<(string Actor,string? History),Dictionary<string,WearSource>>();
        foreach (var scene in scenes)
        {
            if (!RequiresThematicFormat(scene.World?.Body)) continue;
            var route = (scene.ViewpointId,scene.HistoryScope);
            if (!routes.TryGetValue(route,out var sources)) routes.Add(route,sources=new(StringComparer.Ordinal));
            scene.WearSources = sources;
            foreach (var demand in scene.World!.Body!.Demands)
            {
                if (demand.Wear is not { Encounter: { } contact } wear) continue;
                var w=scene.World.Body.Wardrobe!.First(r=>r.Key==wear.Key);
                if (!sources.TryAdd(contact.Key,new(wear.Key,new(scene.Id,demand.ActionId),scene.Chapter,contact,
                    w.Acoustics?.Signature,w.Pictured ? null : w.WearerId ?? scene.ViewpointId,
                    w.Material,w.Category,Setting(scene))))
                    throw new BookValidationException($"'{scene.Id}' repeats an article encounter for this observer.");
            }
        }
        foreach (var scene in scenes)
        foreach (var item in scene.World?.Body?.Wardrobe ?? [])
        {
            if (item.Acoustics is {FamiliarAfter:>0} acoustic && (scene.WearSources==null ||
                scene.WearSources.Values.Where(source=>MatchesContact(scene,item,source))
                    .Take(acoustic.FamiliarAfter).Count()<acoustic.FamiliarAfter))
                throw new BookValidationException($"'{scene.Id}' needs more distinct, identified encounters for this sound.");
            foreach (var reminder in item.Reminders ?? [])
                if (scene.WearSources is not { } known || !known.TryGetValue(reminder.Encounter,out var source) ||
                    !Related(scene,item,source,reminder.Scope) || source.Chapter > scene.Chapter ||
                    reminder.Associations?.Any(a=>a.EarlierEncounter is {} previous &&
                        (!known.TryGetValue(previous,out var prior) || !Related(scene,item,prior,reminder.Scope) ||
                         prior.Chapter>source.Chapter))==true ||
                    reminder.Relationship is { } attitude && source.Encounter.PartnerId != attitude.SubjectId ||
                    item.Acoustics is {FamiliarAfter:>0} && reminder.Cue.Sense=="hearing" && !MatchesContact(scene,item,source))
                    throw new BookValidationException($"'{scene.Id}' needs a matching {reminder.Scope ?? "article"} encounter for '{reminder.Encounter}' for this observer and partner.");
        }
        BindAttention(scenes);
    }

    private static bool Witnessed(Wearable w,Scene scene,Reading state,WearEncounter contact)
    {
        if (!Detect(w,scene,state,contact.Sense) ||
            contact.Sense.Equals("hearing",StringComparison.OrdinalIgnoreCase) &&
                !WorldRules.Perceivable(scene,state,w.Sound!)) return false;
        return contact.PartnerId is not { } partner ||
            CharacterReality.ActorPresent(scene,state,partner) && !CharacterReality.Masked(scene,state,partner) &&
            Attention.Sees(scene,partner,scene.ViewpointId);
    }

    internal static WearReceipt? Receipt(Scene scene,Reading state,StoryAction action)
    {
        if (scene.WearSources == null || scene.World?.Body?.Demands.FirstOrDefault(d=>d.ActionId==action.Id)
            is not { Wear:{ } rule } demand || rule.Encounter == null && rule.Recall == null) return null;
        if (state.Branch != null || ReadingWorld.Position(state) >= 0 || !scene.Actions.Contains(action) ||
            !Permits(scene,state,demand))
            throw new InvalidOperationException("The selected encounter is no longer available.");
        int? from=null, preceding=null, attention=null;
        if (rule.Recall != null)
        {
            var item=scene.World.Body.Wardrobe!.First(w=>w.Key==rule.Key);
            var reminder=item.Reminders!.First(r=>r.Encounter==rule.Recall);
            Latest(item,scene,state,reminder.Scope,out from);
            if (reminder.Attention!=null && rule.Attention?.Kind is not ("focus" or "avoid") &&
                AvailableMeaning(item,scene,state,reminder.Scope,reminder.Encounter,rule.AssociationKey,
                    rule.Unresolved,out var entry)!=null && entry is {} candidate)
                Selection(scene,state,candidate,out attention);
            if (rule.AssociationKey!=null && from is int revision && reminder.Associations?
                    .FirstOrDefault(a=>a.Key==rule.AssociationKey)?.EarlierEncounter is {} earlier)
                preceding=Earlier(item,scene,state,reminder.Scope,earlier,revision);
        }
        return new(rule.Encounter?.Key,from)
        {
            PrecedingRevision=preceding,AttentionRevision=attention,
            Direction=rule.Attention is { Redirects:true } step ? step.Kind : null
        };
    }

    // Called only for members of the already eligible pool. A remembered
    // object can guide the menu without exposing any private source key.
    internal static bool RecalledChoice(Scene scene,StoryAction action) =>
        scene.WearSources != null &&
        scene.World?.Body?.Demands.Any(d => d.ActionId==action.Id && d.Wear?.Recall!=null) == true;

    // Verify the exact played scene, action, observer, branch, clock and
    // outcome. A newer contact supersedes the older reading of this article.
    private static WearSource? Latest(Wearable article,Scene scene,Reading state,string? scope,out int? revision)
    {
        revision=null;
        if (scene.WearSources is not { Count:>0 } sources || article.Reminders == null) return null;
        for (int i=state.Turns.Count-1; i>=Math.Max(0,state.Turns.Count-4096); i--)
        {
            var turn=state.Turns[i];
            if (turn.Wear?.Encounter is { } key && sources.TryGetValue(key,out var source) &&
                InScope(scene,article,source,scope) && source.Chapter<=scene.Chapter && WitnessReceipt(source,state,turn,i))
            {
                revision=turn.Revision;
                return source;
            }
        }
        return null;
    }

    private static IEnumerable<PerceptionCue> Meanings(Wearable w,Scene scene,Reading state,string? required=null,
        string? association=null,bool unresolved=false)
    {
        if (w.Reminders==null && w.Association==null) yield break;
        if (required!=null)
        {
            if (w.Reminders?.FirstOrDefault(r=>r.Encounter==required) is {} target &&
                Meaning(w,scene,state,target.Scope,required,association,unresolved) is {} one) yield return one;
            yield break;
        }
        if (Meaning(w,scene,state,null,null,null,false) is {} own) yield return own;
        if (w.Reminders==null) yield break;
        foreach (var scope in w.Reminders.Select(r=>r.Scope).OfType<string>().Distinct())
            if (Meaning(w,scene,state,scope,null,null,false) is {} next) yield return next;
    }

    private static PerceptionCue? Meaning(Wearable w,Scene scene,Reading state,string? scope,string? required,
        string? association,bool unresolved)
    {
        var cue=AvailableMeaning(w,scene,state,scope,required,association,unresolved,out var candidate);
        if (cue==null || candidate==null) return cue;
        return Selection(scene,state,candidate.Value,out _) is AttentionState.Noticed or AttentionState.Focused
            ? cue : null;
    }

    private static PerceptionCue? AvailableMeaning(Wearable w,Scene scene,Reading state,string? scope,string? required,
        string? association,bool unresolved,out Candidate? candidate)
    {
        candidate=null;
        var contact = Latest(w,scene,state,scope,out var revision)?.Encounter;
        if (required != null && required != contact?.Key) return null;
        var cue = scope==null ? w.Association : null;
        if (contact != null)
        {
            var reminder = w.Reminders!.FirstOrDefault(r => r.Scope==scope && r.Encounter == contact.Key);
            if (reminder == null ||
                scope=="wearer" && !Detect(w,scene,state,"sight") ||
                contact.PartnerId is { } partner && CharacterReality.Masked(scene,state,partner) ||
                reminder.Relationship is { } attitude && !SocialDynamics.Meets(state,scene.ViewpointId,attitude))
                return null;
            var current=ActiveAssociation(w,reminder,scene,state,revision!.Value);
            if (association!=null && current?.Key!=association || unresolved && current!=null) return null;
            if (reminder.Attention is {} focus)
            {
                if (CharacterReality.Concealed(scene,state,(current?.Cue ?? reminder.Cue).Text)) return null;
                candidate=new(w.Key,reminder,revision.Value,current?.Pull ?? focus.Pull);
            }
            if (current!=null) return current.Cue;
            cue = reminder.Cue;
        }
        if (cue?.Sense.Equals("hearing",StringComparison.OrdinalIgnoreCase)==true &&
            !FamiliarSound(w,scene,state)) return null;
        return cue != null && Detect(w,scene,state,cue) ? cue : null;
    }

    private static bool Strained(Scene scene,Reading state,WearRequirement rule,WearMovement movement) =>
        (movement.Environment == null || WorldRules.Active(state,movement.Environment)) &&
        (movement.Material == null || scene.World!.Body!.Wardrobe!.Any(w =>
            w.Material == movement.Material && rule.Accepts(w.Key) && rule.Fits(w) && Available(w,scene,state))) &&
        (movement.Skill == null || !CharacterGrowth.Meets(scene,state,scene.World!.Development!.First(t =>
            t.Key == movement.Skill && t.Actor(scene) == scene.ViewpointId)));

    private static bool MovementAllowed(Scene scene,Reading state,WearRequirement rule) =>
        rule.Movement is not { } movement || !Strained(scene,state,rule,movement) ||
        !movement.RequiresSkill && Embodiment.HasFreeGrips(scene,state,movement.FreeGrips);

    internal static int MovementCost(Scene scene,Reading state,WearRequirement? rule)
    {
        if (rule?.Movement is not { ExtraEffort: > 0 } movement || !Strained(scene,state,rule,movement)) return 0;
        if (movement.Footing is { Practice:{} practice } footing &&
            scene.World!.Body!.Wardrobe!.Any(w=>rule.Accepts(w.Key) && rule.Fits(w) &&
                FootingAllows(scene,state,rule,w) && Repetitions(scene,state,w,footing)>=practice.After))
            return practice.ExtraEffort;
        return movement.ExtraEffort;
    }
}
