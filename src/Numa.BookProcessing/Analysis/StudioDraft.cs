using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.BookStudio;

public sealed record StudioEvidence(string ParagraphId, string Quote);

public sealed record SettingProfile(string Period, string Place, List<string> Constraints,
    List<string> ExcludedTerms, List<StudioEvidence> Evidence);

public sealed record CastProfile(string Id, string Name, List<string> Aliases, string PublicDescription,
    string Motivation, string PrivateProfile, List<StudioEvidence> Evidence)
{
    public string? PickerRole { get; init; }
    public bool IntroductionReviewed { get; init; }
    public Numa.Web.Services.CharacterIntro? SuggestedIntroduction { get; init; }
    public string? AnalysisKey { get; init; }
    public List<StudioEvidence> CastObservations { get; init; } = [];
    // Private authoring material. A phase is grounded in the source at this point in the route.
    public List<ProfilePhase> Phases { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CitedReadingVoice? ReadingVoice { get; init; }
    // Source descriptions stay in the editorial dossier. Only currently established
    // means of communication are needed for running a particular encounter.
    public List<CitedCharacterDetail> CharacterDetails { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CharacterStudy? Study { get; init; }
    public List<CitedCommunication> Communication { get; init; } = [];
}
public sealed record CitedReadingVoice(ReadingVoice Profile, StudioEvidence Evidence);
public sealed record CitedCharacterDetail(string Label, string Value, StudioEvidence Evidence);
public sealed record CitedCommunication(CommunicationProfile Profile, StudioEvidence Evidence, bool EncounterOnly = false);
public sealed record ProfilePhase(int Chapter, string Disposition, StudioEvidence Evidence)
{
    public CharacterOutlook? Outlook { get; init; }
}

public sealed record CharacterOutlook(string? Objective = null, string? Intention = null, string? Habit = null,
    string? Boundary = null, string? Secret = null, string? Commitment = null)
{
    internal bool IsValid => Fields().All(value => value is null || StudioSource.Short(value,220));

    internal IEnumerable<string?> Fields() => [Objective, Intention, Habit, Boundary, Secret, Commitment];
}

// A "prop" can be picked up here. Use "object" for fixed furnishings, guarded possessions,
// or evidence whose acquisition requires an authored choice.
public sealed record SceneDetail(string Kind, string Name, string Description, string Basis, List<StudioEvidence> Evidence)
{
    public string? InitialSurface { get; init; }
    public string? PlacedItemId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlacementAlternative? WhenAbsent { get; init; }
}

public sealed record PlacementAlternative(StudioEvidence Evidence, string Text);

// Optional fiction proposed for a character route. Both citations live on
// the originating decision, never on the source narrator's closing passage.
public sealed record CitedEnding(string Label, string Outcome, string Title, string Passage);

public sealed record SceneChoice(string Label, string Outcome, string Knowledge, string? RelationshipTo,
    string? RelationshipState, string CallbackLabel, string CallbackOutcome)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ActionHearing? Hearing { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CitedEnding? AlternateEnding { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StudioEvidence? ChoiceEvidence { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public KnowledgeRequirement? KnowledgeRequires { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Inspection? Inspection { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GoalMethod? Method { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Discretion? Discretion { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CarrierOperation? Carrier { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TeamOperation? Team { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TeamRequirement? TeamRequires { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ParticipationDecision? Participation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ParticipationRequirement? ParticipationRequires { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<MotiveCue>? Motives { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MessageOperation? Message { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MessageRequirement? MessageRequires { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DocumentOperation? Document { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DisclosureRequirement? DisclosureRequires { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EpisodeIntent? Episode { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlanForecast? Forecast { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ReaderPhrase>? Phrasings { get; init; }
    // A prepared social alternative can be tried once while the original encounter remains open.
    public bool OptionalInteraction { get; init; }
    public bool Local { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool RecoveredFromReview { get; init; }
    public string? CallbackSubject { get; init; }
    public SceneCallbackTarget? CallbackTarget { get; init; }
    public ItemExchange? Exchange { get; init; }
    public CitedHandoff? Handoff { get; init; }
    public CitedHandoff? CallbackHandoff { get; init; }
    public PossessionGuard? Held { get; init; }
    public ObjectRequirement? Object { get; init; }
    public int? TargetOrder { get; init; }
    public int Minutes { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ActionTiming? Timing { get; init; }
    public string? Topic { get; init; }
    public bool Quiet { get; init; }
    public IReadOnlyList<string> Requires { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Forbids { get; init; } = Array.Empty<string>();
    public CharacterAccount? Account { get; init; }
    public AccountRequirement? BeliefRequires { get; init; }
    public IReadOnlyList<ArcChange> ArcChanges { get; init; } = Array.Empty<ArcChange>();
    public IReadOnlyList<ArcRequirement> ArcRequires { get; init; } = Array.Empty<ArcRequirement>();
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SituationChange>? SituationChanges { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SituationRequirement>? SituationRequires { get; init; }
    public CitedEmotionalReaction? EmotionalReaction { get; init; }
}
public sealed record SceneCallbackTarget(int Order, StudioEvidence Evidence);

public sealed record CitedPossession(string Id, string Name, string HolderId, StudioEvidence Evidence)
{
    public string Basis { get; init; } = "source";
}
public sealed record CitedStorage(string Name, StudioEvidence Evidence);
public sealed record CitedLocationClaim(string ItemId, string Surface, StudioEvidence Evidence, string Alternative);
public sealed record CitedCapabilities(ViewpointCapabilities Profile, string Basis, StudioEvidence Evidence);
public sealed record CitedItemUse(SceneItemUse Use, string Basis, StudioEvidence Evidence);
public sealed record CitedMapPlace(MapPlace Place, StudioEvidence Evidence, int GeoNamesId);

public sealed record ParticipationProof(StudioEvidence Anchor, bool AddedPresence)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FromExchange { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FromSignal { get; init; }
}
public sealed record SceneParticipant(string PersonId, bool ObservesActions, Numa.Core.CharacterAgency? Agency, List<StudioEvidence> Evidence)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ParticipationProof? ImportedRole { get; init; }
    public string? SpeechCue { get; init; }
    public bool HearsSpeech { get; init; }
    public bool CanConverse { get; init; }
}

public sealed record AdaptedScene(int Order, int Chapter, string Viewpoint, string Title, string Location, string Passage,
    List<string> Present, List<string> Traits, List<StudioEvidence> Evidence, List<SceneDetail> Details, List<SceneChoice> Choices)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ContentNotice? ContentNotice { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public EditorialDirection? Direction { get; init; }
    public List<SocialNote>? SocialNotes { get; init; }
    public string? InterventionAfter { get; init; }
    public string? InterventionQuote { get; init; }
    public List<SpokenQuote> Speech { get; init; } = [];
    public PreparedExploration? Exploration { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PreparedExploration? AdditionalExploration { get; init; }
    public List<SceneParticipant> Participants { get; init; } = [];
    public string? Ambience { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PassageSound>? PassageSounds { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SceneMedia? Media { get; init; }
    public string? PlaceId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CitedMapPlace? MapPlace { get; init; }
    public string? EncounterId { get; init; }
    public List<string> Surfaces { get; init; } = [];
    public List<string> Containers { get; init; } = [];
    public Dictionary<string, int> StorageLimits { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<CitedStorage> StorageEvidence { get; init; } = [];
    public List<CitedLocationClaim> LocationClaims { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SituationChange>? SituationChanges { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CitedSituation>? SituationEvidence { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CitedCapabilities? Capabilities { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CitedItemUse>? ItemUses { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CitedSceneWorld? World { get; init; }
    public bool WorldPrepared { get; init; }
    public string? WorldPreparationNote { get; init; }
    public List<CitedPossession> Possessions { get; init; } = [];
    // Source-only context for full-book authoring. Never copied into the runtime edition.
    public string? SourceContext { get; init; }
    public bool RoleEnriched { get; init; }
    public List<string> ReviewFindings { get; init; } = [];
}

public sealed record StudioDraft(SettingProfile Setting, List<CastProfile> Cast, List<AdaptedScene> Scenes)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AuthorPolicy? AuthorPolicy { get; init; }
    // Editorial evidence belongs to the source draft. It grants no facts to a reading.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LiteraryReading? Literary { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CausalStudy? Causality { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public EditorialRouting? Routing { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DecisionDevelopment? DecisionReview { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ConsequencePlanReview? ConsequencePlans { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public InitiativeStudy? Initiatives { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AmbitionStudy? Ambitions { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public GroupStudy? Groups { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DirectionStudy? Direction { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SpecialistStudy? Specialists { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SpecialistStudy? ThemeStudy { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public BenchmarkReview? BenchmarkReview { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HistoryPreparation? Histories { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    internal CastIdentityReview? CastIdentities { get; init; }
    public IReadOnlyList<ApprovedResponse> ApprovedResponses { get; init; } = [];
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ApprovedExpansion>? ApprovedExpansions { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PrivateDecision>? PrivateDecisions { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ReviewedExchange>? Exchanges { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ReviewedVoice>? ConversationVoices { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ApprovedTreatment>? ApprovedTreatments { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ApprovedConversation>? ApprovedConversations { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ApprovedReply>? ApprovedReplies { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ReviewedSpeakers>? SpeakerReviews { get; init; }
    public CastReview? CastReview { get; init; }
    public List<PairedRouteProposal> PairedRoutes { get; init; } = [];
    public VolumeLinks? Volumes { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StoryCalendar? Calendar { get; init; }
    public bool ReunionsPrepared { get; init; }
    public int ReunionReviewVersion { get; init; }
    public int SourceReviewVersion { get; init; }
    public List<CitedHandoff> SourceHandoffs { get; init; } = [];
    public List<WorldVariation> WorldVariations { get; init; } = [];
    public List<StoryEventRule> EventRules { get; init; } = [];
    public List<SituationDefinition> Situations { get; init; } = [];
    public List<FactDefinition> Facts { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ObservationRule>? Observations { get; init; }
    public List<PhysicalItemDefinition> PhysicalItems { get; init; } = [];
    public List<ManuscriptThread> Threads { get; init; } = [];
    public ManuscriptVoice? Voice { get; init; }
    public StudioVoiceAnalysis? VoiceAnalysis { get; init; }
    // Complete-source editions additionally retain the originally imported text in chapter order.
    public bool IncludesCompleteSource { get; init; }
}
