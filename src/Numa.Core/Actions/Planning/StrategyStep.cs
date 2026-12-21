namespace Numa.Core;

// A strategy is private to one actor. Its named stages can appear in different
// scenes, under different plans and months apart in story time.
public sealed record StrategyStep(string Key, string From, string To, int Budget)
{
    public int Cost { get; init; }
    public int MinimumSpent { get; init; }
    public string? DelegateTo { get; init; }

    // A private choice can start or reset another actor's plan only if they
    // perceived it. Entry into a scene and scheduled follow-ups are separate.
    internal static bool CanReact(BookEdition book, StoryEventRule rule, Scene origin, Reading state)
    {
        if (book.FormatVersion < 16) return true;
        // A request has an attributed line of its own. A separate summary
        // used for general witnesses is optional for the named listener.
        if (rule.Initiative?.Request is { } request)
            return state.Turns.LastOrDefault() is { } turn && turn.FromSceneId == origin.Id &&
                book.FindScene(turn.SceneId)?.ViewpointId == origin.ViewpointId &&
                request.Heard(origin, state, rule.ActorId, turn);
        if (rule.Initiative is { } initiative)
            return initiative.MessageId != null || rule.ActorId == origin.ViewpointId ||
                PredictionLearning.Witnessed(state,origin,rule.ActorId);
        static bool Deliberate(StoryEventRule option) => option.Strategy != null ||
            option.Forecast is { Learns: true } or { Interprets: true };
        var requiresWitness = rule.PlanId == null ? Deliberate(rule) : book.Plans[rule.PlanId].Any(Deliberate);
        return !requiresWitness || rule.ActorId == origin.ViewpointId ||
            PredictionLearning.Witnessed(state, origin, rule.ActorId);
    }

