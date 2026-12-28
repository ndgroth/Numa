using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed record ProfileHabit(string After, string Expected, int Confidence, int Samples, int Revision,
    bool InCompany, string? FollowUp, string? Later);

public sealed record ProfileTestedExpectation(string After, string Expected, string Actual, int PredictedAt,
    int ObservedAt, int Confidence, bool InCompany);

public sealed record ProfileProjection(int Fit, int Alignment, int Risk, int Adjustment, string? Expected,
    string? FollowUp, string? Later, int Samples, int? Confidence);

public static partial class ProfileTimeline
{
    // A trace requires verified speech in both directions. An unanswered
    // opening, change of audience or day-long absence breaks the sequence.
    private sealed record Interaction(int Revision, string Opening, string? Response, string Place, bool InCompany);
    private sealed record Transition(Interaction From, Interaction To, Interaction? Later);

    private sealed partial class PairHistory
    {
        internal readonly List<ProfileHabit> Habits = [];
        internal readonly List<ProfileTestedExpectation> Tested = [];

        internal void Learn(Reading state, PairHistory reverse, int day)
        {
            var answers = reverse.Contacts.Where(c => c.Context?.Channel == "reply").ToLookup(c => c.Revision);
            var events = Contacts.Where(c => c.Context is { Channel: "opening" }).TakeLast(128)
                .Select(c =>
                {
                    var answer = answers[c.Revision].FirstOrDefault();
                    return new Interaction(c.Revision, c.Outcome, answer?.Outcome, c.Context!.Place,
                        c.Context.InCompany || answer?.Context?.InCompany == true);
                }).ToArray();
            if (events.Length < 2) return;
            var sequences = new Dictionary<(string Response, bool Public, string Place), Queue<Transition>>();
            bool Adjacent(Interaction a, Interaction b) =>
                a.Place == b.Place && a.InCompany == b.InCompany &&
                b.Revision > a.Revision && b.Revision - a.Revision <= 8 &&
                (long)state.Turns[b.Revision - 1].Minute - state.Turns[a.Revision - 1].Minute <= day;
            for (int i = 1; i < events.Length; i++)
            {
                var before = events[i - 1];
                var next = events[i];
                if (before.Response is not string response || response == "Statement" || !Adjacent(before, next)) continue;
                var key = (response, before.InCompany, before.Place);
                if (!sequences.TryGetValue(key, out var seen)) sequences.Add(key, seen = new());
                // Only the first link is used for online prediction. Both
                // subsequent links are retrospective, for later planning.
                if (Likely(seen.Select(s => s.To.Opening)) is { } forecast)
                    Tested.Add(new(response, forecast.Key, next.Opening, before.Revision, next.Revision,
                        forecast.Weight, before.InCompany));
                seen.Enqueue(new(before, next, i + 1 < events.Length && Adjacent(next, events[i + 1]) ? events[i + 1] : null));
                if (seen.Count > 10) seen.Dequeue();
            }
            foreach (var (key, seen) in sequences)
            {
                if (key.Place != events[^1].Place || Likely(seen.Select(s => s.To.Opening)) is not { } likely) continue;
                var matches = seen.Where(s => s.To.Opening == likely.Key).ToArray();
                var follow = Likely(matches.Select(s => s.To.Response));
                var later = follow == null ? null : Likely(matches.Where(s => s.To.Response == follow.Value.Key)
                    .Select(s => s.Later?.Opening));
                Habits.Add(new(key.Response, likely.Key, likely.Weight, seen.Count, seen.Last().To.Revision,
                    key.Public, follow?.Key, later?.Key));
            }

            static (string Key, int Weight)? Likely(IEnumerable<string?> evidence)
            {
                var scores = new Dictionary<string, double>();
                double total = 0, weight = 1;
                int count = 0;
                foreach (var outcome in evidence.Reverse())
                {
                    if (outcome == null || outcome == "Statement") continue;
                    count++;
                    scores[outcome] = scores.GetValueOrDefault(outcome) + weight;
                    total += weight;
                    weight *= .72;
                }
                if (count < 2) return null;
                var best = scores.MaxBy(p => p.Value);
                return best.Value / total >= .6 && evidence.Count(x => x == best.Key) >= 2
                    ? (best.Key, (int)Math.Round(100 * best.Value / (total + .65))) : null;
            }
        }
    }

    private static PairHistory? LearnedPair(BookEdition book, Reading state, string actor, string other)
    {
        if (!Enabled(book, state) || !UsesBaseline(state, actor, other) ||
            !CanRecall(book, state, actor, other, out var scene) || !RecallAllowed(scene, state, actor, other)) return null;
        return Experiences(book, state, scene).Encounters.GetValueOrDefault((actor, other));
    }

