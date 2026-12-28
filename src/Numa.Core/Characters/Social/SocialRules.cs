using System.Text.Json.Serialization;

namespace Numa.Core;

// A particular book determines what an acquired skill or change of circumstances
// means for an actor here. A missing component preserves the scene's profile.
public sealed record CharacterShift(string ActorId, string Track, string Detail)
{
    public bool Below { get; init; }
    public CommunicationProfile? Communication { get; init; }
    public ViewpointCapabilities? Capabilities { get; init; }
}

public sealed record SocialRequirement(string SubjectId, string Aspect, int Minimum, int Maximum = 10);
public sealed record SocialGate(string ActionId, SocialRequirement Requires);
public sealed record SocialExperience(string ActionId,string ObserverId,string Association)
{
    public int Trust { get; init; }
    public int Suspicion { get; init; }
    public int Loyalty { get; init; }
    public int Reputation { get; init; }
}

public sealed record ConversationBeat(string SpeakerId, string ToId, string Form, string Text)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public MentalEstimate? Inference { get; init; }
    public string? Language { get; init; }
    public string? Intent { get; init; }
    public string? AboutId { get; init; }
    public string? MisunderstoodAs { get; init; }
    public string? Association { get; init; }
    public string? IfResponse { get; init; }
    public int Resistance { get; init; }
    internal bool Verbal => Form is not ("silence" or "gesture");
}

// Exactly one trigger. Objectives are the initiating actor's, never the reader's.
// A response may be contingent on an earlier experience or account.
public sealed record ConversationRule(string Key, string Topic, IReadOnlyList<ConversationBeat> Beats)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AnswerOption>? Answers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MotiveRequirement? Motive { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ReplyPolicy? Reply { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<MentalEstimate>? Estimates { get; init; }
    [JsonIgnore]
    public bool HasDialoguePolicy => Reply != null || Estimates != null || Beats?.Any(b=>b?.Inference!=null)==true;
    public string? Goal { get; init; }
    public int Delay { get; init; }
    public int Priority { get; init; }
    public string? ActionId { get; init; }
    public bool WhenAddressed { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? WhenNegotiating { get; init; }
    public bool Repeat { get; init; }
    public string? AfterDevelopment { get; init; }
    public AccountRequirement? Believes { get; init; }
    public SocialRequirement? Requires { get; init; }
    internal string ActorId => Beats[0].SpeakerId;
}

public sealed record SocialRules
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PayPeriod? PayPeriod { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AttentionRule>? Attention { get; init; }
    public IReadOnlyList<CharacterShift> Profiles { get; init; } = [];
    public IReadOnlyList<ConversationRule> Conversations { get; init; } = [];
    public IReadOnlyList<SocialExperience> Experiences { get; init; } = [];
    public IReadOnlyList<SocialGate> Requirements { get; init; } = [];

    [JsonIgnore]
    public bool IsValid => Profiles is { Count: <= 12 } && Conversations is { Count: <= 12 } &&
        Requirements is { Count: <= 32 } && Experiences is { Count: <= 24 } &&
        (Attention != null || PayPeriod != null || Conversations.Count + Profiles.Count + Requirements.Count + Experiences.Count > 0);
}

// Every attitude belongs to one observer and one subject. Storing the resulting
// values makes the latest receipt sufficient for a decision, including after a fork.
public sealed record SocialAttitude(int Trust = 0, int Suspicion = 0, int Loyalty = 0, int Reputation = 0)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Resentment { get; init; }

    // A personal inclination to cooperate. Public reputation is separate.
    internal int Willingness => Trust + Loyalty - Suspicion - Resentment;
}

// Direction is zero after a retraction. Applied can also be zero if the
// listener's opinion was already at its limit when the claim arrived.
public sealed record ReputationEffect(string Topic, string Statement, int Direction, int Applied);

public sealed record SocialChange(int Revision, string SceneId, string Key, string ActorId, string SubjectId, string Kind)
{
    // Private audit data belongs to this exchange. Never use it to
    // authorize subsequent actions or supply information to a writer.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ProfileReaction? ProfileReaction { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ExchangeReceipt? Exchange { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? SummonsFor { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? ReminderFor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DeliberateReply { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GeneratedWording { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? QuestionEstimateUntil { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReputationEffect? Reputation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EvidenceSource { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EvidenceVersion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnswerRecord? Inquiry { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TeamState? Team { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<MotiveScore>? Interpretations { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MessageRecord? Message { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DocumentState? Document { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ClaimVersion? Claim { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PredictionRecord? Prediction { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StrategyProgress? Strategy { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public MentalEstimate? Estimate { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Agreement? Promise { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int Minute { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Detail { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Response { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SocialAttitude? Attitude { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<SpokenSpan>? Speech { get; init; }
}

public sealed partial class Scene
{
    private Scene? basis;
    private ViewpointCapabilities? currentCapabilities;
    private Dictionary<string,CommunicationProfile>? currentCommunication;

    // Never mutate the validated edition or reuse a projection across revisions.
    public Scene At(Reading state)
    {
        if (basis != null) return basis.At(state);
        if (originalRoster != null && (state.SceneId != Id || state.Branch != null || ReadingWorld.Position(state) >= 0 ||
            SceneContinuity.Passage(originalRoster, state) != Passage))
            return originalRoster.At(state);
        Scene? copy = null;
        foreach (var shift in World?.Social?.Profiles ?? [])
        {
            if (!SocialDynamics.Active(this,state,shift)) continue;
            copy ??= (Scene)MemberwiseClone();
            copy.basis = this;
            if (shift.Communication is { } speech) copy.OverrideSpeech(shift.ActorId,speech);
            if (shift.ActorId == ViewpointId && shift.Capabilities is { } ability)
                copy.currentCapabilities = ability;
        }
        var here=ProjectCast(state,copy);
        return here.Voices==null ? here : here.ProjectNames();
    }

    private void OverrideSpeech(string actor,CommunicationProfile speech)
    {
        currentCommunication ??= new(Communication ?? [],StringComparer.Ordinal);
        currentCommunication[actor] = speech;
    }

    internal bool CanEverSpeak(string actor,string language)
    {
        if (CharacterDialogue.Speaks(this,actor,language)) return true;
        foreach (var shift in World?.Social?.Profiles ?? [])
        {
            if (shift.ActorId != actor || shift.Communication == null) continue;
            var possible = (Scene)MemberwiseClone();
            possible.OverrideSpeech(actor,shift.Communication);
            if (CharacterDialogue.Speaks(possible,actor,language)) return true;
        }
        return false;
    }
}
