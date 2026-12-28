using System.Collections.ObjectModel;

namespace Numa.Core;

public static partial class ProfileTimeline
{
    private sealed class ExperiencedTrack(ProfilePoint[] visible, ExperienceCurve curve)
        : ReadOnlyCollection<ProfilePoint>(visible)
    {
        internal ExperienceCurve Curve { get; } = curve;
    }

    private enum Lifetime { Physical, Ledger, Feeling, Relationship, Practice }
    private const int FeelingMinutes = 30;

    // Keep a separate running balance for the duration of a temporary
    // override. The standing history continues to receive real encounters.
    private readonly record struct Balance(Shift? Last, int Change, int Retained, int Seed,
        int Lasting = 0, Shift? Landmark = null, int Repetitions = 0, int? FirstMinute = null);
    private readonly record struct Frame(long Time, Balance Standing, Balance Local);

    private sealed partial class ExperienceCurve
    {
        private readonly Track key;
        private readonly IReadOnlyList<ProfilePoint> basis;
        private readonly long now;
        private readonly Evolution history;
        private readonly IReadOnlySet<int> visited;
        private readonly Lifetime lifetime;
        private readonly List<Frame> frames = [];

        internal ExperienceCurve(Track key, IReadOnlyList<ProfilePoint> basis, List<Shift> changes,
            ProfilePoint[] edits, long now, IReadOnlySet<int> visited, Evolution history, List<ProfileCause>? trace = null)
        {
            this.key = key;
            this.history = history;
            this.basis = basis;
            this.now = now;
            this.visited = visited;
            lifetime = key.Trait switch
            {
                _ when ProfileCharacteristic.Find(key.Trait)?.Layer == ProfileLayer.Physical => Lifetime.Physical,
                _ when ProfileCharacteristic.Find(key.Trait)?.Layer == ProfileLayer.Emotion => Lifetime.Feeling,
                _ when AttitudeTrack(key.Trait) => Lifetime.Ledger,
                _ when key.Target != null => Lifetime.Relationship,
                _ => Lifetime.Practice
            };
            var resets = new Dictionary<long, ProfilePoint>();
            foreach (var edit in edits) resets[Position(edit)] = edit;
            foreach (var point in basis)
                if (lifetime == Lifetime.Physical || point.Evidence == "Author baseline")
                    resets.TryAdd(Position(point), point with { EditRevision = -1 });
            int index = 0;
            Balance standing = default, local = default;
            long priorChapter = -1;
            foreach (long at in changes.Select(c => c.Time).Concat(resets.Keys).Distinct().Order())
            {
                if (at > now) break;
                long chapter = at / MinutesPerChapter;
                if (chapter != priorChapter) local = standing;
                priorChapter = chapter;
                var edit = resets.GetValueOrDefault(at);
                bool temporary = edit?.Duration == ProfileDuration.ChapterOnly;
                if (edit != null)
                {
                    if (!temporary) standing = default;
                    local = default;
                }
                // A null revision is the legacy convention: the manual
                // value wins the entire minute. New edits only supersede
                // turns which had happened when the edit was saved.
                int through = edit == null ? -1 : edit.EditRevision ?? int.MaxValue;
                while (index < changes.Count && changes[index].Time == at)
                {
                    var change = changes[index++];
                    if (temporary || change.Revision > through) standing = Advance(standing, change);
                    if (change.Revision <= through) continue;
                    var before = local;
                    local = Advance(local, change);
                    if (trace != null)
                    {
                        var previous = Rating(Sample(at, before, change.Revision));
                        var updated = Rating(Sample(at, local, change.Revision));
                        trace.Add(new(change.Revision, (int)chapter, (int)(at % MinutesPerChapter),
                            change.Reason, previous, updated, change.Lasting, change.Easing,
                            change.Confidence, change.ParentRevision));
                    }
                }
                frames.Add(new(at, standing, local));
            }
        }

