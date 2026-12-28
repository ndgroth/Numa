namespace Numa.Core;

// Stress and reserve describe the remaining effect of recorded experiences.
// The physical measurement is independent. A missing measurement stays null.
public sealed record ProfileStrain(int? Stress, int? Reserve, int? Fatigue, int? Recovery,
    int Samples, int? Revision, string Reason)
{
    public int? FatigueRevision { get; init; }
    public int? StressRevision { get; init; }
    internal static ProfileStrain Unknown { get; } = new(null, null, null, null, 0, null,
        "No recent pressure, recorded distress or measured exertion on this path.");
}

public static partial class ProfileTimeline
{
    public static ProfileStrain Strain(BookEdition book, Reading state, string actorId)
    {
        if (!Enabled(book, state) || !CanRecall(book, state, actorId, null, out var here) ||
            !RecallAllowed(here, state, actorId, null)) return ProfileStrain.Unknown;
        var history = Experiences(book, state, here);
        return history.StrainByActor.GetValueOrDefault(actorId, ProfileStrain.Unknown);
    }

    private sealed partial class Evolution
    {
        internal readonly Dictionary<string, ProfileStrain> StrainByActor = [];
        private readonly Dictionary<string, (BodyState Body, int Endurance)> exertion = [];

        private void ProjectResilience(Reading state, Scene here, Dictionary<int, Moment> actual)
        {
            PersonalPrinciples();
            var events = new Dictionary<string, Dictionary<int, ProfileEpisode>>();
            foreach (var ((observer, actor), pair) in Encounters)
            {
                SpokenLimits(actor, observer, pair);
                if (!RecallAllowed(here, state, observer, actor)) continue;
                // One incident may have a direct account, a reaction and a
                // witnessed consequence. Count it once for this experiencer.
                foreach (var cue in pair.RecordedEpisodes.Concat(pair.Feelings.Values))
                {
                    if (cue.Kind is not ("pressure" or "breach" or "concern" or "fear" or "anger" or "anxiety" or "remorse") ||
                        cue.Strength <= 0 || !actual.TryGetValue(cue.Revision, out var at) || !SameScope(at) ||
                        (long)clock - at.Turn.Minute >= 6L * Day) continue;
                    if (!events.TryGetValue(observer, out var rows)) events[observer] = rows = [];
                    if (!rows.TryGetValue(cue.Revision, out var prior) || prior.Strength < cue.Strength)
                        rows[cue.Revision] = cue;
                }
            }
            foreach (var (actor, rows) in events)
                StrainByActor[actor] = RemainingLoad(rows.Values.OrderByDescending(c => c.Revision).Take(32).ToArray());

            // Only a validated change from PhysicalLimits can supply a body
            // reading. A later unverified record makes the old value stale.
            if (exertion.Count == 0) return;
            var latest = state.BodyHistory.TakeLast(HistoryLimit).Reverse().DistinctBy(b => b.ActorId);
            foreach (var row in latest)
            {
                if (!exertion.TryGetValue(row.ActorId, out var measured) || row != measured.Body ||
                    here.ViewpointId == row.ActorId && here.World?.Body is { } current &&
                    (current.Key != row.Key || current.Endurance != measured.Endurance)) continue;
                var existing = StrainByActor.GetValueOrDefault(row.ActorId, ProfileStrain.Unknown);
                StrainByActor[row.ActorId] = existing with
                {
                    Fatigue = (int)Math.Round(100d * row.Fatigue / measured.Endurance),
                    FatigueRevision = row.Revision,
                    Revision = Math.Max(existing.Revision ?? 0, row.Revision),
                    Reason = existing.Stress == null ? "Only physical exertion or rest was recorded." : existing.Reason
                };
            }
        }

        // A short-lived load accumulates with diminishing returns. Reserve
        // replenishes more slowly. Elapsed story minutes, not chapter numbers
        // or player turns, govern both windows. Relief eases its own source.
        private ProfileStrain RemainingLoad(ProfileEpisode[] recent)
        {
            double calm = 1, reserve = 1, total = 0, remaining = 0;
            bool relief = false;
            foreach (var cue in recent)
            {
                double days = ((long)clock - journal[cue.Revision - 1].Minute) / (double)Day;
                double weight = Math.Min(100, cue.Strength) / 100d;
                double unresolved = cue.Resolved ? .35 : 1;
                double acute = weight * unresolved * Math.Max(0, 1 - days / 2);
                calm *= 1 - .6 * acute;
                reserve *= 1 - .35 * weight * unresolved * (1 - days / 6);
                total += weight;
                remaining += acute;
                relief |= cue.Resolved;
            }
            static int Percent(double fraction) => (int)Math.Round(100 * Math.Clamp(fraction, 0, 1));
            string source = recent[0].Kind switch
            {
                "pressure" => "Direct pressure",
                "breach" => "A breach of trust",
                "concern" => "A recorded concern",
                _ => "A recorded emotional reaction"
            };
            string eased = relief ? " A resolution eased its linked experience." : "";
            return new(Percent(1 - calm), Percent(reserve), null, Percent(1 - remaining / total),
                recent.Length, recent[0].Revision,
                $"{source} on turn {recent[0].Revision} contributed most recently.{eased}")
                { StressRevision = recent[0].Revision };
        }
    }
}
