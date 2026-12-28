namespace Numa.Core;

// Authors specify how a perceivable action bears on competing explanations.
// The scores belong to the observer, never to the subject or the world.
public sealed record MotiveWeight(string Explanation, int Delta);
public sealed record MotiveScore(string Explanation, int Score);

public sealed record MotiveCue(string ObserverId, string Topic, string Evidence, IReadOnlyList<MotiveWeight> Weights)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ContextFact { get; init; }
    internal static bool Name(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 100 &&
        value.Trim() == value && !value.Any(char.IsControl);

    public bool Valid(string label, string outcome, string? summary) =>
        Name(ObserverId) && Name(Topic) && Evidence is { Length: >= 3 and <= 240 } && !string.IsNullOrWhiteSpace(Evidence) &&
        (label.Contains(Evidence, StringComparison.Ordinal) || outcome.Contains(Evidence, StringComparison.Ordinal) ||
            summary?.Contains(Evidence, StringComparison.Ordinal) == true) &&
        Weights is { Count: >= 1 and <= 8 } &&
        Weights.All(w => w != null && Name(w.Explanation) && w.Delta is >= -10 and <= 10 and not 0) &&
        Weights.DistinctBy(w => w.Explanation).Count() == Weights.Count;
}

public sealed record MotiveRequirement(string SubjectId, string Topic, string Explanation, int Minimum = 1, int Margin = 1,
    bool Probe = false)
{
    internal bool Valid(string observer, Func<string, bool> present) =>
        MotiveCue.Name(SubjectId) && SubjectId != observer && present(SubjectId) &&
        MotiveCue.Name(Topic) && MotiveCue.Name(Explanation) && Minimum is >= 1 and <= 100 && Margin is >= 1 and <= 100;

    // A close contest can motivate a diagnostic question. A decisive response
    // requires an actual lead over every alternative, even when some tie.
    internal bool Matches(Reading state, string observer)
    {
        var scores = MotiveInference.Latest(state, observer, SubjectId, Topic);
        var support = scores.FirstOrDefault(s => s.Explanation == Explanation)?.Score ?? 0;
        if (support < Minimum) return false;
        int other = scores.Where(s => s.Explanation != Explanation).Select(s => s.Score).DefaultIfEmpty().Max();
        return Probe ? other > 0 && Math.Abs(support - other) < Margin : support - Math.Max(0, other) >= Margin;
    }
}

internal static class MotiveInference
{
    internal static IReadOnlyList<MotiveScore> Latest(Reading state, string observer, string subject, string topic) =>
        state.SocialHistory.FindLast(s => s.ActorId == observer && s.SubjectId == subject && s.Key == topic &&
            s.Revision <= state.Revision && s.Minute <= state.Minute && s.Interpretations != null)?.Interpretations ?? [];

