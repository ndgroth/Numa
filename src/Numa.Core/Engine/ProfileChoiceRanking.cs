namespace Numa.Core;

public sealed record ChoiceContribution(string Trait, int Value, int Adjustment, string? TargetId)
{
    public int? Usual { get; init; }
    public string? Evidence { get; init; }
}
public sealed record ChoicePreference(int Score, bool Skipped, IReadOnlyList<ChoiceContribution> Contributions);

public static partial class ProfileTimeline
{
    // This is a current diagnostic for the private editor. It is neither a
    // prediction of the result nor an explanation of a previously saved order.
    public static ChoicePreference? ExplainChoice(BookEdition book, Reading state, string actionId) =>
        ExplainChoices(book, state, [actionId]).GetValueOrDefault(actionId);

    public static IReadOnlyDictionary<string, ChoicePreference> ExplainChoices(BookEdition book, Reading state,
        IReadOnlyList<string> actionIds)
    {
        var result = new Dictionary<string, ChoicePreference>(StringComparer.Ordinal);
        if (actionIds.Count == 0 || book.FindScene(state.SceneId) is not { } scene ||
            ProfileChoiceRanking.For(book, scene, state) is not { } ranking) return result;
        var requested = actionIds.Take(StoryEngine.MaximumSuggestions).ToHashSet(StringComparer.Ordinal);
        var pool = ReadingControls.AfterInterventions(scene, StoryEngine.MenuPool(book, state));
        foreach (var action in pool)
        {
            if (!requested.Remove(action.Id)) continue;
            bool skipped = state.Turns.TakeLast(8).Any(t => t.FromSceneId == scene.Id && t.ActionId != action.Id &&
                t.Offered?.Contains(action.Id) == true);
            result.Add(action.Id, ranking.Explain(action, skipped));
            if (requested.Count == 0) break;
        }
        return result;
    }
}

// One ranking pass for one eligible pool. This class never evaluates an
// outcome, opens a route, or alters the action selected by the reader.
internal sealed class ProfileChoiceRanking
{
    private readonly BookEdition book;
    private readonly Scene scene;
    private readonly Reading state;
    private readonly ActiveProfile personal;
    private readonly Dictionary<string, (ActiveProfile All, ActiveProfile Direct)> contacts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BehaviorBaseline> history = new(StringComparer.Ordinal);
    private readonly int? deadline;
    private IReadOnlyList<ProfilePrinciple>? principles;

    private ProfileChoiceRanking(BookEdition book, Scene scene, Reading state)
    {
        this.book = book;
        this.scene = scene.At(state);
        this.state = state;
        personal = ProfileTimeline.Active(book, state, scene.ViewpointId);
        if (state.SocialHistory.Count > 0 && ReaderIntentions.Available(scene, state))
            deadline = new ChoiceSchedule(book, scene, state).NextDeadline;
    }

    internal static ProfileChoiceRanking? For(BookEdition book, Scene scene, Reading state) =>
        ProfileTimeline.Enabled(book, state) && !PovChoices.IsPicker(book, scene) &&
        ReaderIntentions.Freedom(state) != NarrativeFreedom.Faithful ? new(book, scene, state) : null;

    private static int Weight(int? value) => value switch
    {
        >= 85 => 2, >= 65 => 1, <= 15 => -2, <= 35 => -1, _ => 0
    };

    internal static int Adjusted(int preference, bool skipped) => skipped ? Math.Min(0, preference) : preference;

    internal ChoicePreference Explain(StoryAction action, bool skipped)
    {
        var reasons = new List<ChoiceContribution>();
        return new(Adjusted(Score(action, reasons), skipped), skipped, reasons.ToArray());
    }

    internal int Preference(StoryAction action) => Score(action, null);

