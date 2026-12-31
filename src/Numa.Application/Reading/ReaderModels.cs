using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Web.Services;

// Role labels are reader UI. Leave the exact spelling used by source prose,
// dialogue attribution, saved identities and action matching untouched.
public static class ReaderName
{
    public static string Display(string name)
    {
        if (string.IsNullOrEmpty(name) || (!char.IsLower(name[0]) &&
            !name.StartsWith("The ",StringComparison.Ordinal) && !name.StartsWith("A ",StringComparison.Ordinal) &&
            !name.StartsWith("An ",StringComparison.Ordinal))) return name;
        var words = name.Split(' ');
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (word.Length == 0 || !char.IsLower(word[0]) ||
                i > 0 && word is "a" or "an" or "the" or "and" or "at" or "on" or "in" or "to" or "of" or "by" or "with" or "from" or "behind")
                continue;
            words[i] = char.ToUpperInvariant(word[0]) + word[1..];
        }
        return string.Join(' ',words);
    }
}

public sealed record BookCard(string Id, string Title, string Author, string Description, string CoverUrl, string Edition, IReadOnlyList<ScenarioCard> Scenarios, int? MinimumAge = null, IReadOnlyList<string>? Genres = null, IReadOnlyDictionary<string, string>? CountryRatings = null, bool CatalogueOnly = false, bool Sample = false, int? PriceCents = null, string Currency = "EUR", string Tagline = "")
{
    public Guid? StudioProjectId { get; init; }
    public bool IsCatalogueAuthor { get; init; }
    public bool HasStudio => StudioProjectId.HasValue || IsCatalogueAuthor;
    public bool HasEditionTeaser { get; init; }
    public bool PreviewOnly { get; init; }
    public string? Language { get; init; }
    public int? Sections { get; init; }
    public IReadOnlyList<BookTeaser> Teasers { get; init; } = [];
    public string? BannerUrl { get; init; }
    public bool HasTrailer { get; init; }
    public bool HasAtmosphere { get; init; }
    public string? SampleText { get; init; }
    public bool Personal { get; init; }
    public string? PickerScenario { get; init; }
    public bool Shareable { get; init; }
    public bool Private => Personal && !Shareable;
    public bool FreeToRead => Shareable && PriceCents is not > 0;
}
public sealed record BookTeaser(string Text, string ImageUrl, string? VideoUrl = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TeaserIntroMedia? Intro { get; init; }
}
public sealed record TeaserIntroMedia(string? VoiceoverUrl, string? ScoreUrl, string? SubtitlesUrl);
public sealed record ScenarioCard(string Id, string Title);
public enum PromotionRedemption { Redeemed, InvalidCode, AccountRequired, BookUnavailable }
public sealed record RatingDisplay(string Country, int MinimumAge, string Label, string BadgeStyle);
public sealed record BookFeedback(string BookId, bool IsFavorite, long FavoriteCount, int? MyRating, double? AverageRating, long RatingCount);
public sealed record BookReview(string Reviewer, string Text, DateTimeOffset Updated, bool IsMine);
public sealed record RunCard(Guid Id, string BookId, string Title, string SceneTitle, DateTimeOffset Updated, bool Ended)
{
    public string? PathName { get; init; }
    public string? Edition { get; init; }
    public string? Viewpoint { get; init; }
    public string? Preview { get; init; }
    public int Chapter { get; init; }
    public string? ChapterLabel { get; init; }
    public int TotalChapters { get; init; }
    public int Turns { get; init; }
    public bool IsPicker { get; init; }
    public bool IsDebug { get; init; }
    public DateTimeOffset? Opened { get; init; }
    public DateTimeOffset LastActive => Opened is { } time && time > Updated ? time : Updated;
}
public sealed record ReadingDestination(int Chapter, bool Ending, bool SkipsMemory = false);
public sealed record ChoiceCard(string Id, string Label)
{
    // Resolve navigation from the currently available story links, never a saved menu.
    [System.Text.Json.Serialization.JsonIgnore]
    public ReadingDestination? Destination { get; init; }

