namespace Numa.Core;

// Private diagnostic data. Keep interpretations distinct from facts, and
// retain the revision of the evidence without copying its words or audience.
public sealed record ConsciousSignal(string Kind, string Status, int? Revision, int? Strength);
public sealed record CharacterConsciousness(string ActorId, string? TargetId, int Revision, int Minute,
    int? Trust, int? Suspicion, string Stance, IReadOnlyList<ConsciousSignal> Beliefs,
    IReadOnlyList<ConsciousSignal> Desires, IReadOnlyList<ConsciousSignal> Incidents,
    IReadOnlyList<ConsciousSignal> Intentions, IReadOnlyList<ConsciousSignal> Commitments)
{
    public IReadOnlyList<CharacterEmotion> Emotions { get; init; } = [];
    public IReadOnlyList<PersonalPlan> Plans { get; init; } = [];
    public IReadOnlyList<PersonalProject> Projects { get; init; } = [];
    public IReadOnlyList<ActorInterpretation> Interpretations { get; init; } = [];
    public ReaderExpectation? Expectation { get; init; }
    public IReadOnlyList<IndependentActivity> Timeline { get; init; }=[];
    public ConversationState? Conversation { get; init; }
}

public static partial class ProfileTimeline
{
    private static bool CanConsider(BookEdition book, Reading state, string actor, string? other, out Scene here)
    {
        if (!CanRecall(book,state,actor,other,out here) || !Enabled(book,state) ||
            !RecallAllowed(here,state,actor,other) || state.Revision != state.Turns.Count ||
            state.Minute < 0 || FirstVerifiedTurn(state) > Math.Max(1,state.Revision-HistoryLimit+1)) return false;
        var site = here.At(state);
        bool Known(string id) => id == site.ViewpointId || book.CastById?.ContainsKey(id) == true ||
            site.People.Exists(p => p.Id == id && !p.Masked);
        return Known(actor) && (other == null || Known(other) &&
            CharacterReality.Identity(state,actor,other) is not { State:not "recognized" });
    }

    // The behaviour path reads this same evidence only for the person who
    // already has the floor. No comparison of other characters' hidden goals.
    private sealed record CurrentOutlook(int? Trust, int? Suspicion, string Stance,
        ConsciousSignal[] Beliefs, ConsciousSignal[] Incidents, ConsciousSignal[] Commitments,
        CharacterEmotion[] Emotions,PersonalPlan[] Plans);

    private static CurrentOutlook Consider(BookEdition book, Reading state, Scene here, string actor, string? other,
        IReadOnlyList<ProfileIntention> plans)
    {
        var profile = Active(book,state,actor,other);
        var trust = profile.Directed("trust");
        var suspicion = profile.Directed("suspicion");
        var beliefs = Knowledge(book,state,actor,other).Where(b => !b.Confidential)
            .Select(b => new ConsciousSignal(b.Basis,b.Status,b.Revision,null)).Take(8).ToArray();
        var social = SocialContext(book,state,actor,other);
        var duties = social.Dependencies.Where(d => d.Kind == "Accepted commitment" &&
                (d.HolderId == actor || d.OtherId == actor) && !(d.Deadline < state.Minute))
            .Select(d => new ConsciousSignal(d.HolderId == actor ? "owed to me" : "my undertaking",
                d.Deadline - (long)state.Minute <= 60 ? "due soon" : "outstanding",d.Revision,d.Strength))
            .Take(6).ToArray();
        var episodes = other != null ? Episodes(book,state,actor,other) :
            Experiences(book,state,here).Encounters.Where(pair => pair.Key.Observer == actor &&
                RecallAllowed(here,state,actor,pair.Key.Actor)).Take(16)
                .SelectMany(pair => pair.Value.Recent(state,Math.Max(1,book.Calendar?.MinutesPerDay ?? 1440)))
                .OrderByDescending(e => e.Revision).Take(8).ToArray();
        var incidents = episodes.Take(8).Select(e => new ConsciousSignal(e.Kind,
            e.Resolved ? "resolved" : "remembered",e.Revision,e.Strength)).ToArray();
        var caution = suspicion >= 65 || trust <= 35 || profile.Directed("resentment") >= 65 ||
            other != null && (social.Minds.Any(m => m.Doubt >= 65) ||
                Perception(book,state,actor,other) is { Perceived: >= 65, Confidence: >= 50 } ||
                beliefs.Any(b => b.Status == "disputed") ||
                episodes.Any(e => !e.Resolved && e.Strength >= 50 && e.Kind is "breach" or "pressure" or "concern") ||
                plans.Any(p => p.Kind == "compare-account" && p.Status is "ready" or "pending"));
        var stance = caution ? "cautious" :
            profile.Directed("dismissiveness") >= 70 || profile.Directed("contempt") >= 70 ? "reserved" :
            trust >= 65 || profile.Directed("gratitude") >= 65 ? "receptive" : "undecided";
        var emotions=EmotionalState(book,state,here,actor,other);
        return new(trust,suspicion,stance,beliefs,incidents,duties,emotions,
            Agenda(book,state,here,actor,other,plans,duties,emotions));
    }

