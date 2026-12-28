namespace Numa.Core;

// A prediction is evaluated at delivery against a prefix of one observer's
// evidence. Counts are comparable encounters, not chapters or time spent.
public sealed record ProfileExpectation(int Revision, int Chapter, string ObserverId, string ActorId,
    string Expected, string Actual, int Surprise, int Significance, int Samples, string Reason)
{
    public string Context { get; init; } = "";
}
public sealed record ProfileForecast(string ObserverId, string ActorId, string Context,
    string Expected, int Confidence, int Samples);

public static partial class ProfileTimeline
{
    // The topic may contain a private question. Only the description
    // leaves Core and no private text is copied to the public projection.
    private sealed record EncounterContext(string Channel, string Occasion, string Topic, string Place,
        bool InCompany, SpeechAppraisal? Prompt, bool Audible = false)
    {
        internal string Description => (Channel switch
        {
            "opening" => "Recurring opening",
            "reply" => "Reply to a similar " + Occasion,
            _ => "Comparable witnessed event"
        }) + (InCompany ? " in company" : " one to one");
    }

    private sealed record EncounterSample(int Revision, int Chapter, long Time, EncounterContext? Context,
        string Outcome, int Strength, int? ResolvedAt = null);

    private sealed partial class PairHistory
    {
        internal readonly List<EncounterSample> Contacts = [];
        internal readonly Dictionary<int, string> WitnessChannels = [];
        internal readonly List<ProfileExpectation> Predictions = [];
        internal readonly Dictionary<EncounterContext, ProfileForecast> Forecasts = [];
        internal IEnumerable<ProfileEpisode> RecordedEpisodes => episodes;

        private static (string Outcome, double Confidence, double Surprise)? Predict(
            Queue<EncounterSample> earlier, int chapter, string? observed)
        {
            if (earlier.Count < 2) return null;
            var weights = new Dictionary<string, double>(StringComparer.Ordinal);
            double total = 0;
            foreach (var prior in earlier)
            {
                double weight = 1d / (1 + Math.Max(0, chapter - prior.Chapter) / 8d);
                weights[prior.Outcome] = weights.GetValueOrDefault(prior.Outcome) + weight;
                total += weight;
            }
            var usual = weights.MaxBy(p => p.Value);
            if (usual.Value <= total * .5) return null;
            double confidence = usual.Value / (total + 1);
            double unexpected = observed == null || observed == usual.Key ? 0 :
                1 - weights.GetValueOrDefault(observed) / total;
            return (usual.Key, confidence, confidence * unexpected);
        }

        internal void Forecast(string observer, string actor, int chapter)
        {
            // An answer to a request does not predict how somebody starts
            // conversations. Do not mix public and one-to-one encounters.
            var contexts = new Dictionary<EncounterContext, Queue<EncounterSample>>();
            EncounterContext? opening = null;
            foreach (var current in Contacts)
            {
                // Spontaneous openings are consecutive habits. A different
                // opening ends the streak, especially after a refusal.
                if (opening != null && current.Context != opening) contexts.Remove(opening);
                opening = current.Context is { Channel: "opening" } ? current.Context : null;
                // A delivered line still counts toward familiarity when its
                // purpose is unclear. It supplies no forecast or surprise.
                if (current.Outcome == "Statement" || current.Context is not { } context) continue;
                if (!contexts.TryGetValue(context, out var earlier))
                    contexts[context] = earlier = new();
                // An unsolicited opening describes a habit. It provides
                // no independent stimulus against which to test accuracy.
                if (context.Channel != "opening" &&
                    Predict(earlier, current.Chapter, current.Outcome) is { Confidence: >= .45 } forecast)
                {
                    int surprise = (int)Math.Round(100 * forecast.Surprise);
                    int significance = (int)Math.Round(surprise * (.6 + current.Strength / 250d));
                    Predictions.Add(new(current.Revision, current.Chapter, observer, actor, forecast.Outcome, current.Outcome,
                        surprise, significance, earlier.Count,
                        current.Outcome == forecast.Outcome ? "The response followed the established pattern." :
                            "Comparable encounters with this person suggested a different response.")
                        { Context = context.Description });
                }
                earlier.Enqueue(current);
                if (earlier.Count > 16) earlier.Dequeue();
            }
            foreach (var (context, samples) in contexts)
            {
                if (Predict(samples, chapter, null) is { Confidence: >= .45 } next)
                    Forecasts[context] = new(observer, actor, context.Description, next.Outcome,
                        (int)Math.Round(100 * next.Confidence), samples.Count);
            }
        }
    }

