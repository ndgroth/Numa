using System.Text.Json.Serialization;

namespace Numa.Core;

// Named senses belong to the edition. Sight and hearing additionally restrict
// the built-in visual and audible projections, including bystander memories.
public sealed record PerceptionCue(string Sense, string Text)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExperienceRequirement? When { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Evidence { get; init; }
    public IReadOnlyList<string> BlockedBy { get; init; } = [];
}

public sealed record ExposureRule(string ItemId, string Environment, string Condition, string Observation);

public sealed record SpatialRoute(string ActionId, int Minutes)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Distance { get; init; }
    public string? RequiresFact { get; init; }
    public IReadOnlyList<string> BlockedBy { get; init; } = [];
}

public sealed record ActionRequirement(string ActionId)
{
    public string? Sense { get; init; }
    public string? ItemId { get; init; }
    public string? BlockedCondition { get; init; }
    public string? RestoreItemId { get; init; }
    public IReadOnlyList<string> BlockedBy { get; init; } = [];
}

public sealed record SceneWorld
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OpportunityWindow>? Opportunities { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ContextDemand>? Contexts { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<NarrativeRule>? Narrative { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CharacterRealityRules? Reality { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PhysicalProfile? Body { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WorldLaw>? Laws { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SocialRules? Social { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<DevelopmentTrack>? Development { get; init; }
    [JsonIgnore]
    public bool HasDevelopment => Development is { Count: > 0 };
    public IReadOnlyList<string>? Senses { get; init; }
    public IReadOnlyList<PerceptionCue> Perceptions { get; init; } = [];
    public IReadOnlyList<string> OutOfReach { get; init; } = [];
    public IReadOnlyList<ExposureRule> Exposures { get; init; } = [];
    public IReadOnlyList<SpatialRoute> Routes { get; init; } = [];
    public IReadOnlyList<ActionRequirement> Requirements { get; init; } = [];
    public IReadOnlyDictionary<string,IReadOnlyList<string>> WitnessSenses { get; init; } =
        new Dictionary<string,IReadOnlyList<string>>(StringComparer.Ordinal);

    [JsonIgnore]
    public bool IsValid =>
        (Opportunities == null || Opportunities is { Count: > 0 and <= 12 } && Opportunities.All(o => o != null)) &&
        (Contexts == null || Contexts is { Count: > 0 and <= 32 } && Contexts.All(c => c != null)) &&
        (Social == null || Social.IsValid) &&
        (Development == null || Development is { Count: > 0 and <= 12 } && Development.All(t=>t is { IsValid:true })) &&
        (Senses == null || Names(Senses,12,40)) &&
        WitnessSenses is { Count: <= 20 } && WitnessSenses.All(p => Short(p.Key,200) && Names(p.Value,12,40)) &&
        Perceptions is { Count: <= 24 } && Perceptions.All(c => c != null && Short(c.Sense,40) &&
            Short(c.Text,300) && Conditions(c.BlockedBy)) &&
        Names(OutOfReach,32,200) &&
        Exposures is { Count: <= 32 } && Exposures.All(e => e != null && Short(e.ItemId,200) &&
            EnvironmentCondition.KnownKind(e.Environment) && Short(e.Condition,60) && Short(e.Observation,300)) &&
        Exposures.DistinctBy(e => (e.ItemId,e.Environment)).Count() == Exposures.Count &&
        Routes is { Count: <= 64 } && Routes.All(r => r != null && Short(r.ActionId,200) &&
            r.Minutes is > 0 and <= 1440 && (r.Distance == null || Short(r.Distance,80) && r.Distance.Any(char.IsLetterOrDigit)) &&
            (r.RequiresFact == null || Short(r.RequiresFact,200)) && Conditions(r.BlockedBy)) &&
        Routes.DistinctBy(r => r.ActionId).Count() == Routes.Count &&
        Requirements is { Count: <= 64 } && Requirements.All(r => r != null && Short(r.ActionId,200) &&
            (r.Sense == null || Short(r.Sense,40)) && (r.ItemId == null || Short(r.ItemId,200)) &&
            (r.RestoreItemId == null || Short(r.RestoreItemId,200)) &&
            (r.BlockedCondition == null || r.ItemId != null && Short(r.BlockedCondition,60)) &&
            Conditions(r.BlockedBy) && (r.Sense != null || r.ItemId != null || r.RestoreItemId != null || r.BlockedBy.Count > 0)) &&
        Requirements.DistinctBy(r => r.ActionId).Count() == Requirements.Count &&
        (Laws==null || WorldLaws.Valid(Laws)) &&
        (Body==null || Embodiment.Valid(Body)) &&
        (Contexts != null || Opportunities != null || Narrative is { Count:>0 } || Body!=null || Reality != null || Laws != null || Social != null || HasDevelopment || Senses != null || WitnessSenses.Count + Perceptions.Count + OutOfReach.Count +
            Exposures.Count + Routes.Count + Requirements.Count > 0);

    private static bool Short(string? value,int limit) => !string.IsNullOrWhiteSpace(value) && value.Length <= limit &&
        value == value.Trim() && !value.Any(char.IsControl);
    private static bool Names(IReadOnlyList<string>? values,int limit,int size) =>
        values != null && values.Count <= limit && values.All(v => Short(v,size)) &&
        values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == values.Count;
    private static bool Conditions(IReadOnlyList<string>? values) =>
        values != null && Names(values,8,12) && values.All(EnvironmentCondition.KnownKind);
}