    // Reattach the recipient from the eligible action on every load. A saved
    // menu or caller cannot establish the identity of a dialogue partner.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ReplyRecipientId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public int? ReplyAgreementOrigin { get; init; }

    internal static ChoiceCard From(StoryAction action) =>
        new(action.Id, action.Label) { ReplyRecipientId = action.ReplyRecipientId, ReplyAgreementOrigin = action.ReplyAgreementOrigin };
}
public sealed record HistoryCard(int Index, string Title, string Text, int Minute, int Chapter = 0, string? Viewpoint = null)
{
    public int? EarlierChoiceTurn { get; init; }
    public IReadOnlyList<int> SupportingTurns { get; init; }=[];
}
public sealed record BookmarkCard(int Index, string Title);
public sealed record ChapterDeparture(int Chapter, string Title, string Location);
public sealed record PersonaCard(string ActionId, string Name, IReadOnlyList<string> Aliases, string? PortraitUrl, int Scenes)
{
    public string? Depth { get; init; }
    public int BookOrder { get; init; }
    public string? RouteLabel { get; init; }
    public string DisplayName => IsManuscript ? Name :
        RouteLabel is null ? ReaderName.Display(Name) : $"{ReaderName.Display(Name)} ({RouteLabel})";
    public int StartingChapter { get; init; }
    public bool IsManuscript { get; init; }
    public ViewpointCoverage Coverage { get; init; } = new(Scenes, 0, []);
    public CharacterIntro Introduction { get; init; } = new("", "");
}
public sealed record PortraitCard(string Name, string Url);
public sealed record ActiveViewpoint(string Name, string? PortraitUrl);
public sealed record DialoguePartner(string Id, string Name, IReadOnlyList<DialogueOption> Modes)
{
    public bool CanSpeak => Modes.Any(m => !m.Signal);
    public bool CanReplyAloud => Modes.Any(m => m.SpokenReply);
    public string CommunicationSummary => CanSpeak
        ? string.Join(" · ", Modes.Select(m => m.Label).Append(CanReplyAloud ? "Spoken reply possible" : "No spoken reply"))
        : Modes.Any(m => m.AudibleOnly) ? "Audible signals only" : "Gestures and signals only";
    public static IReadOnlyList<DialoguePartner> For(Scene scene) =>
        CharacterDialogue.Contacts(scene).Select(p => new DialoguePartner(CharacterReality.ContactId(scene,p), p.Name,
            CharacterDialogue.Modes(scene,p.Id).Select(DialogueOption.From).ToArray())).ToArray();
}
public sealed record DialogueOption(string Id, string Label, bool Signal)
{
    public bool AudibleOnly { get; init; }
    public bool SpokenReply { get; init; }

    public static string SignalHelp(Scene scene, bool audibleOnly = false)
    {
        var example = CharacterDialogue.SignalExample(scene);
        if (!audibleOnly) return $"Describe one movement or sound. Try “{example}”";
        return CharacterDialogue.IsAudibleSignal(example) ? $"Describe one sound. Try “{example}”" :
            "Describe one sound the viewpoint character can make.";
    }

