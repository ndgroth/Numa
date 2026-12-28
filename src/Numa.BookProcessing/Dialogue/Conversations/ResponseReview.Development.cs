using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.BookStudio;

public sealed record DevelopmentPlan(string CounterTrait, int Shift, string Topic, int Order, string Cue,
    int Delay, DevelopmentOption Pursue, DevelopmentOption Reconsider)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Practice { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public MotiveContext? Context { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DevelopmentOption? Compromise { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ExpectationPlan? Expectations { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ConcealmentPlan? Concealment { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AudiencePlan? Audience { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CharacterAttentionPlan? Attention { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CharacterAdaptationPlan? Adaptation { get; init; }
    [JsonIgnore]
    public bool UsesContext => Context!=null || Compromise!=null || Pursue?.Effects!=null || Reconsider?.Effects!=null;

    internal IEnumerable<DevelopmentOption> Paths => new[] {Pursue,Reconsider,Compromise,Concealment?.Tactic,
        Audience?.Reveal,Audience?.Divert,Attention?.Attend,Attention?.Redirect,
        Adaptation?.Practised,Adaptation?.Cope}.OfType<DevelopmentOption>();
    internal IEnumerable<string?> VisibleOutcomes => Paths.SelectMany(p=>new[] {p.Action,p.Recall?.Label,p.Recall?.Passage});
}

// Keep the actual predictions and their wording in the editorial project.
public sealed record ExpectationPlan(string Hope,string Concern,int FadeMinutes,IReadOnlyList<ExpectationEvidence> Evidence);
public sealed record ExpectationEvidence(ResponseSite Site,string Effect,string Cue,int Weight=1,int? EarlierOrder=null);
public sealed record AudiencePlan(IReadOnlyList<AudienceCondition> Conditions,bool HoldByDefault,
    DevelopmentOption? Reveal,DevelopmentOption? Divert);

public sealed record CharacterAttentionPlan(string Meaning,string Concern,int Threshold,int RetentionMinutes,
    IReadOnlyList<AttentionEvidence> Details,DevelopmentOption Attend,DevelopmentOption Redirect,
    string? HideFrom=null,string? WitnessCue=null);
public sealed record AttentionEvidence(ResponseSite Site,string Sense,string Cue,int Pull,int Avoidance,
    int? EarlierRow=null,string? Adaptation=null);

public sealed record CharacterAdaptationPlan(string Routine,string Significance,string CopingPurpose,
    int FamiliarAfter,int SensitiveAfter,int? RecoveryMinutes,IReadOnlyList<RoutineEvidence> Experiences,
    DevelopmentOption Practised,DevelopmentOption Cope,bool CopingRelieves);
public sealed record RoutineEvidence(ResponseSite Site,string Sense,string Cue,string Effect);

public sealed record ConcealmentPlan(string Aim,string Impression,string ObserverId,string Tell,
    ResponseSite Probe,string ProbeCue,string Challenge,string Ordinary,bool Misread,
    ResponseSite Correction,string CorrectionCue,string Acknowledgement,int WatchMinutes,DevelopmentOption Tactic);

public sealed record DevelopmentOption(string Action, int Cost, int Trust, RecallPlan Recall)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int AfterShift { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public RelationshipEffects? Effects { get; init; }
}
public sealed record ApprovedDevelopment(DevelopmentPlan Plan, int Strength, int CounterStrength,
    string ProfileHash, string EvidenceHash);

internal sealed partial class ResponseReview
{
    // Keep the trait vocabulary private. Two people can have different
    // histories for the same trait, even when following the same route.
    private static string Track(ApprovedResponse approval, string trait) =>
        ManuscriptCast.Hash(new { approval.ActorId, approval.SubjectId, trait })[..24];

    private static string DevelopmentEvidence(StudioDraft draft,ApprovedResponse response,DevelopmentPlan plan,
        AdaptedScene encounter,AdaptedScene first,AdaptedScene second,Func<int,AdaptedScene?> sceneAt,
        IReadOnlySet<ResponseSite>? verified=null)
    {
        var observed=ExpectationSites(plan,response,sceneAt,verified);
        var concealment=ConcealmentEvidence(draft,response,plan,sceneAt,verified);
        var audience=AudienceEvidence(draft,response.Effect.ActorRole,encounter,plan);
        var attention=AttentionEvidenceHash(plan,response,encounter,sceneAt,verified);
        var adaptation=RoutineEvidenceHash(plan,response,encounter,sceneAt,verified);
        static object Anchor(AdaptedScene scene) =>
            new { scene.Viewpoint, scene.Chapter, scene.Order, scene.Evidence, scene.Passage, scene.Present };
        // Keep the existing fingerprints for already approved older plans.
        if (adaptation!=null)
            return ManuscriptCast.Hash(new { encounter=Anchor(encounter), first=Anchor(first), second=Anchor(second),
                encounter.Participants, encounter.Choices, plan, concealment, audience, attention, adaptation,
                observations=observed.Select(scene=>new { scene.Order, scene.Participants }) });
        if (attention!=null)
            return ManuscriptCast.Hash(new { encounter=Anchor(encounter), first=Anchor(first), second=Anchor(second),
                encounter.Participants, encounter.Choices, plan, concealment, audience, attention,
                observations=observed.Select(scene=>new { scene.Order, scene.Participants }) });
        if (audience!=null)
            return ManuscriptCast.Hash(new { encounter=Anchor(encounter), first=Anchor(first), second=Anchor(second),
                encounter.Participants, encounter.Choices, plan, concealment, audience,
                observations=observed.Select(scene=>new { scene.Order, scene.Participants }) });
        if (concealment!=null)
            return ManuscriptCast.Hash(new { encounter=Anchor(encounter), first=Anchor(first), second=Anchor(second),
                encounter.Participants, encounter.Choices, plan, concealment,
                observations=observed.Select(scene=>new { scene.Order, scene.Participants }) });
        if (plan.Expectations!=null)
            return ManuscriptCast.Hash(new { encounter=Anchor(encounter), first=Anchor(first), second=Anchor(second),
                encounter.Participants, encounter.Choices, plan,
                observations=observed.Select(scene=>new { scene.Order, scene.Participants }) });
        if (plan.UsesContext)
            return ManuscriptCast.Hash(new { encounter=Anchor(encounter), first=Anchor(first), second=Anchor(second),
                encounter.Participants, encounter.Choices, plan });
        return ManuscriptCast.Hash(new { encounter=Anchor(encounter), first=Anchor(first), second=Anchor(second), plan });
    }

    private ApprovedDevelopment ApproveDevelopment(StudioDraft draft, CastRelationship initial, ApprovedResponse response,
        DevelopmentPlan plan, IReadOnlySet<ResponseSite> verified)
    {
        var effect=response.Effect;
        var trait=response.Trait;
        AdaptedScene? SceneAt(int order) => draft.Scenes.SingleOrDefault(s =>
            s.Viewpoint == effect.SubjectRole && s.Order == order);
        if (initial.SubjectId == null || plan.CounterTrait == trait || !StudioSource.Short(plan.CounterTrait, 120) ||
            plan.Shift is < -3 or > 3 or 0 || !StudioSource.Short(plan.Topic, 80) ||
            !StudioSource.Short(plan.Cue, 240) || plan.Cue.Length < 6 ||
            !plan.Cue.Contains(plan.Topic, StringComparison.OrdinalIgnoreCase) || plan.Delay is < 1 or > 1440 ||
            plan.Order <= effect.Order || SceneAt(plan.Order) is not { } site || site.Chapter <= effect.Chapter ||
            !site.Present.Contains(effect.ActorRole) || !site.Passage.Contains(plan.Cue, StringComparison.Ordinal) ||
            draft.CastIdentities?.ActorFor(effect.ActorRole, site.Chapter) != initial.ActorId ||
            draft.CastIdentities.ActorFor(effect.SubjectRole, site.Chapter) != initial.SubjectId ||
            report.RelationshipAt(initial.ActorId, initial.SubjectId, site.Chapter) is not { } later)
            throw new InvalidDataException("Choose a later encounter between these two people and quote the topic in its passage.");
        var strength = Strength(later.Levels.GetValueOrDefault(trait));
        var counter = Strength(later.Levels.GetValueOrDefault(plan.CounterTrait));
        if (plan.Context is { } context)
        {
            foreach (var source in new[]{context.Desire,context.Inhibition,context.Power}.OfType<MotiveEvidence>())
                if (!StudioSource.Short(source.Cue,240) || !site.Passage.Contains(source.Cue,StringComparison.Ordinal) ||
                    !StudioSource.Short(source.Reference,100) || !MotiveEvidence.Sources.Contains(source.Source))
                    throw new InvalidDataException("Cite each source of motivation or authority in the selected encounter.");
        }
        if (strength == 0 || counter == 0 || plan.Pursue == null || plan.Reconsider == null ||
            plan.Pursue.Action == plan.Reconsider.Action || plan.Pursue.Recall == null || plan.Reconsider.Recall == null ||
            plan.Pursue.Recall.Label == plan.Reconsider.Recall.Label)
            throw new InvalidDataException("Both traits need ratings at this encounter and distinct paths with different choices.");

        AdaptedScene Check(DevelopmentOption path)
        {
            if (path?.Recall is not {} recall)
                throw new InvalidDataException("A later initiative needs a visible action and a return choice.");
            if (path.Cost is < 0 or > 7 || path.Trust is < -1 or > 1 || path.AfterShift is < -2 or > 2 ||
                !StudioSource.Short(path.Action, 240) ||
                SpeechAttribution.QuotationRanges(path.Action).Any() || !StudioSource.Short(recall.Label, 160) ||
                !StudioSource.Short(recall.Passage, 600) || SpeechAttribution.QuotationRanges(recall.Passage).Any() ||
                !StudioSource.Short(recall.Cue, 240) || recall.Cue.Length < 6 || recall.Minutes is < 0 or > 60 ||
                recall.Order <= site.Order || SceneAt(recall.Order) is not { } next || next.Chapter <= site.Chapter ||
                draft.CastIdentities.ActorFor(next.Viewpoint,next.Chapter) != initial.SubjectId ||
                !next.Passage.Contains(recall.Cue, StringComparison.Ordinal) ||
                new[] {path.Action, recall.Label, recall.Passage}.Any(text =>
                    ExposesPrivateText(initial, text) || ExposesPrivateText(later, text)))
                throw new InvalidDataException("Write an observable act and a later personal choice using exact source cues and no private profile text.");
            return next;
        }
        if (plan.Compromise is { } middle)
        {
            if (plan.Context is not {Desire:not null,Inhibition:not null} && plan.Expectations==null || middle.Recall==null ||
                middle.Recall.Order!=plan.Pursue.Recall.Order ||
                middle.Recall.Label==plan.Pursue.Recall.Label || middle.Recall.Label==plan.Reconsider.Recall.Label)
                throw new InvalidDataException("A mixed response needs two evidenced motives and its own choice at the first return.");
            Check(middle);
        }
        if (plan.Concealment is {} hidden)
        {
            Check(hidden.Tactic);
            if (new[] { hidden.Challenge,hidden.Ordinary,hidden.Acknowledgement }
                .Any(line=>ExposesPrivateText(initial,line) || ExposesPrivateText(later,line)))
                throw new InvalidDataException("The observer's reaction needs visible evidence without private profile text.");
        }
        foreach (var alternative in new[] {plan.Audience?.Reveal,plan.Audience?.Divert,
            plan.Attention?.Attend,plan.Attention?.Redirect,plan.Adaptation?.Practised,plan.Adaptation?.Cope}.OfType<DevelopmentOption>())
            Check(alternative);
        return new(plan, strength, counter, Hash(later),
            DevelopmentEvidence(draft,response,plan,site,Check(plan.Pursue),Check(plan.Reconsider),SceneAt,verified));
    }

    private static RelationshipDevelopment CompileDevelopment(StudioDraft draft, ApprovedResponse response,
        IReadOnlyDictionary<(string, int),(AdaptedScene scene, int index)> routes,Func<ResponseSite,StoryTrigger> reference)
    {
        var approval = response.DevelopmentPlan!;
        var plan = approval.Plan;
        var role = response.Effect.SubjectRole;
        (AdaptedScene scene, int index) SceneAt(int order)
        {
            if (routes.TryGetValue((role,order),out var later) &&
                draft.CastIdentities?.ActorFor(role,later.scene.Chapter) == response.SubjectId) return later;
            throw new InvalidDataException("Review the later relationship and its viewpoint again.");
        }
        var encounter = SceneAt(plan.Order);
        var first = SceneAt(plan.Pursue.Recall.Order);
        var second = SceneAt(plan.Reconsider.Recall.Order);
        if (draft.CastIdentities?.ActorFor(response.Effect.ActorRole,encounter.scene.Chapter) != response.ActorId ||
            approval.EvidenceHash != DevelopmentEvidence(draft,response,plan,encounter.scene,first.scene,second.scene,
                order=>SceneAt(order).scene))
            throw new InvalidDataException("The selected encounter or its later evidence changed after approval.");
        RelationshipPath Compile(DevelopmentOption option, int index) =>
            new(option.Action, option.Cost, option.Trust, new(EditionCompiler.RouteSceneId(role,index),
                option.Recall.Cue, option.Recall.Label, option.Recall.Passage, option.Recall.Minutes))
                { AfterShift=option.AfterShift, Effects=option.Effects };
        return new(Track(response,response.Trait), Track(response,plan.CounterTrait), approval.Strength,
            approval.CounterStrength, plan.Shift, plan.Topic, EditionCompiler.RouteSceneId(role,encounter.index),
            plan.Cue, plan.Delay, Compile(plan.Pursue,first.index), Compile(plan.Reconsider,second.index))
            {
                Practice = plan.Practice, Context=plan.Context,
                Expectations=CompileExpectations(plan.Expectations,reference),
                Attention=CompileAttention(plan.Attention,reference,option=>Compile(option,first.index)),
                Adaptation=CompileAdaptation(plan.Adaptation,reference,option=>Compile(option,first.index)),
                Audience=plan.Audience is {} company ? new(company.Conditions,company.HoldByDefault,
                    company.Reveal==null ? null : Compile(company.Reveal,first.index),
                    company.Divert==null ? null : Compile(company.Divert,first.index)) : null,
                Concealment=plan.Concealment is {} hidden ? new(hidden.ObserverId,hidden.Tell,
                    reference(hidden.Probe),hidden.ProbeCue,hidden.Challenge,hidden.Ordinary,hidden.Misread,
                    reference(hidden.Correction),hidden.CorrectionCue,hidden.Acknowledgement,hidden.WatchMinutes,
                    Compile(hidden.Tactic,first.index)) : null,
                Compromise=plan.Compromise==null ? null : Compile(plan.Compromise,first.index)
            };
    }
}
