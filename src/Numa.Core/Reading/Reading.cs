using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed record Reading
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public ReaderPreference Preference { get; init; }
    // Bounded passage reads supply only the sensory changes from outside
    // their window. Real turns and save validation still use the full journal.
    [JsonIgnore]
    public IReadOnlyList<ReadingEnvironmentChange>? MediaChanges { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VolumeOrigin? PreviousVolume { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string,string>? ItemConditions { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EnvironmentCondition? Environment { get; init; }
    public Guid Id { get; init; }
    public string BookId { get; init; } = "";
    public string Edition { get; init; } = "";
    public string? ScenarioId { get; init; }
    public string SceneId { get; init; } = "";
    public int Minute { get; init; }
    public int Revision { get; init; }
    public List<string> Facts { get; init; } = [];
    public List<PersonalItem> PersonalItems { get; init; } = [];
    public List<CharacterMemory> CharacterMemories { get; init; } = [];
    public List<CharacterBelief> CharacterBeliefs { get; init; } = [];
    public List<CharacterTrait> CharacterTraits { get; init; } = [];
    // Private, reading-specific playtest settings. Like display preferences these
    // can change between turns without rewriting any recorded outcome.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ProfilePoint>? ProfileEdits { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ProfileInfluence>? ProfileInfluences { get; init; }
    // A background assessment can arrive after this turn was journalled.
    // Only the next turn may carry it into the immutable history.
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal CommittedObservation? ProfileObservation { get; init; }
    public List<StoryOccurrence> Events { get; init; } = [];
    public List<CharacterDevelopment> DevelopmentHistory { get; init; } = [];
    public List<SocialChange> SocialHistory { get; init; } = [];
    public List<CharacterExperience> ExperienceHistory { get; init; } = [];
    public List<ReaderDirective> Directives { get; init; } = [];
    public List<ClockEntry> ClockHistory { get; init; } = [];
    public List<ConceptChange> Concepts { get; init; } = [];
    public List<BodyState> BodyHistory { get; init; } = [];
    public List<ReadingCorrection> Corrections { get; init; } = [];
    public List<WorldAddition> Additions { get; init; } = [];
    public List<WorldStudy> Studies { get; init; } = [];
    public List<WorldEvent> WorldHistory { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReadingBranch? Branch { get; init; }
    public List<SituationRecord> SituationHistory { get; init; } = [];
    public List<ArcProgress> Progress { get; init; } = [];
    public List<Turn> Turns { get; init; } = [];
}

public sealed record ReadingEnvironmentChange(int Revision, bool ChangesEnvironment,
    EnvironmentCondition? Environment, IReadOnlyDictionary<string,string?>? Conditions)
{
    public static IEnumerable<ReadingEnvironmentChange> FromTurns(IEnumerable<Turn> turns) =>
        turns.Where(turn => turn.ActionId == StoryEnvironment.ActionId || turn.ConditionChanges is { Count: > 0 })
            .Select(turn => new ReadingEnvironmentChange(turn.Revision, turn.ActionId == StoryEnvironment.ActionId,
                turn.Environment, turn.ConditionChanges));
}

public sealed record PersonalItem(Guid Id, string Name, string? HolderId, string OriginSceneId, string? Container = null, string? OriginalOwnerId = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CarrierId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int AttachedAt { get; init; }
    public ItemPlacement? Placement { get; init; }
    public string? OriginSurface { get; init; }
    public string? LentBy { get; init; }
    public string? SourceId { get; init; }
    public int? AcquiredMinute { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Consumed { get; init; }
}

public sealed record ItemPlacement(string PlaceId, string Surface, string Preposition);
public sealed record CharacterMemory(string CharacterId, string SubjectId, string Kind, string Item, string SceneId, int Revision, string? SubjectName = null,
    Guid? ItemId = null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReportedSpeech { get; init; }
    // Older accepted apologies settled all preceding attempts for this pair.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RepairedAttemptRevision { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SearchObservation? Search { get; init; }
    // Older readings have no delivery metadata. Their saved prose remains intact.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BackgroundDelivery { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Confidential { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EvidenceSource { get; init; }
    // Strictly internal route metadata, never a list of names known to
    // the listener. Preserve it in saves for cycle checks after a reload.
    [JsonInclude,JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal IReadOnlyList<string>? RelayPath { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EvidenceVersion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool InCompany { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ObservedAt { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReceivedAt { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ValidUntil { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LocationBound { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PaidDaysPerWeek { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? AddressedTo { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ConceptOrigin { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Language { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Emotion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Fixture { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TriggerActionId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FollowedUp { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Topic { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EventId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReportedBy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Change { get; init; }
}
// Old saves recorded explicit opt-ins. Absence and those entries now both
// mean on, so a new opt-out has its own unambiguous representation.
public sealed record ProfileInfluence(string ActorId, string? TargetId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Disabled = false);
public sealed record CharacterBelief(string CharacterId, string SubjectId, string Kind, int Strength, string? Description = null);
public sealed record CharacterTrait(string CharacterId, string SubjectId, string Kind, int Value, string? Description = null);

public sealed record Turn
{
    // A completed sensory observation may repeat a known detail, in which
    // case the character's memory deliberately has no second entry.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ObservedSurroundings { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReportedSpeech { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InteriorReceipt? Interior { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WearReceipt? Wear { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ParticipationReceipt? Participation { get; init; }
    // The full canonical passage at FromSceneId was displayed to this
    // viewpoint before the turn. A visit alone cannot establish that.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ObservedPassage { get; init; }
    // Bits refer to the bounded perspective list in this edition's origin
    // scene. A later identity change cannot rewrite who was present then.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ushort ObservedPerspectives { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ConversationStarter? Starter { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResponseTrace? Response { get; init; }
    // The particular witnessed reply that made this selected offer
    // available. Older readings do not have this optional receipt.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? OfferRevision { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ContinuationOf { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExchangeAssessment? ObservedExchange { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ConductAssessment? ObservedConduct { get; init; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal IReadOnlyList<ObserverOutlook>? ObserverOutlooks { get; init; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal CommittedObservation? PriorProfileObservation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReviewKey { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReviewFocus { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Rehearsal? Rehearsal { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DecisionComparison? Comparison { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Typed { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TurnAudit? Audit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LawAttempt? Attempt { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string,string?>? ConditionChanges { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EnvironmentCondition? Environment { get; init; }
    public int Revision { get; init; }
    public int Minute { get; init; }
    public string FromSceneId { get; init; } = "";
    public string SceneId { get; init; } = "";
    public string Location { get; init; } = "";
    public string ActionId { get; init; } = "";
    public string Label { get; init; } = "";
    public string Passage { get; init; } = "";
    public List<SpokenSpan>? Speech { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Topic { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Offered { get; init; }
}