    internal static DialogueOption From(DialogueMode mode) =>
        new(mode.Id, mode.Signal ? mode.AudibleOnly ? "Audible signal" : "Gesture or signal" : mode.Language ?? "Speech", mode.Signal)
        { AudibleOnly = mode.AudibleOnly, SpokenReply = mode.SpokenReply };
}
public sealed record PassageConnection(string Heading, int EarlierChapter, string Earlier, string Current, string Relation)
{
    public bool French { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BehaviorReading? Behavior { get; init; }
}

public enum TurnDelivery { Choice, Prepared, Custom, Partial }

public sealed record ReadingView(Guid Id, int Revision, string BookId, string BookTitle, string SceneTitle,
    string Location, int Chapter, int Minute, string? ImageUrl, bool Ended, IReadOnlyList<string> Paragraphs,
    IReadOnlyList<ChoiceCard> Choices, IReadOnlyList<string> KnownFacts, IReadOnlyList<HistoryCard> History,
    IReadOnlyList<BookmarkCard> Bookmarks, IReadOnlyList<string> Inventory, string? ViewpointName = null)
{
    internal StoredRun? Snapshot { get; init; }
    // Only the immediate response to a committed turn carries this marker.
    // A replay, reload or unrelated storage update supplies no timing sample.
    [System.Text.Json.Serialization.JsonIgnore]
    public TurnDelivery? Delivery { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LongRequest { get; init; }
    public ReadingAfterword? Afterword { get; init; }
    public IReadOnlyList<ReaderObjective> Intentions { get; init; }=[];
    public bool CanManageIntentions { get; init; }
    internal ArrivalReview? Arrival { get; init; }
    public bool CanReviewArrival => Arrival != null;
    internal PublishedBook? ReadingEdition { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<BookTeaser> OpeningTeasers => ReadingEdition?.PublicTeasers ?? [];
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RequiresAgeConfirmation => AudienceAge >= 18;
    public IReadOnlyList<string> Inherited { get; init; }=[];
    public string? SharedEdition => ReadingEdition is { Public:true,UploadStatus:null } published &&
        published.SharedStories.Count>0 ? published.Book.Edition : null;
    public IReadOnlyList<ContentNotice> Notices { get; init; } = [];
    public int? AudienceAge { get; init; }
    public bool ExpansionAvailable { get; init; }
    public bool CanExpand { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public string? ExplicitPassage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public ReadingTreatments? Treatments { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public string? BriefPassage { get; init; }
    public ParticipationProgress? Participation { get; init; }
    public IReadOnlyList<PassageConnection> Connections { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid? DebugSourceId => Snapshot?.Save.DebugSourceId;
    public GenerationSettings Generation { get; init; } = GenerationSettings.Authored;
    public string? GenerationNotice { get; init; }
    public IReadOnlyList<string>? ChapterLabels { get; init; }
    public int TotalChapters { get; init; }
    public bool OpensChapter { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public ChapterDeparture? Departure { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public ReadingArtwork? Artwork { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public InteriorNote? Interior { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public PrivateAimPreview? PrivateAim { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public AttentionImpression? FirstImpression { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public AdaptationNote? Routine { get; init; }
    public IReadOnlyList<string> Relationships { get; init; } = [];
    public IReadOnlyList<string> Surroundings { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public Lazy<ViewpointNotes>? Notes { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Lazy<ReadingMap?>? Geography { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public ReadingContext? Context { get; init; }
    public string ChapterLabel(int chapter) => ChapterLabels is { } labels && chapter > 0 && chapter <= labels.Count
        ? labels[chapter-1] : chapter.ToString(System.Globalization.CultureInfo.InvariantCulture);
    // Each rendered decision has its own token. A retransmission uses the same
    // token, while another tab loading the same revision gets a distinct one.
    public Guid SubmissionId { get; } = Guid.NewGuid();
    public ActionSequence? Sequence { get; init; }
    public IReadOnlyList<CorrectionTarget> CorrectionTargets { get; init; } = [];
    public IReadOnlyList<ConceptCard> Concepts { get; init; } = [];
    public ChoiceCard? ContinueReading { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, ChoiceWindow>? ChoiceWindows { get; init; }
    public ChoiceCard? RejoinBook { get; init; }
    public IReadOnlyList<PersonaCard> SectionPersonas { get; init; } = [];
    public EnvironmentCondition? Environment { get; init; }
    public bool CanChangeEnvironment { get; init; }
    public bool CanPlan { get; init; }
    public string Guidance { get; init; } = "standard";
    public ReaderPreference Preference { get; init; }
    public ReaderPattern Pattern { get; init; }=new(0,0,0,0,0);
    public bool CanRequestChapter { get; init; }
    public ReaderPlans? Plans { get; init; }
    // Keep the saved suggestions in order. Only append public shortcuts that
    // have already passed the same disclosure checks as the action browser.
    public IReadOnlyList<ChoiceCard> ActionChoices(ChoicePage? page = null)
    {
        IReadOnlyList<ChoiceCard> choices = ActionBrowser.CanOpen(this)
            ? [.. Choices, .. Plans!.RelatedActions] : Choices;
        if (page == null) return choices;
        return choices.Where((choice, index) =>
            (page.VisibleMask is not int mask || (mask & (1 << index)) != 0) &&
            (ChoiceWindows?.GetValueOrDefault(choice.Id) is not { } window ||
             window.Overlaps(page.Start, page.End))).ToArray();
    }

    public DecisionHint? HintFor(ChoiceCard choice) =>
        DecisionHints.GetValueOrDefault(choice.Id) ?? Plans?.RelatedHints?.Value.GetValueOrDefault(choice.Id);

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, DecisionHint> DecisionHints { get; init; } = new Dictionary<string, DecisionHint>();
    public string? NextVolumeTitle { get; init; }
    public string? ViewpointId { get; init; }
    public ActiveViewpoint? Viewpoint { get; init; }
    public bool CanShowGeneratedImage { get; init; }
    public bool UsesChapterNarration { get; init; }
    public IReadOnlyList<PersonaCard> Personas { get; init; } = [];
    public IReadOnlyList<PortraitCard> Portraits { get; init; } = [];
    public IReadOnlyList<DialoguePartner> Contacts { get; init; } = [];
    public string SignalHelp { get; init; } = "";
    public string AudibleSignalHelp { get; init; } = "";
    public IReadOnlyList<DialoguePartner> DialoguePartners { get; init; } = [];
    public IReadOnlyList<DialogueOption> DialogueModes { get; init; } = [];
    public IReadOnlyList<string> Situations { get; init; } = [];
    public IReadOnlyList<SourceSegment> SourceSegments { get; init; } = [];
    public IReadOnlyList<ReadingInset> Insets { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<Lazy<IReadOnlyList<PassageBlock>>> Passages { get; init; } = [];
    public IReadOnlyList<PassageBlock> Passage => Passages.Count > 0 ? Passages[^1].Value : [];
    public IReadOnlyList<LightingCue> LightingAt(int segment) => Context?.Lighting?.ForPassage(this, segment) ?? [];
}

public sealed record Moment(string Title, string SceneId, string Location, int Chapter, int Minute,
    List<string> Facts, string Text, string? Image, string? Request, string Source, List<ChoiceCard>? Menu = null,
    string ViewpointId = "protagonist", List<PersonalItem>? PersonalItems = null,
    List<CharacterMemory>? CharacterMemories = null, List<CharacterBelief>? CharacterBeliefs = null,
    List<CharacterTrait>? CharacterTraits = null)
{
    // A personal presentation layer. Text remains the canonical input to
    // continuity, voice, illustrations, exports, journals and subsequent prompts.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ExpansionReceipt? Expansion { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WordingReceipt? Wording { get; init; }
    // Applied to this reached passage only. The edition and the engine's turn
    // receipt remain authoritative. The offsets preserve historical attribution.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PassageRepair? Repair { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DirectionReceipt? Direction { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ConsequenceAssessment? Impact { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ClosingReceipt? Closing { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CharacterEntry? Reflection { get; init; }
    public const string ReflectionSource = "reviewed AI reflection";
    public const string ComparisonSource = "passage comparison";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PassageConnection>? Connections { get; init; }
    public ReaderDetour? Detour { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ActionSequence? Sequence { get; init; }
    // A selected character keeps the playable scene. The displayed words and
    // media can come from its linked, published chapter in the same edition.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ChapterExcerpt? Narration { get; init; }
    // Offset into the narration, or the remaining source after an intervention.
    public int? SourceOffset { get; init; }
    // Recorded when the reader leaves this source moment before reaching its end.
    public int? ReadThrough { get; init; }
    // Keep an unspent source decision with a side scene even if the bounded
    // reading window has already dropped the moment we left.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ReturnCut { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string JournalText => ReadThrough is { } length && length>=0 && length<Text.Length ? Text[..length] : Text;

    // Navigation and reply metadata are resolved from eligible actions
    // each time the menu is opened. Only the ordered IDs and labels persist.
    public bool HasSameSavedMenu(Moment other) =>
        (Menu ?? []).Select(c => (c.Id,c.Label)).SequenceEqual((other.Menu ?? []).Select(c => (c.Id,c.Label)));
    public int? ArrivalIndex { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<int>? ChangedClaims { get; init; }
    public ReaderDetour? OfferedDetour { get; init; }
    public List<SpokenSpan>? GeneratedSpeech { get; init; }
}
public sealed record ChapterExcerpt(string SceneId, int PrefixLength);
public sealed record DetourChoice(string Label, string Outcome)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PersonalIntention? Intention { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Objective { get; init; }
    public List<SpokenSpan>? Speech { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Commitment { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Location { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<DetourChoice>? Next { get; init; }
}
public sealed record ChapterProposal(string Objective,string Progress);
public sealed record ReaderDetour(string Title, string Location, string Passage, List<DetourChoice> Choices)
{
    [System.Text.Json.Serialization.JsonInclude, System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    internal DetourReturn? ReturnAction { get; init; }
    [System.Text.Json.Serialization.JsonInclude, System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    internal DetourGoal? Goal { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ChapterProposal? Chapter { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReaderDetour? Home { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Visiting { get; init; }
    public List<SpokenSpan>? Speech { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<WorldDetail>? Additions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Independent { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Recollection { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Ending => Independent && !Visiting && Choices.Count == 0;
}
public sealed record TurnSubmission(Guid Id, int Revision, string? ActionId, bool ChoosingPersona, string? DialogueTarget, int? Intervention)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? RelatedLabel { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? SourcePart { get; init; }
    // Null preserves receipts from readings made before language selection.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? DialogueMode { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ChangeEnvironment { get; init; }
}

public sealed record SavedRun(Reading State, string EditionDigest, List<Moment> Moments, List<int> Bookmarks,
    Guid? ParentId = null, int? ParentTurn = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<IntentionRevision>? Objectives { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public ReviewLease? ReviewFence { get; init; }
    // Only the authority that commits a fenced local annotation sets this
    // receipt. Bookmarks, settings and ordinary turns must not inherit it.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ReviewedOperation { get; init; }
    // A developer playtest starts a new history. Its return link is independent of path ancestry.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? DebugSourceId { get; init; }
    // Missing in older saves. Forks and new volumes need fresh consent.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GenerationSettings? Generation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ReadingEnvironmentChange>? JournalMediaChanges { get; init; }
    // A media window can begin well after the day of arrival. Only the compact
    // journal head needs this hint. Full readings always use the actual visit.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? JournalArrivalMinute { get; init; }

    public int? SceneArrivalMinute()
    {
        var index = Moments.Count - 1;
        while (index > 0 && Moments[index - 1].SceneId == State.SceneId) index--;
        if (index > 0 || State.Revision < Moments.Count ||
            State.Turns.Count >= Moments.Count && State.Turns[^Moments.Count].FromSceneId != State.SceneId)
            return Moments[index].Minute;
        return JournalArrivalMinute;
    }
    // Display position applies only to the current input. Never turn paging
    // into story state, and never carry a source cut over to another turn.
    [System.Text.Json.Serialization.JsonIgnore]
    internal SourceInput? Input { get; init; }
    // The corresponding custom text already lives in the last moment's Request.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TurnSubmission? LastSubmission { get; init; }
}
public sealed record StoredRun(SavedRun Save, int Revision, DateTimeOffset Updated);
