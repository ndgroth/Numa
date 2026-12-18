using System.Text.Json.Serialization;

namespace Numa.Core;

// A forecast is the planning character's estimate. The selected event remains the
// sole authority for the real outcome, including how a witness actually responds.
public sealed record PredictedReaction(string SubjectId, string Response, int TrustEffect = 0);

public sealed record ProjectedOutcome(string Priority, int Weight, int Value, int Likelihood = 100)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MotiveRequirement? Motive { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PredictionTest? Learning { get; init; }
    public PredictedReaction? Reaction { get; init; }
    public AccountRequirement? Belief { get; init; }
    public SituationRequirement? Situation { get; init; }
    public MentalEstimate? Estimate { get; init; }

    internal int? Chance(Reading state, string actor)
    {
        // A stale report may be wrong. Use only what this actor has observed.
        if (!CharacterAccounts.Matches(state, Belief) ||
            Motive != null && !Motive.Matches(state, actor) ||
            Estimate is { } estimate && !SocialDynamics.Expects(state, actor, estimate) ||
            Situation is { } condition && (Situations.Last(state, condition.SituationId, actor) is not { } last ||
                !Situations.Matches(last, condition))) return null;

        int likelihood = Likelihood;
        if (Reaction is { } reaction)
        {
            var opinion = SocialDynamics.Attitude(state, actor, reaction.SubjectId);
            int confidence = opinion.Trust + opinion.Loyalty - opinion.Suspicion;
            likelihood += reaction.TrustEffect * confidence;
        }
        return Math.Clamp(likelihood + (Learning?.Adjustment(state, actor) ?? 0), 0, 100);
    }
}