    internal static void Validate(BookEdition book)
    {
        EvidenceLineage.Validate(book);
        var signals = new List<(StoryTrigger Trigger, MotiveCue Cue)>();
        var subjects = new Dictionary<(string Observer, string Subject, string Topic), HashSet<string>>();
        var requirements = new List<(string Observer, MotiveRequirement Rule)>();
        void Require(string observer, PlanForecast? forecast)
        {
            if (forecast == null) return;
            foreach (var effect in forecast.Outcomes)
                if (effect.Motive is { } requirement) requirements.Add((observer, requirement));
        }
        var shared = book.Rules.Where(r => r.Action.Motives != null || r.Action.Forecast?.Interprets == true).ToArray();
        foreach (var scene in book.Scenes)
        {
            foreach (var rule in scene.World?.Social?.Conversations ?? [])
                if (rule.Motive != null) requirements.Add((rule.ActorId, rule.Motive));
            foreach (var action in scene.Actions.Concat(shared.Where(rule => rule.AppliesTo(scene)).Select(rule => rule.Action)))
            {
                Require(scene.ViewpointId, action.Forecast);
                if (action.Motives is not { } cues) continue;
                if (book.FormatVersion < 17 || scene.Interventions.Count != 0 || scene.ViewpointId == "source-narrator" ||
                    action.To != null && book.FindScene(action.To)?.ViewpointId != scene.ViewpointId ||
                    action.Hearing==null && string.IsNullOrWhiteSpace(action.WitnessSummary) || cues.Count is < 1 or > 12 ||
                    cues.Any(c => c == null || !c.Valid(action.Label, action.Passage, action.WitnessSummary) ||
                        c.ObserverId == scene.ViewpointId || (action.Hearing is {} hearing ?
                            !hearing.CanSupport(scene.ViewpointId,c) : !scene.People.Any(p => p.Id == c.ObserverId &&
                            (p.ObservesActions || p.HearsSpeech && action.Audible)))) ||
                    cues.DistinctBy(c => (c.ObserverId, c.Topic)).Count() != cues.Count)
                    throw new BookValidationException($"'{action.Id}' needs cited evidence and a potential observer in format 17.");
                foreach (var cue in cues)
                {
                    if ((cue.Source != null || cue.ContextFact != null) &&
                        (book.FormatVersion < 18 || cue.Source != null && !MotiveCue.Name(cue.Source) ||
                         cue.ContextFact != null && !book.Facts.Any(f => f.Id == cue.ContextFact &&
                            f.ReaderVisible && (f.KnownTo.Contains(cue.ObserverId) ||
                                f.KnownTo.Count == 0 && cue.ObserverId == "protagonist" ||
                                f.Relationship?.From == cue.ObserverId))))
                        throw new BookValidationException($"'{action.Id}' needs an evidenced origin and an observer-visible context.");
                    var key = (cue.ObserverId, scene.ViewpointId, cue.Topic);
                    if (!subjects.TryGetValue(key, out var names)) subjects.Add(key, names = new(StringComparer.Ordinal));
                    names.UnionWith(cue.Weights.Select(w => w.Explanation));
                    signals.Add((new(scene.Id, action.Id), cue));
                }
            }
        }
        foreach (var rule in book.EventRules) Require(rule.ActorId, rule.Forecast);
        foreach (var scene in book.Scenes)
        foreach (var rule in scene.World?.Social?.Conversations ?? [])
        foreach (var option in rule.Answers ?? [])
            if (option.Explanation is { } explanation && (!subjects.TryGetValue(
                (rule.ActorId,scene.ViewpointId,rule.Topic), out var alternatives) || !alternatives.Contains(explanation)))
                throw new BookValidationException($"'{rule.Key}' uses an unknown explanation for a response.");
        if (subjects.Values.Any(names => names.Count is < 2 or > 8))
            throw new BookValidationException("Each motive topic needs two to eight distinct explanations for this observer.");
        foreach (var (observer, rule) in requirements)
        {
            if (book.FormatVersion < 17 || !subjects.TryGetValue((observer, rule.SubjectId, rule.Topic), out var names) ||
                !names.Contains(rule.Explanation))
                throw new BookValidationException("A motive test needs competing evidence available to the deciding character.");
        }
        book.MotiveObservers = signals.Count == 0 ? null : signals.ToLookup(p => p.Trigger, p => p.Cue);
    }

    internal static Reading Observe(BookEdition book, Scene origin, Reading state, StoryTrigger signal)
    {
        if (book.MotiveObservers == null) return state;
        foreach (var cue in book.MotiveObservers[signal])
        {
            if (origin.Actions.Any(a=>a.Id==signal.ActionId && a.Hearing!=null))
            {
                if (CharacterReality.Identity(state,cue.ObserverId,origin.ViewpointId) is { State:not "recognized" } ||
                    !ActionHearing.Received(state,origin,signal.ActionId,cue.ObserverId,cue.Evidence,speaker:origin.ViewpointId)) continue;
            }
            else if (!PredictionLearning.Witnessed(state, origin, cue.ObserverId)) continue;
            var source = cue.Source == null ? EvidenceLineage.AtVisit(state, origin, signal.ActionId) : "edition/" + cue.Source;
            if (cue.ContextFact != null) source += "/" + cue.ContextFact + "/" + state.Facts.Contains(cue.ContextFact);
            var updated = Weigh(state, origin, cue.ObserverId, cue.Topic, source, cue.Weights);
            if (!ReferenceEquals(state, updated))
                state = SocialDynamics.Demonstrate(origin, updated, cue);
        }
        return state;
    }

    internal static Reading Weigh(Reading state, Scene origin, string observer, string topic, string source,
        IReadOnlyList<MotiveWeight> weights)
    {
        var subject = origin.ViewpointId;
        if (state.SocialHistory.Exists(s => s.ActorId == observer && s.SubjectId == subject && s.Key == topic &&
            s.Kind == "motive" && s.EvidenceSource == source && s.Revision <= state.Revision)) return state;
        var scores = Latest(state, observer, subject, topic).ToDictionary(s => s.Explanation, s => s.Score);
        foreach (var weight in weights)
            scores[weight.Explanation] = Math.Clamp(scores.GetValueOrDefault(weight.Explanation) + weight.Delta, -100, 100);
        var change = new SocialChange(state.Revision, origin.Id, topic, observer, subject, "motive")
        {
            Minute = state.Minute, EvidenceSource = source,
            Interpretations = scores.Select(s => new MotiveScore(s.Key, s.Value)).ToArray()
        };
        return state with { SocialHistory = [..state.SocialHistory, change] };
    }
}