    public static CharacterConsciousness? Consciousness(BookEdition book, Reading state, string actorId,
        string? targetId = null)
    {
        if (!CanConsider(book,state,actorId,targetId,out var here)) return null;
        var plans = Intentions(book,state,actorId,targetId);
        var view = Consider(book,state,here,actorId,targetId,plans);
        var wants = Psychology(book,state,actorId,targetId).Motivations
            .Select(m => new ConsciousSignal(m.Kind,"active",null,m.Priority)).Take(6).ToArray();
        var intentions = plans.Select(p => new ConsciousSignal(p.Kind,p.Status,p.OriginRevision,p.Priority)).ToArray();
        return new(actorId,targetId,state.Revision,state.Minute,view.Trust,view.Suspicion,view.Stance,
            view.Beliefs,wants,view.Incidents,intentions,view.Commitments)
            {
                Emotions=view.Emotions,Plans=view.Plans,Projects=ProjectHistory(book,state,here,actorId,targetId,plans),
                Interpretations=targetId==null ? [] : Interpretations(book,state,actorId,targetId),
                Expectation=targetId==null ? null : Expectation(book,state,actorId,targetId),
                Timeline=Timeline(book,state,actorId),
                Conversation=targetId!=null && (targetId==here.ViewpointId || actorId==here.ViewpointId)
                    ? SocialInteractions.Conversation(book,here.At(state),state,actorId==here.ViewpointId ? targetId : actorId)
                    : null
            };
    }

    // Only the manner of an already authorised exchange can reach a writer.
    // The direction never contains a motive, name, topic, score or new line.
    internal static bool PrivateDelivery(BookEdition book, Reading state, string actorId, string targetId)
    {
        if (!CanConsider(book,state,actorId,targetId,out var scene) || !CanExpress(book,scene,state) ||
            !AuthorialIntegrity.CanConverse(book,scene,actorId) || AuthorialIntegrity.CharacterProtected(book,targetId) ||
            ReaderIntentions.Freedom(state) != NarrativeFreedom.Free ||
            actorId != scene.ViewpointId && targetId != scene.ViewpointId) return false;
        string contact = actorId == scene.ViewpointId ? targetId : actorId;
        var here = scene.At(state);
        if (here.People.Find(p => p.Id == contact && p.CanConverse) is not { } person ||
            !SocialInteractions.Identified(here,state,person) ||
            !ConfrontationAccess.CanSummon(book,here,state,contact,requirePrivacy:true) ||
            KnowledgeHistory.InCompany(here,state,actorId,targetId) ||
            !CharacterDialogue.CanConvey(here,actorId,targetId) ||
            !Attention.SoundReaches(here,state,actorId,targetId,strict:true)) return false;
        return true;
    }

