using System.Text.Json;
using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed class BookEdition
{
    public const int SimulationFormat = 29;
    public const int HistoryFormat = 30;
    public const int LiteraryFormat = 31;
    public const int BehaviorFormat = 32;
    public const int PerspectiveFormat = 33;
    public const int InfluenceFormat = 34;
    public const int OutlookFormat = 35;
    public const int AgencyFormat = 36;
    public const int SocietyFormat = 37;
    public const int PsychologyFormat = 38;
    public const int FutureFormat = 39;
    public const int ResumptionFormat = 40;
    public const int AmbitionFormat = 41;
    public const int DevelopmentFormat = 42;
    public const int CircleFormat = 43;
    public const int NetworkFormat = 44;
    public const int RelationshipOutlookFormat = 45;
    public const int EncounterFormat = 46;
    public const int ThematicFormat = 47;
    public const int ThematicDevelopmentFormat = 48;
    public const int MotiveFormat = 49;
    public const int ExpansionFormat = 50;
    public const int TreatmentFormat = 51;
    public const int ExpectationFormat = 52;
    public const int SubtextFormat = 53;
    public const int PerceptionFormat = 54;
    public const int AttentionFormat = 55;
    public const int AdaptationFormat = 56;
    public const int ExchangeFormat = 57;
    public const int DeliberationFormat = 58;
    public const int MediaStateFormat = 59;
    public const int AuthorPolicyFormat = 60;
    public const int LegacyFormat = 61;
    public const int EventRuleLimit = 512;
    private static readonly JsonSerializerOptions PackageJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false
    };

    internal Dictionary<string,(string Fact,string Topic,string Detail,int From)> Inspections { get; }=new(StringComparer.Ordinal);
    internal Dictionary<string,WalkStop> WalkStops { get; }=new(StringComparer.Ordinal);
    public string Id { get; init; } = "";
    public int FormatVersion { get; init; } = 1;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AuthorPolicy? AuthorPolicy { get; init; }
    [JsonIgnore] public bool AdultReading { get; internal set; }
    [JsonIgnore] public bool HasExpansions { get; internal set; }
    [JsonIgnore] public bool HasTreatments { get; internal set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CharacterResponse>? Responses { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ConversationVoice>? ConversationVoices { get; init; }
    internal ResponseIndex? ResponseIndex { get; set; }
    internal IReadOnlySet<(string Scene,string Action)> PersonalSignals { get; set; } =
        new HashSet<(string,string)>();
    // Authoring trials share the validated scenes, facts and rules. Only a
    // temporary response index changes. No package is built or saved.
    internal BookEdition WithTrialResponse(CharacterResponse response)
    {
        var index=ResponseIndex.Bind(this,[..Responses ?? [],response],Math.Max(FormatVersion,ThematicFormat));
        var view=(BookEdition)MemberwiseClone();
        view.ResponseIndex=index;
        return view;
    }
    internal EncounterIndex Encounters { get; set; } = new();
    internal ContinuationIndex? Continuations { get; private set; }
    internal IReadOnlyDictionary<(string Scene, string Action), VisibleAction> VisibleActions { get; private set; }
        = new Dictionary<(string, string), VisibleAction>();

    // Server-only citation coordinates. No editorial excerpt enters an edition or a save.
    internal ILookup<(string Scene, string? Action), BehaviorPattern> BehaviorPatterns { get; private set; } =
        Array.Empty<BehaviorPattern>().ToLookup(p => (p.SceneId, p.ActionId));

    internal DialogueRegister Register { get; private set; } = DialogueRegister.Empty;

    public bool HasBehaviorEvidence(string sceneId) => BehaviorPatterns.Contains((sceneId, null));

    public BookEdition WithBehaviorPatterns(IReadOnlyList<BehaviorPattern> patterns)
    {
        if (patterns.Count == 0) return this;
        var view = (BookEdition)MemberwiseClone();
        if (patterns.Any(p => p.Kind is "speech" or "question" or "reply"))
            view.Register = DialogueRegister.Compile(this, patterns);
        view.BehaviorPatterns = BehaviorPatterns.SelectMany(g => g).Concat(patterns).Distinct()
            .OrderByDescending(p => p.Start).ToLookup(p => (p.SceneId, p.ActionId));
        return view;
    }

    public BookEdition WithVisibleActions(IReadOnlyList<VisibleAction> entries)
    {
        var view = (BookEdition)MemberwiseClone();
        view.VisibleActions = ActionSight.Index(this, entries);
        return view;
    }

    public BookEdition WithContinuations(IReadOnlyList<StoryContinuation> choices)
    {
        var view = (BookEdition)MemberwiseClone();
        view.Continuations = new(this, choices);
        return view;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ObservationRule>? Observations { get; init; }
    internal IReadOnlyDictionary<string,ObservationRule> ObservationByFact { get; set; } =
        new Dictionary<string,ObservationRule>(StringComparer.Ordinal);
    internal bool HasMessages { get; set; }
    public string Edition { get; init; } = "";
    public string Title { get; init; } = "";
    public string Author { get; init; } = "";
    public string Description { get; init; } = "";
    public string Cover { get; init; } = "";
    public string StartScene { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? SoundFiles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string,string>? Pronunciations { get; init; }
    internal IReadOnlyDictionary<StoryRecording,string> Recordings { get; set; } =
        new Dictionary<StoryRecording,string>();
    public string? SoundFile(string cue, int chapter) =>
        Recordings.GetValueOrDefault(new(cue,chapter)) ?? Recordings.GetValueOrDefault(new(cue,null));
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VolumeLinks? Volumes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StoryCalendar? Calendar { get; init; }
    internal ScheduleIndex? Schedules { get; set; }
    public bool AllowIncidentalItems { get; init; }
    public NarrativeStyle? NarrativeStyle { get; init; }
    public IncidentalPolicy? IncidentalPolicy { get; init; }
    public List<Scenario> Scenarios { get; init; } = [];
    public List<FactDefinition> Facts { get; init; } = [];
    internal IReadOnlyDictionary<string, FactDefinition> FactsById { get; set; } =
        new Dictionary<string, FactDefinition>(StringComparer.Ordinal);
    public List<Scene> Scenes { get; init; } = [];
    public List<ActionRule> Rules { get; init; } = [];
    internal IReadOnlyDictionary<string, ActionRule> RulesByAction { get; set; } =
        new Dictionary<string, ActionRule>(StringComparer.Ordinal);
    public List<StoryArc> Arcs { get; init; } = [];
    public List<StoryCharacter> Characters { get; init; } = [];
    // The local profile editor can address a documented character even
    // when the publication offers no playable role for that person.
    [JsonIgnore] public IReadOnlyDictionary<string,string> ProfileCastNames { get; private set; }
        = new Dictionary<string,string>();

    public BookEdition WithProfileCast(IReadOnlyDictionary<string,string> names)
    {
        var view = (BookEdition)MemberwiseClone();
        view.ProfileCastNames = names;
        return view;
    }
    // Only the server-side profile view carries editorial evidence. It shares the
    // validated edition indexes without changing the catalog or package.
    // Even an empty initial assessment can learn from the reading.
    [JsonIgnore] internal bool ProfileReasoning { get; private set; }
    [JsonIgnore] internal ProfileIdentityIndex ProfileIdentities { get; private set; } = ProfileIdentityIndex.Empty;

    // The private profile view learns when a role changes hands. Story
    // permissions, contacts, names and the published edition do not change.
    public BookEdition WithProfileIdentities(IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> roles)
    {
        if (roles.Count == 0) return this;
        var view = (BookEdition)MemberwiseClone();
        view.ProfileIdentities = new(roles);
        return view;
    }

    [JsonIgnore]
    public ILookup<(string Actor, string? Target, string Trait), ProfilePoint> ProfileBaseline { get; internal set; }
        = Array.Empty<ProfilePoint>().ToLookup(p => (p.ActorId, p.TargetId, p.Trait));

    [JsonIgnore]
    public ILookup<(string Actor, string? Target, string Trait), ProfilePoint> ProfileAuthors { get; private set; }
        = Array.Empty<ProfilePoint>().ToLookup(p => (p.ActorId, p.TargetId, p.Trait));

    private IReadOnlyDictionary<string, IReadOnlyList<ScenePerson>>? reviewedContacts;
    private IReadOnlyDictionary<string,IReadOnlyDictionary<string,IReadOnlyList<string>>>? contactLimits;

    public BookEdition WithContactLimits(IReadOnlyDictionary<string,IReadOnlyDictionary<string,IReadOnlyList<string>>> limits)
    {
        if (limits.Count == 0) return this;
        var view = (BookEdition)MemberwiseClone();
        view.contactLimits = limits;
        view.ApplyReviewedContacts();
        return view;
    }

    // Install validated contacts only in the reading index. The published
    // scene list, package and catalog remain intact.
    public BookEdition WithReviewedContacts(IReadOnlyDictionary<string, IReadOnlyList<ScenePerson>> additions)
    {
        if (additions.Count == 0) return this;
        var view = (BookEdition)MemberwiseClone();
        view.reviewedContacts = additions;
        view.ApplyReviewedContacts();
        return view;
    }

    private void ApplyReviewedContacts()
    {
        if (reviewedContacts == null && contactLimits == null) return;
        var scenes = Scenes.ToDictionary(s => s.Id, StringComparer.Ordinal);
        if (reviewedContacts != null)
        foreach (var (id, contacts) in reviewedContacts)
        {
            if (!scenes.TryGetValue(id, out var scene) || scene.Ending || scene.Interventions.Count != 0 ||
                scene.ReplyReturn != null || scene.ViewpointId == "source-narrator" || PovChoices.IsPicker(this, scene))
                throw new InvalidDataException("A reviewed contact requires an eligible role scene.");
            scenes[id] = scene.WithContacts(contacts);
        }
        if (contactLimits != null)
            foreach (var (id, limits) in contactLimits)
                scenes[id] = scenes[id].WithDepartures(limits);
        ScenesById = scenes;
    }

    internal ILookup<string, ProfilePoint> ProfileSteps { get; private set; } =
        Array.Empty<ProfilePoint>().ToLookup(p => p.SceneId!);

    public BookEdition WithProfileBaseline(IReadOnlyList<ProfilePoint> points)
    {
        var view = (BookEdition)MemberwiseClone();
        view.ProfileReasoning = true;
        view.ProfileBaseline = points.OrderBy(p => p.Chapter).ThenBy(p => p.Minute)
            .ToLookup(p => (p.ActorId, p.TargetId, p.CatalogTrait));
        view.ProfileSteps = points.Where(p => p.Step && p.SceneId != null && p.TargetId == null &&
                ProfileCharacteristic.Find(p.Trait)?.Group is "Body" or "Feelings")
            .OrderBy(p => p.Minute).ToLookup(p => p.SceneId!, StringComparer.Ordinal);
        return view;
    }

    public BookEdition WithAuthorProfiles(IReadOnlyList<ProfilePoint> points)
    {
        var view = (BookEdition)MemberwiseClone();
        view.ProfileAuthors = points.OrderBy(p => p.Chapter).ThenBy(p => p.Minute)
            .ToLookup(p => (p.ActorId, p.TargetId, p.CatalogTrait));
        return view;
    }
    public List<StoryEventRule> EventRules { get; init; } = [];
    internal ILookup<string,StoryEventRule> Plans { get; set; } = Array.Empty<StoryEventRule>().ToLookup(p => "");
    public List<SituationDefinition> Situations { get; init; } = [];
    internal IReadOnlyDictionary<string,SituationDefinition> SituationsById { get; set; } =
        new Dictionary<string,SituationDefinition>(StringComparer.Ordinal);
    public List<PhysicalItemDefinition> PhysicalItems { get; init; } = [];
    internal IReadOnlyDictionary<string, PhysicalItemDefinition> ItemTypes { get; set; } =
        new Dictionary<string, PhysicalItemDefinition>(StringComparer.OrdinalIgnoreCase);
    internal IReadOnlyDictionary<string, StoryEventRule> EventsById { get; set; } = new Dictionary<string, StoryEventRule>();
    internal AmbitionIndex? Ambitions { get; set; }
    internal IReadOnlyDictionary<string,StoryEventRule> ResumedInquiries { get; set; } =
        new Dictionary<string,StoryEventRule>();
    internal ILookup<string,StoryEventRule> SituationTriggers { get; set; } = Array.Empty<StoryEventRule>().ToLookup(r=>r.Id);
    internal ILookup<string,StoryEventRule> EventChildren { get; set; } = Array.Empty<StoryEventRule>().ToLookup(r=>r.Id);
    internal ILookup<string,string> RelayTopics { get; set; } = Array.Empty<string>().ToLookup(_ => "");
    internal ILookup<string, (StoryEventRule Rule, EventDiscovery Discovery)> Discoveries { get; set; } =
        Array.Empty<(StoryEventRule Rule, EventDiscovery Discovery)>().ToLookup(p => "");
    internal ILookup<(string, string), StoryEventRule> EventOpportunities { get; set; } =
        Array.Empty<StoryEventRule>().ToLookup(p => ("",""));
    internal ILookup<StoryTrigger, PredictionKey>? PredictionObservers { get; set; }
    internal ILookup<StoryTrigger, MotiveCue>? MotiveObservers { get; set; }
    internal ILookup<(string, string), StoryEventRule> EventTriggers { get; set; } =
        Array.Empty<StoryEventRule>().ToLookup(p => ("",""));
    internal ILookup<string, StoryEventRule> EventEntries { get; set; } =
        Array.Empty<StoryEventRule>().ToLookup(p => "");
    internal IReadOnlyDictionary<string, string[]> ExclusiveFacts { get; set; } = new Dictionary<string, string[]>();
    internal IReadOnlyDictionary<string, Scene> ScenesById { get; set; } = new Dictionary<string, Scene>();
    internal ILookup<int,Scene>? Chapters { get; set; }
    internal IReadOnlyDictionary<string,StoryCharacter>? CastById { get; set; }
    public Scene? FindScene(string id) => ScenesById.Count == 0 ? Scenes.Find(s=>s.Id==id) : ScenesById.GetValueOrDefault(id);
    internal IReadOnlyDictionary<string, FactDefinition> FixtureFacts { get; set; } = new Dictionary<string, FactDefinition>();
    internal ILookup<string,PassageSafety.IndexedFact> DisclosureIndex { get; set; } = PassageSafety.Index([]);
    internal ILookup<string,string> PrivateTraits { get; set; } = Array.Empty<string>().ToLookup(t => t);
    internal IReadOnlyDictionary<(string Scene, string Action), EmotionalEffect> EmotionalEffects { get; set; } =
        new Dictionary<(string, string), EmotionalEffect>();
    internal ILookup<string, AnchoredBeat>? BeatIndex { get; set; }

    public IEnumerable<string> PublicImages() => Scenes.Select(s => s.Image).Append(Cover)
        .Concat(ReviewedImages().Select(image => image.File))
        .Concat(Characters.Select(c => c.Portrait))
        .Concat(Scenes.Select(s => s.ViewpointPortrait))
        .Concat(Scenes.SelectMany(s => s.People).Select(p => p.Portrait))
        .Concat(Scenes.SelectMany(s => s.Speakers).Select(p => p.Portrait))
        .OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    public IEnumerable<ReviewedImage> ReviewedImages() => Scenes.SelectMany(s => s.Media?.Images ?? [])
        .Concat(Scenes.SelectMany(s => s.Insets ?? []).Select(i => new ReviewedImage(i.File, i.Sha256, [], new())));

    public IEnumerable<(string Name, string File)> PortraitsFor(Scene scene,Reading? state = null)
    {
        if (state!=null) scene=scene.At(state);
        var cast = DialogueCast.For(this,scene);
        foreach (var member in cast)
        {
            var file = state == null ? member.Portrait : DialogueCast.Portrait(scene,state,member.Id,member.Portrait);
            if (file is not null) yield return (member.Name, file);
        }
        if (scene.Id == StartScene || PovChoices.IsPicker(this, scene))
        {
            // A role is visible once the opening actually offers that character as an unconditional choice.
            var destinations = scene.Actions.Where(a => a.Requires.Count == 0 && a.Forbids.Count == 0 &&
                !a.NeedsSituation && a.To is not null)
                .Select(a => a.To).ToHashSet(StringComparer.Ordinal);
            var known = cast.Select(p=>p.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var opening in Scenes.Where(s => destinations.Contains(s.Id)))
            {
                if (!known.Add(opening.ViewpointId) || state!=null && CharacterReality.Masked(scene,state,opening.ViewpointId) ||
                    scene.Canonical.People.Any(p=>p.Id==opening.ViewpointId)) continue;
                var person = DialogueCast.Viewpoint(this,opening);
                if (person?.Portrait is { } portrait) yield return (person.Name,portrait);
            }
        }
    }

    public static BookEdition Load(string jsonFile)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(jsonFile))!;
        if (Path.GetFileName(jsonFile) == "book.json" && File.Exists(Path.Combine(folder, "world.json")))
            return StoryPackage.Load(folder).Book;
        using var file = File.OpenRead(jsonFile);
        var book = Read(file, jsonFile);
        book.Validate();
        return book;
    }

    internal static BookEdition Read(Stream file, string jsonFile)
    {
        BookEdition? book;
        try
        {
            book = JsonSerializer.Deserialize<BookEdition>(file, PackageJson);
        }
        catch (JsonException ex)
        {
            throw new BookValidationException($"Invalid book JSON in {jsonFile}: {ex.Message}", ex);
        }

        if (book is null)
            throw new BookValidationException($"Expected a book object in {jsonFile}.");
        return book;
    }

    public void Validate()
    {
        CharacterProfiles.Bind(this);
        BookValidator.Validate(this);
        ApplyReviewedContacts();
    }
}

public sealed class StoryCharacter
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CommunicationProfile? Communication { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReadingVoice? ReadingVoice { get; init; }
    public string? Portrait { get; init; }
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? PublicDescription { get; init; }
    public List<string> Aliases { get; init; } = [];
    public List<string> ViewpointTraits { get; init; } = [];
}

public sealed class StoryArc
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Kind { get; init; }
    public bool ReaderVisible { get; init; }
    public List<StoryBeat> Beats { get; init; } = [];
}