    internal static void Validate(BookEdition book, IReadOnlyDictionary<string, Scene> scenes)
    {
        static bool Name(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 80 &&
            value.Trim() == value && !value.Any(char.IsControl);
        var steps = book.EventRules.Where(r => r.Strategy != null).ToArray();
        if (steps.Length == 0) return;
        var budgets = new Dictionary<(string Actor, string Key), int>();
        var possible = new HashSet<(string Actor, string Key, string Stage)>();
        foreach (var rule in steps)
        {
            var step = rule.Strategy!;
            var site = scenes[rule.SiteSceneId];
            var key = (rule.ActorId, step.Key);
            if (book.FormatVersion < 16 || rule.ActorId == site.ViewpointId || rule.LocationIndependent ||
                rule.OnEntry.Any(scene => scene != site.Id) ||
                rule.Expectation != null || rule.Recurrence != null || rule.Forecast?.WaitMinutes != null ||
                rule.Hint != null || rule.Opportunity != null ||
                !Name(step.Key) || !Name(step.From) || !Name(step.To) ||
                step.From is "finished" or "abandoned" || step.To is "start" or "recruited" ||
                step.Budget is < 1 or > 10000 || step.Cost < 0 || step.Cost > step.Budget ||
                step.MinimumSpent < 0 || step.MinimumSpent >= step.Budget ||
                step.From == "start" && step.MinimumSpent != 0 ||
                budgets.TryGetValue(key, out var budget) && budget != step.Budget)
                throw new BookValidationException($"'{rule.Id}' needs a private format 16 strategy with a consistent cost limit.");
            budgets[key] = step.Budget;
            if (step.From == "start") possible.Add((rule.ActorId, step.Key, "start"));

            // A request alone cannot recruit a character. The scheduled reply
            // must explicitly support it and both participants must understand.
            if (step.DelegateTo is { } helper &&
                (step.Cost != 0 || step.To == "abandoned" || rule.Exchange is not [var ask, var reply] ||
                 ask.SpeakerId != rule.ActorId || ask.ToId != helper || ask.MisunderstoodAs != null ||
                 reply.SpeakerId != helper || reply.ToId != rule.ActorId || reply.Intent != "support" ||
                 reply.MisunderstoodAs != null || reply.IfResponse != null ||
                 !steps.Any(r => r.ActorId == helper && r.Strategy!.Key == step.Key && r.Strategy.From == "recruited") ||
                 steps.Any(r => r.Strategy!.Key == step.Key && (r.ActorId == helper && r.Strategy.From == "start" ||
                     r.ActorId != rule.ActorId && r.Strategy.DelegateTo == helper))))
                throw new BookValidationException($"'{rule.Id}' needs an understood invitation, explicit assent and a helper's next step.");
        }

        // Permit setbacks and retries. Every stage must have an entry path,
        // including a helper's first stage through the original invitation.
        int count;
        do
        {
            count = possible.Count;
            foreach (var rule in steps)
            {
                var step = rule.Strategy!;
                if (!possible.Contains((rule.ActorId, step.Key, step.From))) continue;
                possible.Add((rule.ActorId, step.Key, step.To));
                if (step.DelegateTo != null) possible.Add((step.DelegateTo, step.Key, "recruited"));
            }
        } while (possible.Count != count);
        foreach (var rule in steps)
            if (!possible.Contains((rule.ActorId, rule.Strategy!.Key, rule.Strategy.From)))
                throw new BookValidationException($"'{rule.Id}' has no entry into this strategy stage.");
    }

    private bool Applies(SocialChange change, Reading state, string actor, int minute) =>
        change.ActorId == actor && change.Key == Key && change.Strategy != null &&
        change.Revision <= state.Revision && change.Minute <= minute;

    private SocialChange? Current(Reading state, string actor, int minute) =>
        state.SocialHistory.FindLast(s => Applies(s, state, actor, minute));

    internal static bool WillCooperate(Reading state, string actor, string other) =>
        CharacterReality.Identity(state, actor, other) is not { State: not "recognized" } &&
        Negotiations.Willing(state, actor, other);

    internal bool Available(Reading state, string actor, int? dueMinute = null)
    {
        // A tentative plan only knows the present. An event inside a long turn
        // only knows the steps taken by the time it runs.
        int minute = Math.Min(state.Minute, dueMinute ?? state.Minute);
        var receipt = Current(state, actor, minute);
        var current = receipt?.Strategy;
        if ((current?.Stage ?? "start") != From || (current?.Spent ?? 0) < MinimumSpent) return false;
        // The helper may reconsider before taking up the assignment. Later
        // stages belong to the helper's own strategy, independent of the inviter.
        var now = minute == state.Minute ? state : state with { Minute = minute };
        if (From == "recruited" && !WillCooperate(now, actor, receipt!.SubjectId)) return false;
        // Only the planner's own opinion is available when comparing options.
        return DelegateTo == null || WillCooperate(now, actor, DelegateTo) &&
            !state.SocialHistory.Exists(s => s.SubjectId == DelegateTo && Applies(s, state, actor, minute));
    }

    internal Reading Advance(StoryEventRule rule, Reading state, int minute)
    {
        int spent = (Current(state, rule.ActorId, minute)?.Strategy?.Spent ?? 0) + Cost;
        // The budget is the actor's tolerance for cumulative setbacks. The
        // latest cost has already been paid, including when it ends the effort.
        var next = To != "finished" && spent >= Budget ? "abandoned" : To;
        var history = new List<SocialChange>(state.SocialHistory)
        {
            new(state.Revision, rule.SiteSceneId, Key, rule.ActorId, DelegateTo ?? rule.ActorId, "strategy")
                { Minute = minute, Strategy = new(next, spent, rule.Id) }
        };
        if (DelegateTo != null)
            history.Add(new(state.Revision, rule.SiteSceneId, Key, DelegateTo, rule.ActorId, "strategy")
                { Minute = minute, Strategy = new("recruited", 0, rule.Id) });
        return state with { SocialHistory = history };
    }
}

public sealed record StrategyProgress(string Stage, int Spent, string RuleId);