    private static string? EpisodeOutcome(ProfileEpisode episode) => episode.Kind switch
    {
        "rebuff" => "Refusal",
        "support" => "Support",
        "gratitude" => "Thanks",
        "apology" => "Apology",
        "withdrawal" => "Withdrawal",
        "pressure" => "Pressure",
        "breach" => "Breach",
        "repair" => "Repair",
        "report" => "Report",
        "concern" => "Concern",
        _ => null
    };

    private static string? ReceivedBehavior(BehaviorLine line, ProfileEpisode? episode)
    {
        if (episode != null) return EpisodeOutcome(episode);
        var act = SpeechAppraisal.Interpret(line.Words);
        if (act?.Act is "request" or "demand" or "proposition" or "bargain" or "confession")
            return char.ToUpperInvariant(act.Act[0]) + act.Act[1..];
        if (line.Words.IndexOfAny(['?', '？', '؟']) >= 0) return "Question";
        // An expressed answer is not evidence that an act occurred or
        // that any agreement or consent continues beyond the conversation.
        if (StoryEngine.NormalizeWords(line.Words) is "no" or "no thank you" or "i decline" or
            "i refuse" or "non" or "non merci" or "je refuse") return "Refusal";
        return null;
    }

    private static string EncounterPlace(Scene scene) =>
        scene.PlaceId is { Length: > 0 } id ? "place:" + id : "scene:" + scene.Id;

    private sealed partial class Evolution
    {
        private static EncounterContext? SpokenContext(BehaviorLine line, BehaviorLine? prompt, Moment at,
            string? outcome)
        {
            // The recipient's own earlier words establish the opportunity
            // for a reply. Never use the answer itself to infer the topic.
            if (line.Reply && prompt == null) return null;
            var cue = prompt ?? line;
            var act = SpeechAppraisal.Interpret(cue.Words);
            string? purpose = act?.Act ?? (cue.Words.IndexOfAny(['?', '？', '؟']) >= 0 ? "question" : null);
            string subject = SubjectKey(cue, at);
            if (subject.Length == 0) return null;
            if (purpose == null && (subject == "payment:to-speaker" || subject.StartsWith("topic:", StringComparison.Ordinal)))
                purpose = "statement";
            if (!line.Reply)
            {
                if (outcome == null && purpose != "statement") return null;
                if (outcome is "Thanks" or "Refusal") subject = outcome;
                purpose ??= outcome;
            }
            if (purpose == null) return null;
            return new(line.Reply ? "reply" : "opening", purpose, subject, EncounterPlace(at.Scene),
                line.InCompany || cue.InCompany, act);
        }

        private void RecordPredictiveChannels(Dictionary<int, Moment> actual, CharacterMemory[] deliveries)
        {
            // Use the same verified direct receipts as ordinary memory.
            // An audible action can still have been seen by this witness.
            foreach (var m in deliveries)
            {
                if (m.Kind is not ("witnessed-action" or "heard-action") ||
                    !Encounters.TryGetValue((m.CharacterId, m.SubjectId), out var pair)) continue;
                var at = actual[m.Revision];
                if (at.Turn.Topic == null || at.Scene.Actions.Find(a => a.Id == at.Turn.ActionId) is not
                        { WitnessSummary: { Length: > 0 } cue } action || action.Topic != at.Turn.Topic ||
                    !DiscreetAddress.Includes(cue, at.Turn.Topic)) continue;
                bool linked = action.Hearing != null || sights.ContainsKey((at.Scene.Id, action.Id));
                if (ObservedChannel(at.Scene, action, m, cue, linked) is not { } sense) continue;
                if (!pair.WitnessChannels.TryAdd(m.Revision, sense) && pair.WitnessChannels[m.Revision] != sense)
                    pair.WitnessChannels[m.Revision] = "";
            }
        }