public sealed class StoryBeat
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public List<string> Scenes { get; init; } = [];
    public List<string> Requires { get; init; } = [];
    public List<string> Forbids { get; init; } = [];
    public string? Evidence { get; init; }
}

public sealed record ArcPosition(string ArcId, string ArcTitle, string BeatId, string BeatTitle, bool ReaderVisible)
{
    public string? Kind { get; init; }
}

internal sealed record AnchoredBeat(string SceneId, StoryBeat Beat, ArcPosition Position);

public sealed class NarrativeStyle
{
    public ManuscriptVoice? Voice { get; init; }
    public string Perspective { get; init; } = "";
    public string Tense { get; init; } = "";
    public string Tone { get; init; } = "";
    public List<string> Guidelines { get; init; } = [];
    public string? PickupTemplate { get; init; }
    public string? StoreTemplate { get; init; }
    public string? GiveTemplate { get; init; }
    public string? PlaceInTemplate { get; init; }
    public string? PlaceOnTemplate { get; init; }
    public string? RetrieveTemplate { get; init; }
}

public sealed record ManuscriptVoice
{
    public string Language { get; init; } = "";
    public string NarrativeStance { get; init; } = "";
    public string Rhythm { get; init; } = "";
    public string Diction { get; init; } = "";
    public string Dialogue { get; init; } = "";
    public string Imagery { get; init; } = "";
    public List<string> Guidance { get; init; } = [];
    public string? PickupTemplate { get; init; }
    public string? StoreTemplate { get; init; }
    public string? GiveTemplate { get; init; }
    public string? PlaceInTemplate { get; init; }
    public string? PlaceOnTemplate { get; init; }
    public string? RetrieveTemplate { get; init; }