    public static string? ConsciousDirection(BookEdition book, Reading state, string actorId, string targetId)
    {
        if (!PrivateDelivery(book,state,actorId,targetId) || book.FindScene(state.SceneId) is not {} scene) return null;
        var plans = Intentions(book,state,actorId,targetId);
        var view=Consider(book,state,scene,actorId,targetId,plans);
        if (view.Emotions.Any(e=>e.Suppressed && e.Intensity>=60))
            return "Keep the delivery even and the phrasing economical.";
        return view.Stance switch
        {
            "cautious" => "Keep the delivery measured. Leave room for uncertainty.",
            "reserved" => "Use spare, deliberate phrasing.",
            "receptive" => "Keep the delivery engaged without implying assent.",
            _ => null
        };
    }

    // Only rank already admissible initiatives for one private encounter.
    // Preserve the original order in a tie. A disposition alone can neither
    // pass a threshold nor revive a refused, expired or fulfilled intention.
    internal static ProfileObjective[] ConsiderInitiatives(BookEdition book, Reading state, string actor, string other,
        ProfileObjective[] eligible, IReadOnlyList<ProfileIntention> plans)
    {
        if (eligible.Length < 2 || !CanConsider(book,state,actor,other,out var here)) return eligible;
        var view = Consider(book,state,here,actor,other,plans);
        var projects = ProjectHistory(book,state,here,actor,other,plans);
        var expected=Expectation(book,state,actor,other);
        int Weight(ProfileObjective goal)
        {
            int interest = goal.Kind switch
            {
                "compare-account" when view.Stance == "cautious" => 12,
                "verify" or "limit" or "boundary" or "caution" when view.Stance == "cautious" => 8,
                "reciprocate" or "cooperation" when view.Stance is "cautious" or "reserved" => -8,
                "cooperation" when view.Stance == "receptive" && !goal.Factors.Any(f => f.Trait == "trust") => 6,
                _ => 0
            };
            // A looming obligation favours attending to existing business
            // before volunteering more. Deadlines use the story clock only.
            if (view.Commitments.Any(c => c.Kind == "my undertaking" && c.Status == "due soon") &&
                goal.Kind is "cooperation" or "reciprocate") interest = Math.Min(interest,-8);
            if (plans.Any(p => p.Status == "ready" && p.Kind == goal.Kind && p.OriginRevision == goal.FromRevision &&
                p.ExpiresMinute - state.Minute is >= 0 and <= 60)) interest += 4;
            if (goal.Kind is "limit" or "verify" or "boundary" &&
                view.Emotions.Any(e=>e.Kind is "apprehension" or "resentment" && e.Intensity>=75))
                interest=Math.Max(interest,12);
            if (goal.Kind is "cooperation" or "reciprocate" && interest>=0 &&
                view.Plans.Any(p=>p is { Kind:"maintain connection",Status:"active" }) &&
                view.Stance is not ("cautious" or "reserved"))
                interest=Math.Max(interest,10);
            // Projects can change the order only after the speaking,
            // privacy, capability and refusal gates have admitted a choice.
            if (goal.Kind=="recover-tool" && goal.FromRevision is int cause &&
                projects.Any(p=>p is {Goal:"maintain routine",Status:"blocked"} &&
                    cause>=p.Started && cause<=p.Updated && p.UnderPressure(state.Minute))) interest+=16;
            if (goal.Kind is "reciprocate" or "cooperation" &&
                projects.Any(p=>p.Goal=="honour commitment" && p.UnderPressure(state.Minute))) interest-=6;
            if (goal.Kind is "verify" or "caution" &&
                projects.Any(p=>p is {Relationship:"competition",Status:"active" or "adapting"})) interest+=6;
            if (goal.Kind is "compare-account" or "verify" && projects.Any(p=>
                p is {Goal:"resolve a question",Status:"adapting" or "blocked"} &&
                goal.FromRevision>=p.Started && goal.FromRevision<=p.Updated)) interest+=8;
            if (expected is {Confidence:>=60,Expected:"pressure" or "a need for caution"} &&
                goal.Kind is "verify" or "boundary" or "limit") interest+=6;
            if (expected is {Status:"challenged"} && goal.Kind is "clarification" or "reconsider") interest+=6;
            return Math.Clamp(goal.Priority + interest,1,100);
        }
        return eligible.Select(g => g with { Priority=Weight(g) }).OrderByDescending(g => g.Priority).ToArray();
    }
}