    public static IReadOnlyList<ProfileHabit> Habits(BookEdition book, Reading state, string actor, string other) =>
        LearnedPair(book, state, actor, other)?.Habits.OrderByDescending(h => h.Revision).Take(12).ToArray() ?? [];

    public static IReadOnlyList<ProfileTestedExpectation> TestedExpectations(BookEdition book, Reading state,
        string actor, string other) => LearnedPair(book, state, actor, other)?.Tested.TakeLast(12).Reverse().ToArray() ?? [];

    private static void WeighConsequences(BookEdition book, Reading state, string actor, string other,
        SocialDecision original, int strength, bool constrained,
        List<(SocialDecision Decision, ProfileAlternative Receipt)> options)
    {
        var scene = book.FindScene(state.SceneId)!.At(state);
        bool audience = KnowledgeHistory.InCompany(scene, state, actor, other);
        var pair = LearnedPair(book, state, actor, other);
        var cues = pair?.Appraisals.LastOrDefault(a => a.Revision < state.Revision && a.ResolvedAt == null &&
            a.InCompany == audience && a.Confidence >= 58);
        var active = Active(book, state, actor, other);
        int day = Math.Max(1, book.Calendar?.MinutesPerDay ?? 1440);
        int intensity = cues == null ? 0 : Echo(state, cues, day, 72);
        var setting = constrained ? null : PresentationSetting(book, state, scene, active, actor, other, audience);
        int privacy = Math.Max(active.Personal("secrecy") ?? 0, active.Personal("pride") ?? 0);
        for (int i = 0; i < options.Count; i++)
        {
            var (candidate, proposal) = options[i];
            if (proposal.Block != null) continue;
            bool refusing = candidate is SocialDecision.Decline or SocialDecision.Withdraw;
            bool pausing = candidate == SocialDecision.Defer;
            string response = refusing ? "Refusal" : pausing ? "Statement" :
                candidate == SocialDecision.Invite ? "Support" : "Question";
            var habit = pair?.Habits.FirstOrDefault(h => h.InCompany == audience && h.After == response &&
                // The current opening is known to the listener. It can
                // complete an earlier sequence before this reply is chosen.
                h.Revision <= state.Revision && h.Revision > state.Revision - 128 &&
                (long)state.Minute - state.Turns[h.Revision - 1].Minute <= day * 14L &&
                pair.Contacts.LastOrDefault(c => c.Revision == h.Revision)?.Context?.Place == EncounterPlace(scene));
            string impulse = candidate switch
            {
                SocialDecision.Decline => "distance", SocialDecision.Defer => "pause",
                SocialDecision.Invite => "listen", SocialDecision.Probe => "lead",
                SocialDecision.AskForEvidence or SocialDecision.WeighRisk => "verify", _ => "clarify"
            };
            int fit = original == candidate ? strength : impulse switch
            {
                "listen" => active.Directed("kindness") ?? active.Directed("affection") ?? 50,
                "lead" => active.Directed("authority") ?? 50, "verify" => active.Personal("skepticism") ?? 50,
                "pause" => active.Personal("selfControl") ?? 50, _ => active.Personal("curiosity") ?? 50
            };
            int alignment = Math.Clamp(proposal.Priority + (cues?.Impulse == impulse ? intensity / 6 : 0), 0, 100);
            int risk = audience && !refusing && !pausing ? privacy / 3 : 0;
            if (!refusing && !pausing && setting != null) risk += setting.Discretion + setting.Guard;
            int benefit = 0;
            if (habit != null)
            {
                static int Impact(string? kind) => kind switch
                {
                    "Breach" or "Pressure" or "Demand" => -2, "Concern" or "Refusal" => -1,
                    "Support" or "Thanks" or "Repair" => 2, "Apology" or "Withdrawal" => 1, _ => 0
                };
                int path = 3 * Impact(habit.Expected) + Impact(habit.Later);
                if (habit.FollowUp == "Refusal" && habit.Expected == "Pressure") path--;
                benefit = path * habit.Confidence / 55;
                risk += Math.Max(0, -path * habit.Confidence / 10);
            }
            if (setting != null && pausing) benefit += (setting.Discretion + setting.Guard) / 4;
            int adjustment = constrained ? 0 : Math.Clamp(benefit + alignment - proposal.Priority -
                (audience && !refusing && !pausing ? privacy / 16 : 0), -14, 14);
            options[i] = (candidate, proposal with
            {
                Priority = Math.Clamp(proposal.Priority + adjustment, 0, 100),
                Projection = new(Math.Clamp(fit, 0, 100), alignment, Math.Clamp(risk, 0, 100), adjustment,
                    habit?.Expected, habit?.FollowUp, habit?.Later, habit?.Samples ?? 0, habit?.Confidence)
            });
        }
    }
}