    [JsonIgnore]
    public bool IsValid => new[] { Language, NarrativeStance, Rhythm, Diction, Dialogue, Imagery }.All(s => Describes(s,300))
        && Guidance is { Count: <= 8 } && Guidance.All(s => Describes(s,240))
        && Template(PickupTemplate, "{item}") && Template(StoreTemplate, "{item}", "{container}")
        && Template(GiveTemplate, "{item}", "{recipient}") && Template(PlaceInTemplate, "{item}", "{surface}")
        && Template(PlaceOnTemplate, "{item}", "{surface}") && Template(RetrieveTemplate, "{item}", "{surface}");

    private static bool Template(string? text, params string[] fields)
    {
        if (text is null) return true;
        if (!Describes(text,240) || !fields.All(f => text.Contains(f,StringComparison.Ordinal))) return false;
        var remainder = fields.Aggregate(text, (s,field) => s.Replace(field,"",StringComparison.Ordinal));
        return remainder.IndexOfAny(['{','}']) < 0;
    }

    private static bool Describes(string? s, int limit) =>
        !string.IsNullOrWhiteSpace(s) && s.Length <= limit && !s.Any(char.IsControl);
}

public sealed class IncidentalPolicy
{
    public List<string> ProtectedTerms { get; init; } = [];
    public List<string> CommonObjects { get; init; } = [];
    public List<EnvironmentAffordance> Environments { get; init; } = [];
}

