using Numa.Core;

namespace Numa.BookStudio;

// In a draft ActionId is an exact choice label. Converting to the action ID
// only at publication keeps the binding stable when an earlier choice moves.
public sealed record CitedWorldRule<T>(T Rule, string Basis, StudioEvidence Evidence);

public sealed partial record CitedSceneWorld
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CitedWorldRule<OpportunityWindow>>? Opportunities { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CitedWorldRule<ContextDemand>>? Contexts { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasContextRules => Opportunities != null || Contexts != null;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CitedWorldRule<CharacterRealityRules>? Reality { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CitedWorldRule<PhysicalProfile>? Body { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CitedWorldRule<WorldLaw>>? Laws { get; init; }
    public CitedWorldRule<IReadOnlyList<string>>? Senses { get; init; }
    public IReadOnlyDictionary<string,CitedWorldRule<IReadOnlyList<string>>> WitnessSenses { get; init; } =
        new Dictionary<string,CitedWorldRule<IReadOnlyList<string>>>();
    public IReadOnlyList<CitedWorldRule<PerceptionCue>> Perceptions { get; init; } = [];
    public IReadOnlyList<CitedWorldRule<string>> OutOfReach { get; init; } = [];
    public IReadOnlyList<CitedWorldRule<ExposureRule>> Exposures { get; init; } = [];
    public IReadOnlyList<CitedWorldRule<SpatialRoute>> Routes { get; init; } = [];
    public IReadOnlyList<CitedWorldRule<ActionRequirement>> Requirements { get; init; } = [];

    internal SceneWorld? Publish(AdaptedScene scene, string? sceneId = null)
    {
        if (OnlyPlans) return null;
        string Action(string label)
        {
            if (sceneId == null) return label;
            var index = scene.Choices.FindIndex(c => c.Label == label);
            if (index < 0) throw new InvalidDataException($"The decision '{label}' is missing from {scene.Title}.");
            return $"{sceneId}.choice.{index+1}";
        }
        return new()
        {
            Opportunities = Opportunities?.Select(c => c.Rule with
            {
                ActionId = Action(c.Rule.ActionId),
                ReserveAction = c.Rule.ReserveAction is { } reserve ? Action(reserve) : null,
                WithdrawAction = c.Rule.WithdrawAction is { } withdraw ? Action(withdraw) : null,
                ReopenAction = c.Rule.ReopenAction is { } reopen ? Action(reopen) : null,
                Alternatives = c.Rule.Alternatives.Select(Action).ToArray()
            }).ToArray(),
            Contexts = Contexts?.Select(c => c.Rule with
            {
                ActionId = Action(c.Rule.ActionId), Alternatives = c.Rule.Alternatives.Select(Action).ToArray()
            }).ToArray(),
            Social = Social?.Publish(Action),
            Reality = PublishReality(Action),
            Body = Body==null ? null : Body.Rule with
                { Demands=Body.Rule.Demands.Select(d=>d with { ActionId=Action(d.ActionId) }).ToArray() },
            Laws = Laws?.Select(c=>c.Rule with
            {
                Governs=c.Rule.Governs.Select(Action).ToArray(),
                Adjustment=c.Rule.Adjustment is { } delta && sceneId!=null
                    ? delta with { SituationId=SituationPreparation.Id(scene.Viewpoint,delta.SituationId) } : c.Rule.Adjustment
            }).ToArray(),
            Development = Development?.Select(c => c.Rule with
            {
                Experiences = c.Rule.Experiences.Select(e=>e with { ActionId=Action(e.ActionId) }).ToArray(),
                Before = c.Rule.Before.Select(Action).ToArray(),
                After = c.Rule.After.Select(Action).ToArray()
            }).ToArray(),
            Senses = Senses?.Rule,
            WitnessSenses = WitnessSenses.ToDictionary(k => k.Key,p => p.Value.Rule,StringComparer.Ordinal),
            Perceptions = Perceptions.Select(p => p.Rule).ToArray(),
            OutOfReach = OutOfReach.Select(p => p.Rule).ToArray(),
            Exposures = Exposures.Select(e => e.Rule).ToArray(),
            Routes = Routes.Select(r => r.Rule with { ActionId=Action(r.Rule.ActionId) }).ToArray(),
            Requirements = Requirements.Select(r => r.Rule with { ActionId=Action(r.Rule.ActionId) }).ToArray()
        };
    }

    internal CitedSceneWorld BindItems(IReadOnlyDictionary<string,string> ids)
    {
        string Id(string key) => ids.GetValueOrDefault(key,key);
        return this with
        {
            Body = Body?.Rule.Wardrobe is { } rows ? Body with { Rule=Body.Rule with
                { Wardrobe=rows.Select(w => w.ItemId is { } id ? w with { ItemId=Id(id) } : w).ToArray() } } : Body,
            Laws = Laws?.Select(c=>c with { Rule=c.Rule with
            {
                RequiresTool=c.Rule.RequiresTool is { } tool ? Id(tool) : null,
                Operation=c.Rule.Operation is { } op ? op with { Targets=op.Targets.Select(Id).ToArray() } : null
            }}).ToArray(),
            Development = Development?.Select(c => c.Rule.EquipmentId is { } id
                ? c with { Rule=c.Rule with { EquipmentId=Id(id) } } : c).ToArray(),
            OutOfReach = OutOfReach.Select(c => c with { Rule=Id(c.Rule) }).ToArray(),
            Exposures = Exposures.Select(c => c with { Rule=c.Rule with { ItemId=Id(c.Rule.ItemId) } }).ToArray(),
            Requirements = Requirements.Select(c => c with { Rule=c.Rule with
            {
                ItemId = c.Rule.ItemId is { } item ? Id(item) : null,
                RestoreItemId = c.Rule.RestoreItemId is { } restore ? Id(restore) : null
            }}).ToArray()
        };
    }

    internal CitedSceneWorld? Retain(IReadOnlyList<SceneChoice> choices)
    {
        bool Exists(string label) => choices.Any(c => c.Label == label);
        var development = Development?.Where(c => c.Rule.Before.Concat(c.Rule.After)
            .Concat(c.Rule.Experiences.Select(e=>e.ActionId)).All(Exists)).ToArray();
        bool Kept(string? key) => key==null || development?.Any(c=>c.Rule.Key==key)==true;
        var laws = Laws?.Where(c=>c.Rule.Governs.All(Exists) && Kept(c.Rule.RequiresSkill) &&
            Kept(c.Rule.Operation?.Trial?.HelpfulSkill)).ToArray();
        var windows = Opportunities?.Where(c => c.Rule.ControlledActions().Concat(c.Rule.Alternatives).All(Exists)).ToArray();
        var contexts = Contexts?.Where(c => Exists(c.Rule.ActionId) && c.Rule.Alternatives.All(Exists)).ToArray();
        var retained = this with
        {
            Opportunities = windows is { Length: > 0 } ? windows : null,
            Contexts = contexts is { Length: > 0 } ? contexts : null,
            Reality = RetainReality(Exists) ? Reality : null,
            Body = Body==null ? null : Body with { Rule=Body.Rule with
                { Demands=Body.Rule.Demands.Where(d=>Exists(d.ActionId)).ToArray() } },
            Social = development?.Length == Development?.Count && Social?.Retain(Exists)==true ? Social : null,
            Laws = laws is { Length: > 0 } ? laws : null,
            Development = development is { Length: > 0 } ? development : null,
            Plans = development?.Length == Development?.Count ? Plans : null,
            Routes = Routes.Where(r => Exists(r.Rule.ActionId)).ToArray(),
            Requirements = Requirements.Where(r => Exists(r.Rule.ActionId)).ToArray()
        };
        return retained.Empty ? null : retained;
    }

    // When an excerpt is reattached to a new manuscript, retain an interdependent
    // group of rules only if every citation still resolves in the same section.
    // A newly assembled route need not lead to the same next scene.
    internal CitedSceneWorld? Reanchor(Func<StudioEvidence,StudioEvidence?> locate)
    {
        var unresolved = false;
        CitedWorldRule<T> Move<T>(CitedWorldRule<T> entry)
        {
            if (locate(entry.Evidence) is { } citation) return entry with { Evidence=citation };
            unresolved = true;
            return entry;
        }
        var updated = this with
        {
            Opportunities = Opportunities?.Select(Move).ToArray(),
            Contexts = Contexts?.Select(Move).ToArray(),
            Reality = Reality==null ? null : Move(Reality),
            Body = Body==null ? null : Move(Body),
            Social = Social == null ? null : Social with
            {
                PayPeriod = Social.PayPeriod == null ? null : Move(Social.PayPeriod),
                Attention = Social.Attention?.Select(Move).ToArray(),
                Profiles = Social.Profiles.Select(Move).ToArray(),
                Experiences = Social.Experiences.Select(Move).ToArray(),
                Conversations = Social.Conversations.Select(Move).ToArray(),
                Requirements = Social.Requirements.Select(Move).ToArray()
            },
            Development = Development?.Select(Move).ToArray(),
            Laws = Laws?.Select(Move).ToArray(),
            Plans = Plans?.Select(Move).ToArray(),
            Senses = Senses == null ? null : Move(Senses),
            WitnessSenses = WitnessSenses.ToDictionary(p => p.Key,p => Move(p.Value),StringComparer.Ordinal),
            Perceptions = Perceptions.Select(Move).ToArray(),
            OutOfReach = OutOfReach.Select(Move).ToArray(),
            Exposures = Exposures.Select(Move).ToArray(),
            Routes = [],
            Requirements = Requirements.Select(Move).ToArray()
        };
        return unresolved || updated.Empty ? null : updated;
    }

    private bool Empty => !HasDevelopment && NoWorld;
    private bool NoWorld => !HasContextRules && Body==null && Reality==null && !HasSocial && Laws == null && Senses is null && WitnessSenses.Count + Perceptions.Count + OutOfReach.Count +
        Exposures.Count + Routes.Count + Requirements.Count == 0;

    public IEnumerable<(string Label, string Description, string Basis, StudioEvidence Evidence)> ReviewDetails(
        AdaptedScene scene, IReadOnlyDictionary<string,string>? names = null)
    {
        string Item(string id) => scene.Details.Find(d => d.PlacedItemId == id)?.Name ??
            scene.Possessions.Find(p => p.Id == id)?.Name ?? id;
        static string Channels(IReadOnlyList<string> senses) => senses.Count == 0 ? "None" : string.Join(", ",senses);
        static string Weather(IReadOnlyList<string> kinds) => kinds.Count == 0 ? "" : $" · blocked by {string.Join(", ",kinds)}";
        foreach (var (window, basis, evidence) in Opportunities ?? [])
            yield return (window.ActionId, window.Label, basis, evidence);
        foreach (var (context, basis, evidence) in Contexts ?? [])
            yield return (context.ActionId, context.Evidence, basis, evidence);
        foreach (var detail in ReviewDevelopment(scene,Item,names)) yield return detail;
        if (Body is { } body)
        {
            yield return ("Physical limits",body.Rule.Posture+" · "+body.Rule.Grips+" grips",body.Basis,body.Evidence);
            foreach (var article in body.Rule.Wardrobe ?? [])
            {
                var actor = article.WearerId ?? scene.Viewpoint;
                yield return ($"Worn by {names?.GetValueOrDefault(actor) ?? actor} · {article.Name}",
                    WearableReview.Describe(article,body.Rule.Demands),body.Basis,body.Evidence);
            }
        }
        foreach (var detail in ReviewSocial(names)) yield return detail;
        if (Reality!=null)
            foreach (var (label,description) in ReviewReality(names))
                yield return (label,description,Reality.Basis,Reality.Evidence);
        foreach (var (law,basis,evidence) in Laws ?? [])
            yield return ($"World rule · {law.Key}",law.Principle + (law.Operation is { } op
                ? $" · {string.Join(", ",op.Targets.Select(Item))} → {op.Condition}" +
                    (op.Trial is { } trial ? $" · {trial.Chance}% success, {trial.PartialChance}% partial" : "")
                : law.Adjustment is { } change ? $" · {change.SituationId} {change.Delta:+0.####;-0.####}" : ""),basis,evidence);
        if (Senses is {} ability) yield return ("Available senses",Channels(ability.Rule),ability.Basis,ability.Evidence);
        foreach (var (id,witness) in WitnessSenses)
            yield return ($"Witness · {names?.GetValueOrDefault(id) ?? id}",Channels(witness.Rule),witness.Basis,witness.Evidence);
        foreach (var (cue,basis,evidence) in Perceptions)
            yield return (cue.Sense,cue.Text + Weather(cue.BlockedBy),basis,evidence);
        foreach (var (id,basis,evidence) in OutOfReach) yield return ("Out of reach",Item(id),basis,evidence);
        foreach (var (rule,basis,evidence) in Exposures)
            yield return ($"{Item(rule.ItemId)} · {rule.Environment}",$"{rule.Condition} · {rule.Observation}",basis,evidence);
        foreach (var (route,basis,evidence) in Routes)
            yield return (route.ActionId,$"{route.Minutes} min" + (route.Distance is { } distance ? $" · {distance}" : "") + Weather(route.BlockedBy) +
                (route.RequiresFact is {} fact ? $" · requires {fact}" : ""),basis,evidence);
        foreach (var (rule,basis,evidence) in Requirements)
        {
            var conditions = new[]{rule.Sense,rule.ItemId is {} id ? Item(id) : null,
                rule.BlockedCondition is {} condition ? $"blocked when {condition}" : null,
                rule.RestoreItemId is {} target ? $"restores {Item(target)}" : null};
            yield return (rule.ActionId,(string.Join(" · ",conditions.OfType<string>()) + Weather(rule.BlockedBy)).TrimStart(' ','·'),
                basis,evidence);
        }
    }
}
