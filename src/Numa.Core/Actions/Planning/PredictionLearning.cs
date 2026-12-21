using System.Text.Json.Serialization;

namespace Numa.Core;

internal readonly record struct PredictionKey(string Observer, string Subject, string Task, string Context);

// The task and circumstances name the author's unit of learning. Two people
// can have different estimates for the same task, even in the same scene.
public sealed record PredictionTest(string SubjectId, string Task, string Context,
    StoryTrigger Success, StoryTrigger Failure, int WithinMinutes)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StoryTrigger? Reminder { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StoryTrigger? DeliberateFailure { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StoryTrigger? ThirdPartyCorrection { get; init; }
    [JsonIgnore]
    public bool HasSequence => Reminder != null || DeliberateFailure != null || ThirdPartyCorrection != null;

    internal bool Valid(string actor, Func<string, bool> present)
    {
        static bool Short(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 80 &&
            name == name.Trim() && !name.Any(char.IsControl);
        return !string.IsNullOrWhiteSpace(SubjectId) && SubjectId != actor && present(SubjectId) &&
            Short(Task) && Short(Context) && WithinMinutes is >= 1 and <= 525600 &&
            Success != null && Failure != null &&
            new[] { Success, Failure, Reminder, DeliberateFailure, ThirdPartyCorrection }.OfType<StoryTrigger>()
                .GroupBy(trigger => trigger).All(group => group.Count() == 1);
    }

    internal int Adjustment(Reading state, string actor) =>
        state.SocialHistory.FindLast(change => change.ActorId == actor && change.Revision <= state.Revision && change.Minute <= state.Minute &&
            change.Prediction is { Succeeded: not null } result && result.SameTask(this))
            ?.Prediction?.Adjustment ?? 0;
}

// A pending forecast carries the odds used to choose the action. Its result
// is a separate receipt so a fork before the observation keeps the forecast.
public sealed record PredictionRecord(PredictionTest Test, int Started, int Chance, int Adjustment, bool? Succeeded)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Assessment { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Prompted { get; init; }

    internal bool SameTask(PredictionTest other) =>
        Test.SubjectId == other.SubjectId && Test.Task == other.Task && Test.Context == other.Context;
}

internal static class PredictionLearning
{
    internal static void Validate(BookEdition book, IReadOnlyDictionary<string, Scene> scenes)
    {
        MotiveInference.Validate(book);
        var conditions = new Dictionary<(PredictionKey Prediction, StoryTrigger Action), string>();
        var evidence = new Dictionary<(PredictionKey Prediction, string Scene, string Text), string>();
        void Check(string actor, PlanForecast forecast)
        {
            foreach (var effect in forecast.Outcomes)
            {
                if (effect.Learning is not { } test) continue;
                if (book.FormatVersion < 16 || test.HasSequence && book.FormatVersion < 17)
                    throw new BookValidationException("Prediction feedback requires format 16 and additional behaviour signals require format 17.");
                Observation(actor, test, test.Success, "success");
                Observation(actor, test, test.Failure, "failure");
                if (test.Reminder != null) Observation(actor, test, test.Reminder, "reminder");
                if (test.ThirdPartyCorrection != null) Observation(actor, test, test.ThirdPartyCorrection, "other");
                if (test.DeliberateFailure != null) Observation(actor, test, test.DeliberateFailure, "deliberate");
            }
        }

        void Observation(string observer, PredictionTest test, StoryTrigger signal, string kind)
        {
            var prediction = new PredictionKey(observer, test.SubjectId, test.Task, test.Context);
            var key = (prediction, signal);
            bool intervention = kind is "other" or "reminder";
            if (string.IsNullOrWhiteSpace(signal.SceneId) || string.IsNullOrWhiteSpace(signal.ActionId) ||
                !scenes.TryGetValue(signal.SceneId, out var scene) || scene.Interventions.Count != 0 ||
                scene.ViewpointId == "source-narrator" || intervention == (scene.ViewpointId == test.SubjectId) ||
                kind == "reminder" && scene.People.All(p => p.Id != test.SubjectId) ||
                conditions.TryGetValue(key, out var prior) && prior != kind)
                throw new BookValidationException($"'{test.Task}' needs consistent local observations by the forecasting character.");
            var action = scene.Actions.Find(a => a.Id == signal.ActionId) ??
                book.Rules.Find(r => r.Action.Id == signal.ActionId && r.AppliesTo(scene))?.Action;
            bool Perceives(string actor) => actor == scene.ViewpointId ||
                !string.IsNullOrWhiteSpace(action?.WitnessSummary) && scene.People.Any(p => p.Id == actor &&
                    (p.ObservesActions || action.Audible && p.HearsSpeech));
            if (action == null || action.To != null && scenes[action.To].ViewpointId != scene.ViewpointId ||
                !Perceives(observer) || kind == "reminder" && !Perceives(test.SubjectId))
                throw new BookValidationException($"'{test.Task}' needs an observable action by the responsible character.");
            // The actor knows their own choice. Other observers only see its summary.
            var observation = (prediction, scene.Id, observer == scene.ViewpointId ? action.Label : action.WitnessSummary!);
            if (evidence.TryGetValue(observation, out var meaning) && meaning != kind)
                throw new BookValidationException("The witness needs distinguishable outcomes for a prediction.");
            evidence[observation] = kind;
            conditions[key] = kind;
        }

        foreach (var rule in book.EventRules)
            if (rule.Forecast is { Learns: true } forecast) Check(rule.ActorId, forecast);

        var shared = book.Rules.Where(r => r.Action.Forecast?.Learns == true).ToArray();
        foreach (var scene in scenes.Values)
        {
            foreach (var action in scene.Actions)
                if (action.Forecast is { Learns: true } forecast) Check(scene.ViewpointId, forecast);
            foreach (var rule in shared)
                if (rule.AppliesTo(scene)) Check(scene.ViewpointId, rule.Action.Forecast!);
        }
        book.PredictionObservers = conditions.Count == 0 ? null : conditions.Keys
            .ToLookup(key => key.Action, key => key.Prediction);
        if (book.PredictionObservers?.Any(signals => signals.Count() > 64) == true)
            throw new BookValidationException("A single action can resolve up to 64 distinct predictions.");
    }

    internal static Reading BeginChoice(BookEdition book, Scene scene, Reading before, Reading result, StoryAction action) =>
        book.FormatVersion >= 16 && action.Forecast is { Learns: true } forecast
            ? Begin(forecast, scene.ViewpointId, scene.Id, result.Minute, before, result)
            : result;

    internal static Reading Begin(PlanForecast forecast, string actor, string scene, int minute, Reading prior, Reading result)
    {
        List<SocialChange>? history = null;
        foreach (var effect in forecast.Outcomes)
        {
            if (effect.Learning is not { } test || effect.Chance(prior, actor) is not int likelihood) continue;
            history ??= [..result.SocialHistory];
            history.Add(new(result.Revision, scene, test.Task, actor, test.SubjectId, "prediction")
            {
                Minute = minute,
                Prediction = new(test, result.Revision, likelihood, test.Adjustment(prior, actor), null)
            });
        }
        return history == null ? result : result with { SocialHistory = history };
    }

    internal static bool Witnessed(Reading state, Scene origin, string observer) =>
        CharacterReality.Identity(state, observer, origin.ViewpointId) is null or { State: "recognized" } &&
        state.CharacterMemories.AsEnumerable().Reverse().TakeWhile(m => m.Revision == state.Revision)
            .Any(m => m.SubjectId == origin.ViewpointId && m.SceneId == origin.Id && m.CharacterId == observer &&
                m.Kind is "witnessed-action" or "heard-action" && ReadingConcepts.Remembered(state, m));

    internal static Reading Observe(BookEdition book, Scene origin, Reading state)
    {
        var turn = state.Turns[^1];
        var signal = new StoryTrigger(turn.FromSceneId, turn.ActionId);
        state = MotiveInference.Observe(book, origin, state, signal);
        if (book.PredictionObservers == null || state.SocialHistory.Count == 0) return state;
        var unresolved = book.PredictionObservers[signal]
            .Where(key => key.Observer == origin.ViewpointId || Witnessed(state, origin, key.Observer)).ToHashSet();
        if (unresolved.Count == 0) return state;

        // The latest observation revises one estimate, based on the original
        // odds and start time. A reversal never compounds the preceding update.
        var latest = new Dictionary<PredictionKey, PredictionRecord>();
        List<SocialChange>? history = null;
        for (int i = state.SocialHistory.Count - 1; i >= 0 && unresolved.Count > 0; i--)
        {
            var change = state.SocialHistory[i];
            if (change.Revision > state.Revision || change.Minute > state.Minute ||
                change.Prediction is not { } prediction) continue;
            var test = prediction.Test;
            var key = new PredictionKey(change.ActorId, change.SubjectId, test.Task, test.Context);
            if (!unresolved.Contains(key)) continue;
            latest.TryAdd(key, prediction);
            if (change.Kind != "prediction") continue;
            unresolved.Remove(key);
            if (change.Revision >= state.Revision || state.Minute - change.Minute > test.WithinMinutes) continue;
            var prior = latest[key];
            var revised = Revise(prediction, prior, signal, state, origin);
            if (revised == null || revised == prior) continue;
            history ??= [..state.SocialHistory];
            var kind = test.Reminder == signal ? "reminder" : "feedback";
            history.Add(new(state.Revision, origin.Id, change.Key, change.ActorId, change.SubjectId, kind)
            {
                Minute = state.Minute,
                Prediction = revised
            });
        }
        return history == null ? state : state with { SocialHistory = history };
    }

    private static PredictionRecord? Revise(PredictionRecord baseline, PredictionRecord prior, StoryTrigger signal,
        Reading state, Scene origin)
    {
        var test = baseline.Test;
        if (test.Reminder == signal)
            return prior.Succeeded != true && Witnessed(state, origin, test.SubjectId) ? prior with { Prompted = true } : null;

        // A second completion cannot undo a personal success. A fresh failure
        // can still reopen the task within the original observation window.
        if (prior.Succeeded == true && (test.Success == signal || test.ThirdPartyCorrection == signal)) return null;
        string outcome;
        if (test.Success == signal)
        {
            outcome = prior.Assessment == "third-party" ? "assisted" : prior.Prompted ? "prompted" :
                prior.Succeeded == false ? "self-corrected" : "success";
        }
        else if (test.DeliberateFailure == signal) outcome = "deliberate";
        else if (test.ThirdPartyCorrection == signal) outcome = "third-party";
        else if (test.Failure == signal) outcome = "failure";
        else return null;

        // Calibrate against the demonstrated degree of independence. A prompt
        // counts less than a spontaneous correction. Intervention by another
        // person secures the result without establishing independent mastery.
        int credit = outcome switch
        {
            "success" => 100,
            "self-corrected" => 90,
            "prompted" or "assisted" => 55,
            "third-party" => 20,
            _ => 0
        };
        decimal error = credit - baseline.Chance;
        var adjustment = (int)Math.Round(error / (outcome == "deliberate" ? 2 : 4), MidpointRounding.AwayFromZero);
        return baseline with
        {
            Succeeded = signal == test.Success, Assessment = outcome, Prompted = prior.Prompted,
            Adjustment = Math.Clamp(baseline.Adjustment + adjustment, -100, 100)
        };
    }
}