        private Balance Advance(Balance memory, Shift change)
        {
            // A correction can unwind the outstanding loss only. A reset
            // between the two receipts must never turn it into a bonus.
            if (change.Lasting)
            {
                int loss = Math.Clamp(memory.Lasting + change.Delta, -16, 0);
                return memory with { Lasting = loss, Landmark = loss == 0 ? null : change };
            }
            int current = (int)Math.Round(Remaining(memory, change.Time, change.Revision), MidpointRounding.AwayFromZero);
            if (change.Easing)
            {
                if (current <= 0) return memory;
                change = change with { Delta = Math.Max(change.Delta, -current) };
            }
            var resistance = lifetime is Lifetime.Practice or Lifetime.Relationship
                ? Stability(basis, change.Time).Resistance : null;
            if (change.Confidence is int confidence)
            {
                // A cue measures one act. Pull the existing score toward the
                // estimate, with less inertia for a momentary feeling. A
                // first observation can seed an otherwise missing track.
                var existing = EvaluateCurve(basis, (int)(change.Time / MinutesPerChapter),
                    (int)(change.Time % MinutesPerChapter));
                double prior = (existing ?? (current == 0 ? 50 : memory.Seed)) + current + memory.Lasting;
                double weight = confidence / 100d * (lifetime == Lifetime.Feeling ? .5 : .12);
                if (resistance is int learned) weight *= (150 - learned) / 100d;
                int delta = (int)Math.Round((change.Estimate - prior) * weight, MidpointRounding.AwayFromZero);
                if (delta == 0) return memory;
                change = change with { Delta = delta };
            }
            else if (resistance is int inertia && Math.Abs(change.Delta) > 1 && !change.Easing)
            {
                int adjusted = (int)Math.Round(change.Delta * (150 - inertia) / 100d, MidpointRounding.AwayFromZero);
                change = change with { Delta = adjusted };
            }
            int retained = memory.Retained;
            int repetitions = memory.Repetitions;
            int? firstMinute = memory.FirstMinute;
            if (lifetime is Lifetime.Practice or Lifetime.Relationship && memory.Last == null)
            {
                firstMinute = history.MinuteAt(change.Revision);
                repetitions = 1;
            }
            if (lifetime is Lifetime.Practice or Lifetime.Relationship && memory.Last is { } earlier &&
                change.Revision > earlier.Revision && (change.Time > earlier.Time ||
                    history.MinuteAt(change.Revision) > history.MinuteAt(earlier.Revision)))
            {
                // Repeated evidence leaves a small durable component.
                // Opposite conduct can gradually undo that component.
                int direction = Math.Sign(change.Delta);
                int minute = history.MinuteAt(change.Revision);
                if (direction != Math.Sign(earlier.Delta)) { repetitions = 1; firstMinute = minute; }
                else repetitions++;
                // Sustained experience can change a habit beyond the usual
                // six points. A rapid loop in a scene cannot create this.
                int bound = repetitions >= 5 && minute - (long)(firstMinute ?? minute) >= 14L * history.Day ? 12 : 6;
                if (direction == Math.Sign(current) || direction * retained < 0)
                    retained = Math.Clamp(retained + direction, -Math.Max(bound, Math.Abs(retained)), Math.Max(bound, Math.Abs(retained)));
            }
            int value = Math.Clamp(current + change.Delta, -20, 20);
            if (retained * value <= 0) retained = 0;
            int seed = current == 0 ? change.Estimate - change.Delta : memory.Seed;
            return new(change, value, retained, seed, memory.Lasting, memory.Landmark, repetitions, firstMinute);
        }

        private double Remaining(Balance memory, long at, int revision = 0)
        {
            if (memory.Last is not { } last) return 0;
            long age = history.Age(last, at, revision);
            if (lifetime == Lifetime.Feeling)
                return memory.Change * Math.Max(0, last.Recovery - age) / (double)last.Recovery;
            if (lifetime is Lifetime.Ledger or Lifetime.Physical) return memory.Change;
            // Lasting breaches are tracked separately and require repair.
            // A loss of regard or rise in hostility fades more slowly than
            // an equally large improvement in the same relationship.
            bool adverse = key.Trait switch
            {
                "respect" or "affection" or "loyalty" or "emotionalSafety" => memory.Change < 0,
                "contempt" or "dismissiveness" or "disregard" or "intimidation" => memory.Change > 0,
                _ => false
            };
            long steps = lifetime == Lifetime.Relationship ? age / ((adverse ? 4L : 2L) * history.Day) :
                at / MinutesPerChapter - last.Time / MinutesPerChapter;
            int excess = memory.Change - memory.Retained;
            return steps >= 6 ? memory.Retained :
                memory.Retained + Math.Sign(excess) * Math.Max(0, Math.Abs(excess) - steps);
        }

        private Balance MemoryAt(long at)
        {
            int chapter = (int)(at / MinutesPerChapter);
            if (at > now || chapter != now / MinutesPerChapter && !visited.Contains(chapter)) return default;
            int low = 0, high = frames.Count;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (frames[middle].Time <= at) low = middle + 1;
                else high = middle;
            }
            if (low == 0) return default;
            var frame = frames[low - 1];
            return frame.Time / MinutesPerChapter == at / MinutesPerChapter ? frame.Local : frame.Standing;
        }

        internal double? At(long at) => Sample(at, MemoryAt(at));

        private double? Sample(long at, Balance memory, int revision = 0)
        {
            double? original = EvaluateCurve(basis, (int)(at / MinutesPerChapter), (int)(at % MinutesPerChapter));
            if (memory.Last is { } last && (lifetime == Lifetime.Physical || original == null && lifetime == Lifetime.Ledger))
                return last.Estimate;
            if (original == null && memory.Last == null) return null;
            double adjustment = Math.Clamp(Remaining(memory, at, revision) + memory.Lasting, -20, 20);
            return adjustment == 0 ? original : Math.Clamp((original ?? memory.Seed) + adjustment, 0, 100);
        }

        internal IReadOnlyList<ProfilePoint> Visible()
        {
            var points = basis.ToDictionary(Position);
            var times = frames.Select(f => f.Time).Concat(basis.Select(Position))
                .Concat(visited.Select(n => Position(n, 0))).Append(now).Distinct();
            foreach (long at in times)
            {
                var memory = MemoryAt(at);
                var last = memory.Last;
                if (memory.Landmark is { } landmark && (last == null || last.Revision <= landmark.Revision ||
                    Remaining(memory, at) == 0)) last = landmark;
                if (last == null || At(at) is not double value ||
                    lifetime != Lifetime.Physical && Remaining(memory, at) + memory.Lasting == 0) continue;
                points[at] = last.Point(key, at, (int)Math.Round(value, MidpointRounding.AwayFromZero), null);
            }
            return new ExperiencedTrack(points.Values.OrderBy(Position).ToArray(), this);
        }
    }
}
