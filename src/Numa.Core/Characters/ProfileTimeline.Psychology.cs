namespace Numa.Core;

public sealed record ProfileSituation(bool Present, bool InCompany, bool UnderPressure, bool Interrupted,
    string Description)
{
    public IReadOnlyList<string> Conditions { get; init; } = [];
}

public sealed record ProfileDrive(string Kind, string Aim, string Tactic, int Priority,
    IReadOnlyList<ProfileFactor> Factors);

public sealed record ProfilePsychology(int Chapter, int Minute, IReadOnlyList<ProfileFactor> Factors,
    ProfileSituation Situation, IReadOnlyList<ProfileDrive> Motivations)
{
    public IReadOnlyList<ProfileConflict> Conflicts { get; init; } = [];
    public ProfileAnticipation? Anticipation { get; init; }
}

public static partial class ProfileTimeline
{
    // Attention to an unusual change affects priority, never the displayed
    // percentage. Require a repeated observation before using a norm.
    internal static int Salience(BehaviorBaseline baseline, string trait, int value)
    {
        if (baseline.Count(trait) < 2 || baseline.Deviation(trait, value) is not int difference)
            return value;
        return Math.Clamp(value + Math.Clamp(difference / 4, -6, 14), 0, 100);
    }

    // A snapshot for the private editor. The writer receives only a choice
    // of phrasing. Absence, a broken channel or a disabled profile still
    // prevents a character from intervening.
    public static ProfilePsychology Psychology(BookEdition book, Reading state, string actorId, string? targetId = null)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || actorId == targetId ||
            book.FindScene(state.SceneId) is not { } scene)
            return new(0, 0, [], new(false, false, false, false, "No current encounter."), []);
        var active = Active(book, state, actorId, targetId);
        var factors = new List<ProfileFactor>();
        foreach (var trait in ProfileCharacteristic.Defaults)
        {
            var value = trait.Directed ? active.Directed(trait.Key) : active.Personal(trait.Key);
            if (value is int n) factors.Add(new(trait.Key, n, trait.Directed));
        }
        var context = Situation(book, state, actorId, targetId, false);
        if (context.Present && (actorId == scene.ViewpointId || targetId == scene.ViewpointId))
            context = context with
            {
                Conditions = Situations.Visible(book, scene, state,
                    actorId == scene.ViewpointId ? targetId : actorId, limit: 6)
            };
        var motives = new Motives(book, state, actorId, targetId, active, context);
        var drives = motives.Drives.ToList();
        if (targetId != null && context.Present && !context.Interrupted)
            foreach (var goal in Objectives(book, state, actorId, targetId))
                drives.Add(new(goal.Kind, goal.Aim, goal.Tactic, goal.Priority, goal.Factors));
        var next = targetId == null ? null : Anticipation(book, state, actorId, targetId);
        if (next != null)
            drives.Add(new("anticipation", $"Anticipate {next.Expected.ToLowerInvariant()}",
                next.Reason, next.Intensity, []));
        return new(scene.Chapter, Elapsed(book, state), factors.ToArray(), context,
            drives.OrderByDescending(d => d.Priority).DistinctBy(d => d.Kind).Take(6).ToArray())
        {
            Conflicts = Conflicts(active).Take(4).ToArray(), Anticipation = next
        };
    }

    private static ProfileSituation Situation(BookEdition book, Reading state, string actor, string? target, bool pressure)
    {
        var scene = book.FindScene(state.SceneId)!.At(state);
        bool Known(string id) => id == scene.ViewpointId || scene.People.Find(p => p.Id == id) is { } p &&
            SocialInteractions.Recognized(scene, state, p) && !DiscreetAddress.Restricted(scene, state, id);
        bool present = !scene.Ending && state.Branch == null && Known(actor) && (target == null || Known(target));
        bool company = present && target != null && KnowledgeHistory.InCompany(scene, state, actor, target);
        bool interrupted = present && CharacterReality.Interrupted(state);
        bool recent = present && target != null && UsesBaseline(state, actor, target) &&
            Episodes(book, state, actor, target).Any(e => !e.Resolved && e.Kind == "pressure" &&
                e.Chapter == scene.Chapter && e.SceneId == scene.Id && e.Revision >= state.Revision - 2 &&
                e.Revision > 0 && e.Revision <= state.Turns.Count &&
                state.Minute - state.Turns[e.Revision - 1].Minute is >= 0 and <= 30);
        string description = !present ? "Outside the current encounter." :
            interrupted ? "An interruption limits the exchange." :
            target == null ? "Present in the current scene." :
            company ? "Other people can be seen nearby." : "No visible company in this exchange.";
        if (present && (pressure || recent)) description += " A recent demand still weighs on the exchange.";
        return new(present, company, pressure || recent, interrupted, description);
    }

    // One aggregation for a family of compatible motives. Corroboration
    // matters, but ten faint signals cannot swamp one strong one. Compare
    // only with the same actor's earlier experience in the same scope.
    private sealed class Motives(BookEdition book, Reading state, string actor, string? target,
        ActiveProfile active, ProfileSituation situation)
    {
        private BehaviorBaseline? baseline;
        private IReadOnlyList<ProfileContextPattern>? contexts;
        private readonly Dictionary<string, Signal?> signals = new(StringComparer.Ordinal);

        internal Signal? Find(string kind)
        {
            if (signals.TryGetValue(kind, out var saved)) return saved;
            Signal? signal = kind switch
            {
                "cooperation" => Pull("kindness", "affection", "loyalty", "respect", "trust", "gratitude", "compassion"),
                "distance" => Pull("dismissiveness", "contempt", "disregard"),
                "impulse" => situation.UnderPressure ? Pull("anger", "quickTemper") : Pull("anger"),
                "restraint" => Pull("selfControl", "patience"),
                "influence" => Pull("manipulation", "deception", "leverage", "domination"),
                "caution" => situation.UnderPressure ?
                    Pull("haughtiness", "coerciveness", "suspicion", "resentment", "skepticism",
                         "pride", "rivalry", "revenge", "jealousy") :
                    Pull("haughtiness", "coerciveness", "suspicion", "resentment", "skepticism"),
                "authority" => Pull("authority", "curiosity"),
                "safety" => Pull("submissiveness", "anxiety", "dependence", "fear", "intimidation", "vulnerability"),
                "resolve" => Pull("courage", "determination", "resilience", "duty"),
                "privacy" => Pull("secrecy", "protectiveness"),
                "interest" => Pull("greed", "ambition"),
                "judgment" => Pull("wisdom", "intelligence", "deduction", "attention"),
                "repair" => Pull("remorse", "forgiveness"),
                _ => null
            };
            signals.Add(kind, signal);
            return signal;
        }

        internal Signal? Strong(string kind) => Find(kind) is { Strength: >= 75 } s ? s : null;
        internal int Strength(string kind) => Find(kind)?.Strength ?? 0;

        private Signal? Pull(params ReadOnlySpan<string> keys)
        {
            if (!active.Enabled) return null;
            ProfileFactor? first = null, second = null;
            int highest = 0, next = 0;
            foreach (var key in keys)
            {
                if (active.Value(key) is not int value || value <= 50) continue;
                bool directed = active.Directed(key) != null;
                int effective = value;
                ProfileContextPattern? pattern = null;
                if (state.Revision > 0 && UsesBaseline(state, actor, directed ? target : null))
                {
                    baseline ??= BehaviorBaseline(book, state, actor, target);
                    effective = Salience(baseline, key, value);
                    if (target != null && situation.Present && state.Revision >= 4)
                    {
                        contexts ??= ContextPatterns(book, state, actor, target);
                        pattern = contexts.FirstOrDefault(e => e.Trait == key);
                        if (pattern != null)
                        {
                            // Soften or emphasize an existing drive only. A
                            // repeated display can never create a score.
                            int adjustment = Math.Clamp((pattern.Typical - pattern.Elsewhere) / 5, -10, 10);
                            effective = Math.Clamp(effective + adjustment, 0, 100);
                        }
                    }
                }
                if (effective <= 50) continue;
                var factor = new ProfileFactor(key, value, directed)
                {
                    Usual = effective == value ? null : pattern?.Typical ?? baseline?.Typical(key),
                    Context = pattern?.Context, ContextRevision = pattern?.Revision
                };
                if (effective > highest) (first, highest, second, next) = (factor, effective, first, highest);
                else if (effective > next) (second, next) = (factor, effective);
            }
            if (first == null) return null;
            int reinforcement = Math.Max(0, next - 50) / 2;
            return new(first, reinforcement == 0 ? null : second) { Strength = Math.Min(100, highest + reinforcement) };
        }

        internal IEnumerable<ProfileDrive> Drives
        {
            get
            {
                foreach (var (kind, aim, tactic) in Aims)
                {
                    if (Find(kind) is not { } signal) continue;
                    int priority = signal.Strength;
                    int Opponent(string other) => Math.Max(0, Strength(other) - 50);
                    priority += kind switch
                    {
                        "cooperation" => -Opponent("distance") / 2 - Opponent("caution") / 3,
                        "distance" => -Opponent("cooperation") / 2,
                        "impulse" => (situation.UnderPressure ? 10 : 0) - Opponent("restraint"),
                        "restraint" => Opponent("impulse") / 4,
                        "privacy" => situation.InCompany ? 12 : -12,
                        "safety" => (situation.UnderPressure ? 10 : 0) - Opponent("resolve") / 3,
                        "resolve" => -Opponent("safety") / 4,
                        _ => 0
                    };
                    if (priority < 50) continue;
                    yield return new(kind, aim, tactic, Math.Min(100, priority),
                        signal.Second is { } second ? [signal.First, second] : [signal.First]);
                }
                var strain = active.Personal("pain");
                var energy = active.Personal("energy");
                if (strain >= 65 || energy <= 35)
                {
                    var causes = new List<ProfileFactor>();
                    if (strain is >= 65 and int pain) causes.Add(new("pain", pain, false));
                    if (energy is <= 35 and int level) causes.Add(new("energy", level, false));
                    yield return new("recovery", "Conserve energy", "Look for a pause or a less demanding way forward.",
                        Math.Max(strain ?? 0, 100 - (energy ?? 100)), causes);
                }
            }
        }

        private static readonly (string Kind, string Aim, string Tactic)[] Aims =
        [
            ("cooperation", "Keep a connection", "Give the other person room to explain."),
            ("distance", "Limit contact", "Keep the answer brief and avoid a new commitment."),
            ("impulse", "Push back", "Answer the immediate provocation."),
            ("restraint", "Keep composure", "Pause before reacting."),
            ("influence", "Steer the discussion", "Invite the other person to reveal more first."),
            ("caution", "Test a claim", "Look for evidence before relying on an answer."),
            ("authority", "Keep the initiative", "Lead with a question."),
            ("safety", "Avoid exposure", "Check what could go wrong before committing."),
            ("resolve", "See the task through", "Look for a way past the obstacle."),
            ("privacy", "Control disclosure", "Wait for a suitable place to talk."),
            ("interest", "Protect a personal interest", "Clarify the proposed benefit and cost."),
            ("judgment", "Understand the situation", "Check a detail against earlier evidence."),
            ("repair", "Repair a strained connection", "Leave room for an acknowledgement.")
        ];
    }
}