    private int Score(StoryAction action, List<ChoiceContribution>? reasons)
    {
        if (ProfileIntent.Read(book, scene, state, action) is not { } aim) return 0;
        int score = 0;

        void Apply(string trait, int? value, int direction, string? target)
        {
            if (value is not int current) return;
            int effective = current;
            int? usual = null;
            if (state.Revision > 0 && ProfileCharacteristic.Find(trait) != null &&
                ProfileTimeline.UsesBaseline(state, scene.ViewpointId, target))
            {
                if (!history.TryGetValue(target ?? "", out var baseline))
                    history[target ?? ""] = baseline = ProfileTimeline.BehaviorBaseline(book, state, scene.ViewpointId, target);
                effective = ProfileTimeline.Salience(baseline, trait, current);
                if (Weight(effective) != Weight(current)) usual = baseline.Typical(trait);
            }
            int change = direction * Weight(effective);
            if (change == 0) return;
            score += change;
            reasons?.Add(new(trait, current, change, target) { Usual = usual });
        }
        void Personal(string key, int direction = 1) => Apply(key, personal.Personal(key), direction, null);

        // A demonstrated preference can break a tie among eligible actions.
        // Do not turn a principle into a percentage or an eligibility rule.
        if (state.Revision >= 2 && ProfileTimeline.UsesBaseline(state, scene.ViewpointId, null))
        {
            foreach (var (kind, supports) in ProfileTimeline.PracticeSignals(aim))
            {
                principles ??= ProfileTimeline.Principles(book, state, scene.ViewpointId);
                if (principles.FirstOrDefault(p => p.Active && !p.Boundary && p.Kind == kind) is not { } principle)
                    continue;
                int change = supports ? 1 : -1;
                score += change;
                reasons?.Add(new(kind, principle.Examples, change, null)
                    { Evidence = $"{principle.Principle} · {principle.Examples} earlier choices" });
                break;
            }
        }

        if (aim.Investigate || aim.Ask) Personal("curiosity");
        if (aim.Investigate) Personal("attention");
        if (aim.Verify) Personal("skepticism");
        if (aim.Verify || aim.Reasoning == ProfileIntent.Thought.Analyse) Personal("deduction");
        switch (aim.Reasoning)
        {
            case ProfileIntent.Thought.Analyse:
                Personal("intelligence");
                break;
            case ProfileIntent.Thought.Weigh:
                Personal("wisdom");
                break;
            case ProfileIntent.Thought.Plan:
                Personal("resourcefulness");
                Personal("imagination");
                break;
            case ProfileIntent.Thought.Imagine:
                Personal("imagination");
                break;
            case ProfileIntent.Thought.Improvise:
                Personal("resourcefulness");
                break;
        }
        if (aim.Persist)
        {
            Personal("determination");
            Personal("resilience");
            Personal("hope");
        }
        if (aim.Wait) Personal("patience");
        if (aim.Confide)
        {
            Personal("honesty");
            Personal("secrecy", -1);
        }
        if (aim.Conceal) Personal("secrecy");
        if (aim.Challenge || aim.Direct) Personal("confidence");
        if (aim.Challenge) Personal("anger");
        if (aim.Challenge || aim.Danger) Personal("courage");
        switch (aim.Aim)
        {
            case ProfileIntent.Purpose.Advance:
                Personal("ambition");
                Personal("hope");
                break;
            case ProfileIntent.Purpose.Deceive:
                Personal("honesty", -1);
                Personal("honour", -1);
                break;
            case ProfileIntent.Purpose.Honour:
                Personal("honour");
                break;
            case ProfileIntent.Purpose.Cheat:
                Personal("honour", -1);
                break;
            case ProfileIntent.Purpose.Apologize:
                Personal("remorse");
                break;
            case ProfileIntent.Purpose.SeekSupport:
                Personal("anxiety");
                break;
            case ProfileIntent.Purpose.Regroup:
                Personal("selfControl");
                break;
            case ProfileIntent.Purpose.Mourn:
                Personal("grief");
                break;
        }

        // A person can face danger without wanting to ignore precautions.
        // Recognising a trade-off is separate from knowing its outcome.
        if (aim.Danger) Personal("fear", -1);
        // A frightened character with resolve can still face the danger.
        // A shortcut that ignores the hazard remains a different proposal.
        if (aim.Danger && !aim.Reckless && personal.Personal("fear") >= 65 && personal.Personal("courage") >= 65)
            Personal("determination");
        if (aim.Reckless)
        {
            Personal("recklessness", 2);
            Personal("selfControl", -1);
            Personal("wisdom", -1);
        }
        if (aim.Caution)
        {
            Personal("wisdom");
            Personal("recklessness", -1);
        }
        if (aim.Gain)
        {
            Personal("greed", 2);
            if (personal.Personal("greed") >= 65 && (aim.Reckless || aim.Danger))
                Personal("recklessness");
        }
        else if (aim.ShareProceeds) Personal("greed", -1);
        bool late = deadline is int due && WorldRules.Duration(scene, action) > due - state.Minute;
        if (late != aim.Caution) Personal("carelessness", late ? 1 : -1);
        if (late != aim.Help) Personal("duty", late ? -1 : 1);

        // Eligibility is already fixed. Use the same effort that the physical
        // rules charge after practice and clothing adjustments. Without a
        // demand, only a plainly stated physical task can supply a cue.
        var body = scene.World?.Body;
        var demand = body?.Demands.FirstOrDefault(d => d.ActionId == action.Id);
        int? effort = demand == null ? null : Embodiment.Effort(scene, state, demand);
        bool recovering = effort < 0 || effort == null && aim.Effort == ProfileIntent.Exertion.Rest;
        bool moving = aim.Effort == ProfileIntent.Exertion.Move;
        bool lifting = aim.Effort == ProfileIntent.Exertion.Lift;
        bool sustained = aim.Effort == ProfileIntent.Exertion.Sustain || body != null &&
            effort > 0 && effort * 3 >= body.Endurance - Embodiment.Current(body, scene, state).Fatigue;
        if (recovering || effort > 0 || effort == null && (moving || lifting || sustained))
        {
            int direction = recovering ? -1 : 1;
            Personal("energy", direction);
            if (personal.Personal("pain") >= 65) Personal("pain", -direction);
            if (sustained && !recovering) Personal("endurance");
            if (moving && !recovering) Personal("mobility");
            if (lifting && !recovering) Personal("strength");
        }

        if (aim.Partner is { } partner)
        {
            if (!contacts.TryGetValue(partner, out var contact))
                contacts.Add(partner, contact = (ProfileTimeline.Active(book, state, scene.ViewpointId, partner),
                    ProfileTimeline.Direct(book, state, scene.ViewpointId, partner)));
            void Toward(string key, int direction = 1) => Apply(key, contact.All.Directed(key), direction, partner);
            // Do not count a composite estimate again when its sources
            // already influence this proposal. Direct edits remain effective.
            void Explicit(string key, int direction = 1) => Apply(key, contact.Direct.Directed(key), direction, partner);
            if (aim.Ask || aim.Confide)
            {
                Toward("trust");
                Toward("respect");
                Toward("contempt", -1);
            }
            if (aim.Confide)
            {
                Toward("suspicion", -1);
                Explicit("emotionalSafety");
                Explicit("vulnerability", -1);
                if (contact.All.Directed("predictability") is >= 65 &&
                    ProfileTimeline.ConfidingDirection(book, state, partner, action) is var direction && direction != 0)
                    Toward("predictability", direction);
            }
            if (aim.Ask && ProfileTimeline.UsesBaseline(state, scene.ViewpointId, partner) &&
                ProfileTimeline.Perception(book, state, scene.ViewpointId, partner, "dismissiveness") is
                    { Confidence: >= 35, Perceived: >= 65 } brushOff)
                Apply("perceivedDismissiveness", brushOff.Perceived, -1, partner);
            if (aim.Help || aim.Share)
            {
                Toward("kindness");
                Toward("loyalty");
                Toward("affection");
                Toward("resentment", -1);
                Explicit("emotionalInvestment");
            }
            if (aim.Help)
            {
                Toward("compassion");
                Toward("protectiveness");
            }
            if (aim.Challenge)
            {
                Toward("suspicion");
                Toward("resentment");
                Toward("trust", -1);
                Toward("intimidation", -1);
                Toward("perceivedAuthority", -1);
            }
            if (aim.Direct)
            {
                Toward("authority");
                Toward("domination");
                Toward("haughtiness");
                Explicit("powerImbalance");
            }
            if (aim.Aim == ProfileIntent.Purpose.Deceive) Toward("deception");
            if (aim.Aim == ProfileIntent.Purpose.Manipulate) Toward("manipulation");
            if (aim.Aim == ProfileIntent.Purpose.SeekSupport)
            {
                Toward("dependence");
                Explicit("emotionalDependence");
                if (!aim.Confide) Explicit("emotionalSafety");
                if (contact.Direct.Directed("dependence") >= 65 &&
                    contact.Direct.Directed("dependencyAwareness") >= 65)
                    Explicit("dependencyAwareness");
            }
            if (state.Revision > 0 && (aim.Verify || aim.Confide || aim.Challenge ||
                aim.Aim == ProfileIntent.Purpose.SeekSupport))
            {
                var social = ProfileTimeline.SocialInfluence(book, state, scene.ViewpointId, partner);
                if (aim.Verify && social.Doubt >= 65) Apply("accountDoubt", social.Doubt, 1, partner);
                if (aim.Confide && personal.Enabled && contact.Direct.Directed("trust") == null)
                    Apply("observedReputation", social.Reputation, 1, partner);
                if (contact.Direct.Directed("dependence") == null && social.Reliance >= 65 &&
                    (aim.Challenge || aim.Aim == ProfileIntent.Purpose.SeekSupport))
                    Apply("observedReliance", social.Reliance, aim.Challenge ? -1 : 1, partner);
            }
            // Only the viewpoint's impression of the other person's
            // conduct is available here, never the other person's score.
            if ((aim.Confide || aim.Challenge || aim.Aim == ProfileIntent.Purpose.SeekSupport) &&
                ProfileTimeline.UsesBaseline(state, scene.ViewpointId, partner) &&
                ProfileTimeline.Perception(book, state, scene.ViewpointId, partner) is
                    { Confidence: >= 35, Perceived: >= 65 } impression)
                Apply("perceivedContempt", impression.Perceived, aim.Challenge ? 1 : -1, partner);
        }
        return Math.Clamp(score, -3, 3);
    }
}