        private static EncounterContext? ObservedContext(Moment at, ProfileEpisode episode, PairHistory pair)
        {
            // Different decisions with the same public topic can occur
            // under the same circumstances. A recurring action ID alone
            // cannot establish what alternatives the witness understood.
            if (at.Turn.Topic is not { Length: > 0 } topic || pair.Events.ContainsKey(episode.Revision) ||
                pair.WitnessChannels.GetValueOrDefault(episode.Revision) is not { Length: > 0 } channel) return null;
            return new("conduct", "decision", topic, EncounterPlace(at.Scene), episode.Witnesses.Count > 1,
                null, channel == "heard");
        }

        private void Predictions(Dictionary<int, Moment> actual)
        {
            if (Encounters.Count == 0) return;
            var lines = BehaviorLines.ToLookup(s => (s.Target, s.Actor));
            var prompts = BehaviorLines.Where(l => !l.Reply).ToDictionary(l => (l.Revision, l.Actor, l.Target));
            foreach (var ((observer, actor), pair) in Encounters)
            {
                var events = pair.RecordedEpisodes.Where(e => actual.ContainsKey(e.Revision) && EpisodeOutcome(e) != null)
                    .GroupBy(e => e.Revision).ToDictionary(g => g.Key, g => g.MaxBy(e => e.Strength)!);
                foreach (var line in lines[(observer, actor)])
                {
                    if (!actual.TryGetValue(line.Revision, out var at) || !SameScope(at)) continue;
                    events.Remove(line.Revision, out var episode);
                    string? behavior = ReceivedBehavior(line, episode);
                    var prompt = line.Reply ? prompts.GetValueOrDefault((line.Revision, observer, actor)) : null;
                    var context = SpokenContext(line, prompt, at, behavior);
                    pair.Contacts.Add(new(line.Revision, at.Scene.Chapter, at.Time, context,
                        behavior ?? "Statement", episode?.Strength ?? 40, episode?.ResolvedAt));
                }
                foreach (var episode in events.Values)
                {
                    var at = actual[episode.Revision];
                    if (!SameScope(at)) continue;
                    pair.Contacts.Add(new(episode.Revision, episode.Chapter, at.Time, ObservedContext(at, episode, pair),
                        EpisodeOutcome(episode)!, episode.Strength, episode.ResolvedAt));
                }
                pair.Contacts.Sort((a, b) => a.Revision.CompareTo(b.Revision));
                pair.Forecast(observer, actor, chapter);
                foreach (var prediction in pair.Predictions.Where(p => p.Surprise >= 60))
                    pair.Remember(actual[prediction.Revision], "surprise", "A familiar pattern changed.",
                        prediction.Reason, prediction.Significance, [observer]);
            }
        }
    }

    private static IEnumerable<PairHistory> PredictiveHistory(BookEdition book, Reading state, string actorId,
        string? targetId)
    {
        if (!CanRecall(book, state, actorId, targetId, out var here)) return [];
        return Experiences(book, state, here).Encounters.Where(p => p.Key.Observer == actorId &&
            (targetId == null || p.Key.Actor == targetId) && RecallAllowed(here, state, actorId, p.Key.Actor))
            .Select(p => p.Value);
    }

    public static IReadOnlyList<ProfileForecast> Forecasts(BookEdition book, Reading state, string actorId,
        string? targetId = null) =>
        PredictiveHistory(book, state, actorId, targetId).SelectMany(p => p.Forecasts.Values)
            .OrderByDescending(e => e.Confidence).Take(12).ToArray();

    public static IReadOnlyList<ProfileExpectation> Expectations(BookEdition book, Reading state, string actorId,
        string? targetId = null) =>
        PredictiveHistory(book, state, actorId, targetId).SelectMany(p => p.Predictions)
            .OrderByDescending(e => e.Revision).Take(32).ToArray();
}