public sealed record PlanForecast(IReadOnlyList<ProjectedOutcome> Outcomes, int? WaitMinutes = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlanSchedule? Schedule { get; init; }
    public string? Evidence { get; init; }
    [JsonIgnore]
    public bool Learns => Outcomes?.Any(effect => effect?.Learning != null) == true;
    [JsonIgnore]
    public bool Interprets => Outcomes?.Any(effect => effect?.Motive != null || effect?.Learning?.HasSequence == true) == true;

    public static string? Problem(IEnumerable<PlanForecast?> alternatives, string actor, Func<string, bool> present,
        string? choicePassage = null)
    {
        static bool Text(string? text, int limit) => !string.IsNullOrWhiteSpace(text) && text.Length <= limit &&
            text.Trim() == text && !text.Any(char.IsControl);

        var priorities = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        bool canWait = false;
        foreach (var forecast in alternatives)
        {
            if (forecast?.Outcomes is not { Count: >= 1 and <= 12 })
                return "Every option in a forecast plan needs one to twelve projected outcomes.";
            if (forecast.Schedule is { } schedule && (!schedule.Valid || forecast.WaitMinutes != null))
                return "A schedule needs a bounded forecast of work, preparation, travel and interruption time.";
            if (choicePassage != null && forecast.Schedule?.Execution != null)
                return "Only a character event can reserve time for independent work.";
            if (forecast.Learns && forecast.WaitMinutes != null)
                return "A waiting option cannot start an observation.";
            var tests = new HashSet<(string Subject, string Task, string Context)>();
            if (choicePassage != null && (forecast.WaitMinutes != null ||
                forecast.Evidence is not { Length: >= 3 and <= 500 } quote || !choicePassage.Contains(quote, StringComparison.Ordinal)))
                return "Each choice forecast needs an exact local citation. Reconsideration belongs to a scheduled plan.";
            if (forecast.WaitMinutes != null)
            {
                if (canWait || forecast.WaitMinutes is < 1 or > 525600)
                    return "A plan may reconsider once, after a positive, bounded delay.";
                canWait = true;
            }
            foreach (var effect in forecast.Outcomes)
            {
                if (effect == null || !Text(effect.Priority, 80) || effect.Weight is < 1 or > 10 ||
                    effect.Value is < -100 or 0 or > 100 || effect.Likelihood is < 1 or > 100 ||
                    priorities.TryGetValue(effect.Priority, out int weight) && weight != effect.Weight)
                    return "Each priority needs a consistent weight, a signed value and a likelihood from 1 to 100.";
                priorities[effect.Priority] = effect.Weight;
                if (effect.Learning is { } test && (!test.Valid(actor, present) ||
                    !tests.Add((test.SubjectId, test.Task, test.Context)) ||
                    effect.Reaction is { } expected && expected.SubjectId != test.SubjectId))
                    return "A prediction needs one distinct subject, task and context with a bounded observation period.";
                if (effect.Motive is { } motive && !motive.Valid(actor, present) ||
                    effect.Belief is { } belief && (belief.CharacterId != actor ||
                        !Text(belief.Topic, 80) || !Text(belief.Text, 600)) ||
                    effect.Estimate is { } estimate && !estimate.IsValid(actor, present) ||
                    effect.Reaction is { } reaction && (string.IsNullOrWhiteSpace(reaction.SubjectId) ||
                        reaction.SubjectId == actor || !present(reaction.SubjectId) ||
                        !Text(reaction.Response, 240) || reaction.TrustEffect is < -10 or > 10))
                    return "A forecast needs the actor's own evidence and a locally identified counterpart.";
            }
        }
        return null;
    }

    internal static void ValidateChoices(BookEdition book)
    {
        var shared = book.Rules.Where(r => r.Action.Forecast != null).ToArray();
        foreach (var scene in book.Scenes)
        {
            if (shared.Length == 0 && scene.Actions.All(a => a.Forecast == null)) continue;
            var forecasts = scene.Actions.Concat(shared.Where(rule => rule.AppliesTo(scene)).Select(rule => rule.Action))
                .Select(action => action.Forecast).OfType<PlanForecast>().ToArray();
            if (forecasts.Length == 0) continue;
            if (book.FormatVersion < 21 && forecasts.Any(f => f.Schedule != null))
                throw new BookValidationException($"'{scene.Id}' needs format 21 for scheduled forecasts.");
            if (book.FormatVersion < 15 || scene.Interventions.Count != 0 || scene.ViewpointId == "source-narrator")
                throw new BookValidationException($"'{scene.Id}' needs a format 15 character scene for choice forecasts.");
            if (Problem(forecasts, scene.ViewpointId, actor => actor == scene.ViewpointId ||
                    scene.People.Any(p => p.Id == actor), scene.Passage) is { } problem)
                throw new BookValidationException($"'{scene.Id}' · {problem}");
        }
    }

    internal static void Validate(BookEdition book, StoryEventRule rule)
    {
        if (rule.Forecast is not { } forecast) return;
        if (forecast.Schedule != null && book.FormatVersion < 21)
            throw new BookValidationException($"'{rule.Id}' needs format 21 for scheduled forecasts.");
        if (book.FormatVersion < 15 || rule.PlanId == null || rule.LocationIndependent ||
            forecast.Evidence != null && forecast.Evidence != rule.Evidence)
            throw new BookValidationException($"'{rule.Id}' needs a local format 15 plan for its forecast.");
        if (forecast.WaitMinutes != null && (rule.Add.Count + rule.Remove.Count + rule.Discoveries.Count +
                rule.SituationChanges.Count + rule.Witnesses.Count > 0 || rule.Contest != null || rule.Permanent ||
                rule.Practice != null || rule.Reactions != null || rule.Exchange != null || rule.Fulfils != null ||
                book.EventChildren[rule.Id].Any()))
            throw new BookValidationException($"'{rule.Id}' must wait without committing an effect or reserving a resource.");
    }

    internal (decimal Score, string Reason) Evaluate(Reading state, string actor)
    {
        decimal total = 0;
        decimal strongest = 0;
        string reason = "No supporting observations";
        foreach (var effect in Outcomes)
        {
            if (effect.Chance(state, actor) is not int likelihood) continue;
            decimal contribution = effect.Weight * effect.Value * likelihood / 100m;
            total += contribution;
            if (Math.Abs(contribution) <= strongest) continue;
            strongest = Math.Abs(contribution);
            reason = effect.Priority + (effect.Reaction == null ? "" : " · " + effect.Reaction.Response);
        }
        return (total * (Schedule?.Priority ?? 1), reason);
    }
}