public sealed class EnvironmentAffordance
{
    public string Id { get; init; } = "";
    public List<string> Objects { get; init; } = [];
}

public sealed class Scenario
{
    public IReadOnlyList<SituationChange> SituationChanges { get; init; } = [];
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Scene { get; init; } = "";
    public int StartMinute { get; init; }
    public List<string> InitialFacts { get; init; } = [];
}

public sealed class FactDefinition
{
    public string? Fixture { get; init; }
    // Alternative phrasings of this state. These are comparison evidence for
    // the local checker, never examples to send to a reader or provider.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Assertions { get; init; }
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Label { get; init; } = "";
    public bool ReaderVisible { get; init; }
    public List<string> KnownTo { get; init; } = [];
    public RelationshipAspect? Relationship { get; init; }
}

// States sharing the same holder, subject and aspect replace one another.
public sealed record RelationshipAspect(string From, string To, string Aspect);

public sealed partial class Scene
{
    // A committed history is a separate route, even when it shares both a
    // chapter number and a physical location with the original encounter.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HistoryScope { get; init; }
    internal Scene? HistoryOrigin { get; set; }
    [JsonIgnore] public int PresentationChapter => HistoryOrigin?.Chapter ?? Chapter;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SceneWorld? World { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ViewpointCapabilities? Capabilities { get => currentCapabilities ?? field; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SceneItemUse>? ItemUses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CharacterDetail>? CharacterDetails { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, CommunicationProfile>? Communication { get => currentCommunication ?? field; init; }
    internal IReadOnlyDictionary<string, StoryCharacter>? CastProfiles { get; set; }
    internal string? ManuscriptLanguage { get; set; }
    public IReadOnlyList<SituationChange> SituationChanges { get; init; } = [];
    public List<SourceSituation> SourceSituations { get; init; } = [];
    public List<SourceIntervention> Interventions { get; init; } = [];
    public List<SourceHandoff> SourceHandoffs { get; init; } = [];
    public int? SourceEntryOffset { get; set; }
    public List<string> Fixtures { get; init; } = [];
    public List<SceneArrival> Arrivals { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public List<LocationClaim> LocationClaims { get; init; } = [];
    public List<SituationClaim> SituationClaims { get; init; } = [];
    internal IReadOnlyList<PassageClaim> Claims { get; set; } = [];
    public string? ViewpointPortrait { get; init; }
    public List<SceneSpeaker> Speakers { get; init; } = [];
    public List<SpokenSpan> Speech { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? NarratedQuotes { get; init; }
    public string Id { get; init; } = "";
    public string? Ambience { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PassageSound>? PassageSounds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SceneMedia? Media { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PassageInset>? Insets { get; init; }
    public string Title { get; init; } = "";
    public string Location { get; init; } = "";
    public string? PlaceId { get; init; }
    public List<string> Surfaces { get; init; } = [];
    public List<InitialPlacement> InitialPlacements { get; init; } = [];
    public int Chapter { get; init; }
    public string ViewpointId { get; init; } = "protagonist";
    public string? ViewpointName { get; init; }
    public List<string> ViewpointTraits { get; init; } = [];
    public bool AllowIncidentalItems { get; init; }
    public List<string> Environments { get; init; } = [];
    public bool AllowInferredPersonalStorage { get; init; }
    public List<string> IncidentalItems { get; init; } = [];
    public List<ScenePossession> Possessions { get; init; } = [];
    public List<string> Containers { get; init; } = [];
    public Dictionary<string, int> StorageLimits { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ScenePerson> People { get => currentPeople ?? field; init; } = [];
    public string Passage { get; init; } = "";
    public string? Image { get; init; }
    public bool Ending { get; init; }
    public List<StoryAction> Actions { get; init; } = [];
}

public sealed partial class ScenePerson
{
    public string? SpeechCue { get => Masked ? null : field; init; }
    public string? Portrait { get => Masked ? null : field; init; }
    public List<SpokenSpan> PickupSpeech { get; init; } = [];
    public bool CanConverse { get => field || reviewedSpeech; init; }
    public CharacterAgency? Agency { get; init; }
    public string Id { get; init; } = "";
    public string Name { get => displayName ?? field; init; } = "";
    public string? SubjectName { get => subjectName ?? field; init; }
    public List<string> Aliases { get => displayAliases ?? field; init; } = [];
    public List<string> GuardedItems { get; init; } = [];
    public bool NoticesPickup { get; init; }
    public bool ObservesActions { get => field || reviewedSight; init; }
    public bool HearsSpeech { get => field || reviewedHearing; init; }
    public string? PickupReaction { get; init; }
    public string? LaterBehavior { get; init; }
    public string PickupBeliefKind { get; init; } = "guard-belongings";
    public string PickupTraitKind { get; init; } = "guarded";
    public string? PickupBeliefDescription { get; init; }
    public string? PickupTraitDescription { get; init; }
}

public enum FollowUpKind { Monitor, Store, Recall, Dialogue }

public sealed partial class StoryAction
{
    [JsonIgnore] internal string? ReviewKey { get; init; }
    [JsonIgnore] internal int? ReviewFocus { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public KnowledgeRequirement? KnowledgeRequires { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CarrierOperation? Carrier { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TeamOperation? Team { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TeamRequirement? TeamRequires { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<MotiveCue>? Motives { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MessageOperation? Message { get => selectedMessage ?? field; init; }
    private MessageOperation? selectedMessage;
    private string? selectedPassage;
    internal StoryAction WithReplyText(string text)
    {
        var copy = (StoryAction)MemberwiseClone();
        copy.selectedPassage = Passage.Replace(Message!.Text!, text, StringComparison.Ordinal);
        copy.selectedMessage = Message with { Text=text };
        return copy;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MessageRequirement? MessageRequires { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DocumentOperation? Document { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DisclosureRequirement? DisclosureRequires { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EpisodeIntent? Episode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlanForecast? Forecast { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ActionTiming? Timing { get; init; }
    [JsonIgnore] public FollowUpKind? FollowUp { get; internal init; }
    [JsonIgnore] public int? FulfillsIntention { get; internal init; }
    [JsonIgnore] internal MemoryMatch? Connection { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PursuitRequirement? Pursuit { get; init; }
    public IReadOnlyList<SituationRequirement> SituationRequires { get; init; } = [];
    public IReadOnlyList<SituationChange> SituationChanges { get; init; } = [];
    internal bool NeedsSituation => SituationRequires.Count > 0 || SituationChanges.Any(c => c.Delta.HasValue || c.Observe || c.Close);
    public PossessionGuard? Held { get; init; }
    public ObjectRequirement? Object { get; init; }
    public string? Topic { get; init; }
    public bool Quiet { get; init; }
    public CharacterAccount? Account { get; init; }
    public AccountRequirement? BeliefRequires { get; init; }
    public IReadOnlyList<ArcChange> ArcChanges { get; init; } = [];
    public IReadOnlyList<ArcRequirement> ArcRequires { get; init; } = [];
    public List<string> VisitsFixtures { get; init; } = [];
    public List<SpokenSpan> Speech { get; init; } = [];
    public string Id { get; init; } = "";
    public string Label { get => encounterLabel ?? field; init; } = "";
    private string? encounterLabel;
    internal bool IsEncounterDecision => encounterLabel != null;
    [JsonIgnore] internal bool RememberPassage { get; init; }

    // Keep the eligible link's original ID, triggers, effects and destination.
    // Its display name belongs to one reading, never the shared edition.
    internal StoryAction ForEncounter(string label)
    {
        var copy = (StoryAction)MemberwiseClone();
        copy.encounterLabel = label;
        return copy;
    }
    public List<string> Aliases { get; init; } = [];
    public List<string> Requires { get; init; } = [];
    public List<string> Forbids { get; init; } = [];
    public List<string> Add { get; init; } = [];
    public List<string> Remove { get; init; } = [];
    internal IReadOnlyList<string> EffectiveRemovals => exclusiveRemovals ?? Remove;
    private IReadOnlyList<string>? exclusiveRemovals;
    internal void SetExclusiveRemovals(IReadOnlyCollection<string> ids) =>
        exclusiveRemovals = ids.Count == 0 ? null : Remove.Concat(ids).Distinct(StringComparer.Ordinal).ToArray();
    public int Minutes { get => remainingMinutes ?? field; init; }
    public string Passage { get => selectedPassage ?? field; init; } = "";
    public string? WitnessSummary { get; init; }
    public bool Audible { get; init; }
    public ItemExchange? Exchange { get; init; }
    public ItemHandoff? Handoff { get; init; }
    public EmotionalEffect? EmotionalEffect { get; init; }
    public string? To { get; init; }
    [JsonIgnore] internal ItemTransfer? Transfer { get; init; }
    [JsonIgnore] internal PersonalItem? ItemUpdate { get; init; }
    [JsonIgnore] internal SceneItemUse? SourceUse { get; init; }
    [JsonIgnore] internal string? UseTarget => ItemUpdate?.Name ?? SourceUse?.ObservedName;
    [JsonIgnore] internal SocialResponse? SocialResponse { get; init; }
    [JsonIgnore] internal int? FollowupOfRevision { get; init; }
    [JsonIgnore] public bool IsEmotionalFollowup => FollowupOfRevision.HasValue;
    [JsonIgnore] public bool HasGeneratedReply { get; internal init; }
    [JsonIgnore] public bool AnswersLoanRequest { get; internal init; }
    [JsonIgnore] internal bool CharacterReaction { get; init; }
    [JsonIgnore] public bool IsWorldRecall { get; internal init; }
    [JsonIgnore] public LawAttempt? Attempt { get; internal init; }
    [JsonIgnore] public WorldAction? WorldAction { get; internal init; }
    [JsonIgnore] public bool IsReaderControl { get; internal init; }
    [JsonIgnore] internal ConceptEvent? Concept { get; init; }
    [JsonIgnore] public bool IsConcept => Concept!=null;
    [JsonIgnore] internal ReaderDirective? Directive { get; init; }
    [JsonIgnore] internal bool Concurrent { get; init; }
    [JsonIgnore] internal SocialInteraction? Interaction { get; init; }
    [JsonIgnore] internal ListeningPair? Listening { get; init; }
    [JsonIgnore] internal ConversationPause? PauseFor { get; init; }
    [JsonIgnore] internal bool IsConversation => Interaction != null || Listening != null || PauseFor != null;
    [JsonIgnore] public bool IsIncidental => IsConversation || Concurrent || IsConcept || IsReaderControl || Attempt != null || WorldAction is not null || IsWorldRecall || Transfer is not null || SourceUse != null || ItemUpdate is not null || CharacterReaction ||
        Id is "take-incidental-item" or "attempt-incidental-item" or "stow-incidental-item" or "place-incidental-item" or "retrieve-incidental-item" or "observe-surroundings" or "survey-scene" or "wait-in-place";
}

internal sealed record ItemTransfer(Guid ItemId, string RecipientId);

public sealed class ActionRule
{
    public List<string> Scenes { get; init; } = [];
    public List<string> Locations { get; init; } = [];
    public List<string> Visited { get; init; } = [];
    public List<string> Unvisited { get; init; } = [];
    public StoryAction Action { get; init; } = new();

    public bool AppliesTo(Scene scene) => !scene.Ending &&
        (Scenes.Count == 0 ? scene.HistoryScope == null : Scenes.Contains(scene.Id, StringComparer.Ordinal)) &&
        (Locations.Count == 0 || Locations.Contains(scene.Location, StringComparer.Ordinal));
}

public sealed class BookValidationException : FormatException
{
    public BookValidationException(string message) : base(message) { }
    public BookValidationException(string message, Exception innerException) : base(message, innerException) { }
}
