using System.Text.Json.Serialization;

namespace Numa.Core;

// Keys are scoped to one observer. The edition supplies all names, evidence,
// wording, interests and responses. No category determines a person's abilities.
public sealed record ExperienceRequirement(string Key,string State);
public sealed record ExperienceGate(string ActionId,ExperienceRequirement Requires);

public sealed record IdentityRule(string ObserverId,string SubjectId,string Name,string Mode)
{
    public ExperienceRequirement? When { get; init; }
    public IReadOnlyList<string> Aliases { get; init; } = [];
}

public sealed record Impression(string Key,string ObserverId,string Kind,string Text)
{
    // A reference uses the original observation, including its age and attribution.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? CarryFrom { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? SupersedesKey { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginId { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginLabel { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginKey { get; init; }
    public string? ActionId { get; init; }
    public string? Sense { get; init; }
    public int? RetentionMinutes { get; init; }
    public string? Interpretation { get; init; }
    public string? CorrectionKey { get; init; }
    public bool Shareable { get; init; }
}

public sealed record Deduction(string Key,string ActorId,IReadOnlyList<string> Clues,string Hypothesis,string Conclusion)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DeductionDiscussion? Discussion { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<IReadOnlyList<string>>? AlternativeClues { get; init; }
    public string? ContraryClue { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? AlternativeContraryClues { get; init; }
    public string? Refutation { get; init; }

    internal IEnumerable<IReadOnlyList<string>> Routes => (AlternativeClues ?? []).Prepend(Clues);
    internal IEnumerable<string> ContraryClues => ContraryClue is { } primary ?
        (AlternativeContraryClues ?? []).Prepend(primary) : [];
}

public sealed record ReasoningStyle(string ActorId,string Approach,string Speech)
{
    public int EvidenceNeeded { get; init; } = 2;
    public string? BiasClue { get; init; }
    public string? FavouredHypothesis { get; init; }
    public IReadOnlyList<string> EmotionalVocabulary { get; init; } = [];
    public int Caution { get; init; }
}

public sealed record DispositionRule(string Key,string ActorId,string Kind,string Quiet,string Strong)
{
    public int Initial { get; init; }
    public int Threshold { get; init; } = 2;
    public int? DecayMinutes { get; init; }
    public IReadOnlyList<Experience> Experiences { get; init; } = [];
    public string? Stimulus { get; init; }
}

public sealed record GroupRule(string Key,string Interest,IReadOnlyList<string> Members,string SupportKey,
    int Quorum,string Agreed,string Divided);

public sealed record ReportLink(string Key,string FromId,string ToId,int Delay,string Report)
{
    public string? AboutId { get; init; }
    public int Reputation { get; init; }
}

public sealed record ConversationSubtext(string Conversation,string Intention,string Cue)
{
    // The local observer's impression is earned only when this cue is delivered.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Observation { get; init; }
    public ExperienceRequirement? When { get; init; }
    public string Sense { get; init; } = "sight";
}

public sealed record EncounterChange(string Key,string ActorId,string Kind,string Description)
{
    public string? ActionId { get; init; }
    public int? AfterMinutes { get; init; }
    public string Sense { get; init; } = "sight";
    public bool Repeat { get; init; }
}

public sealed record CharacterRealityRules
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Investigation>? Investigations { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Calculation>? Calculations { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CompoundClaim>? Claims { get; init; }
    public IReadOnlyList<IdentityRule> Identities { get; init; } = [];
    public IReadOnlyList<Impression> Impressions { get; init; } = [];
    public IReadOnlyList<Deduction> Deductions { get; init; } = [];
    public IReadOnlyList<ReasoningStyle> Reasoning { get; init; } = [];
    public IReadOnlyList<DispositionRule> Dispositions { get; init; } = [];
    public IReadOnlyList<GroupRule> Groups { get; init; } = [];
    public IReadOnlyList<ReportLink> Reports { get; init; } = [];
    public IReadOnlyList<ConversationSubtext> Subtext { get; init; } = [];
    public IReadOnlyList<EncounterChange> Encounters { get; init; } = [];
    public IReadOnlyList<ExperienceGate> Gates { get; init; } = [];
}

// A receipt records the observer, source and time of a belief. It never writes
// to the book's facts. Earlier receipts survive revision changes and forgetting.
public sealed record CharacterExperience(int Revision,int Minute,string SceneId,string ActorId,string Key,
    string Kind,string State,string? Detail)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ReplacedBy { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginId { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginLabel { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginKey { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ReportedBy { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Number { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Minimum { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Maximum { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Estimate { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? SubjectId { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Aliases { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? SourceRevision { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int Level { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? Expires { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Shareable { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int Hops { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ThreadRecord? Narrative { get; init; }
}
