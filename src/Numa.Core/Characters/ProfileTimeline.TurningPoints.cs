namespace Numa.Core;

// Change is the signed contribution of the event. The displayed rating also
// accounts for other experiences, later corrections and the limits of the scale.
public sealed record ProfileTurningPoint(int Revision, int Chapter, int Minute, string ActorId,
    string? TargetId, string Kind, string Trait, int Change, string Reason);

public static partial class ProfileTimeline
{
    public static IReadOnlyList<ProfileTurningPoint> TurningPoints(BookEdition book, Reading state,
        string actorId, string? targetId = null)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || actorId == targetId ||
            book.FindScene(state.SceneId) is not { } here) return [];
        return Experiences(book, state, here).Turning.Where(e => e.ActorId == actorId &&
            (targetId == null || e.TargetId == targetId)).OrderByDescending(e => e.Revision)
            .ThenByDescending(e => e.Minute).ToArray();
    }

    private enum IncidentKind { Pressure, Threat, Breach, Betrayal, Concern, Support, Repair, Withdrawal, Relief, Contradiction }
    private readonly record struct IncidentSignal(IncidentKind Kind, int? Earlier);

    private sealed partial class PairHistory
    {
        internal readonly Dictionary<int, IncidentSignal> Signals = [];
        internal readonly HashSet<int> Unsettled = [];

        internal void Note(Moment at, IncidentKind kind, int? earlier = null)
        {
            if (at.Turn is { Participation: null, Interior: null, ReportedSpeech: false })
                Signals.TryAdd(at.Turn.Revision, new(kind, earlier));
        }
    }

    private sealed partial class Evolution
    {
        internal readonly List<ProfileTurningPoint> Turning = [];

        // A later anchor, edit or first sight of a hidden scene cannot turn a
        // previous encounter with a stranger into a betrayal of established trust.
        private bool Trusted(BookEdition book, Moment at, string actor, string other, Dictionary<string, int> firstSeen)
        {
            var address = (actor, other, "trust");
            var key = Current(actor, other, "trust");
            bool Earlier(ProfilePoint point) => Position(point) <= at.Time &&
                owners.At(actor, other, point.Chapter) == key.Owners &&
                (point.SceneId == null || firstSeen.GetValueOrDefault(point.SceneId, int.MaxValue) <= at.Turn.Revision);
            var track = OnRoute(book, at.Scene, this, baseline[address].Where(Earlier), authors[address].Where(Earlier));
            var edits = Edits.GetValueOrDefault(key)?.Where(p => Earlier(p) &&
                (p.EditRevision == null || p.EditRevision < at.Turn.Revision)).ToArray() ?? [];
            if (edits.Length > 0)
                track = track is ChapterOverlay overlay ? overlay.WithPrivate(edits) : ApplyEdits(track.ToDictionary(Position), edits);
            if (Changes.TryGetValue(key, out var changes))
            {
                var previous = changes.Where(c => c.Revision < at.Turn.Revision && c.Time <= at.Time)
                    .OrderBy(c => c.Time).ToList();
                return new ExperienceCurve(key, track, previous, edits, at.Time, Chapters, this).At(at.Time) >= 75;
            }
            return Evaluate(track, at.Scene.Chapter, (int)(at.Time % MinutesPerChapter)) >= 75;
        }

        private void Landmarks(BookEdition book, Reading state, Dictionary<int, Moment> actual)
        {
            PhysicalLimits(state, actual);
            ObservedLimits(book, actual);
            if (!Encounters.Values.Any(p => p.Signals.Count > 0)) return;
            var firstSeen = FirstObserved;
            foreach (var ((actor, other), pair) in Encounters)
            {
                if (pair.Signals.Count == 0) continue;
                var open = new Dictionary<int, int>();
                int loss = 0;
                bool supported = false;
                foreach (var (revision, signal) in pair.Signals.OrderBy(p => p.Key))
                {
                    if (!actual.TryGetValue(revision, out var at) || !SameScope(at)) continue;
                    if (signal.Earlier is int earlier)
                    {
                        if (!open.Remove(earlier, out int cost)) continue;
                        pair.Unsettled.Remove(earlier);
                        bool withdrawn = signal.Kind == IncidentKind.Withdrawal;
                        Emit(withdrawn ? "relief" : "repair", cost, withdrawn
                            ? "The earlier demand was explicitly withdrawn."
                            : "The person affected acknowledged a repair of this incident.", earlier);
                        continue;
                    }
                    if (signal.Kind is IncidentKind.Relief or IncidentKind.Support)
                    {
                        bool relief = signal.Kind == IncidentKind.Relief;
                        if (!relief) supported = true;
                        // Support or relief can moderate a loss. Neither is
                        // an acceptance of an apology or renewed affection.
                        if (loss == 0) continue;
                        var prior = open.LastOrDefault(p => p.Value > 0 && (!relief ||
                            at.Turn.Topic != null && actual[p.Key].Turn.Topic == at.Turn.Topic));
                        if (prior.Value == 0) continue;
                        int recent = prior.Key;
                        int recovered = Math.Min(2, open[recent]);
                        open[recent] -= recovered;
                        Emit(relief ? "relief" : "reversal", recovered, relief
                            ? "An explicit reaction of relief eased some of the earlier strain."
                            : "A later act of support countered part of the earlier loss of respect.", recent);
                        continue;
                    }

                    bool repeated = open.Count > 0;
                    int? preceding = repeated ? open.Keys.Max() : null;
                    bool reversal = supported;
                    supported = false;
                    if (loss == 16) continue;
                    bool betrayal = signal.Kind == IncidentKind.Betrayal ||
                        signal.Kind is IncidentKind.Threat or IncidentKind.Breach && Trusted(book, at, actor, other, firstSeen);
                    bool contradicted = signal.Kind == IncidentKind.Contradiction;
                    if (contradicted && Trusted(book, at, actor, other, firstSeen)) reversal = true;
                    bool pressure = signal.Kind is IncidentKind.Pressure or IncidentKind.Threat;
                    // A first ordinary disagreement remains an ordinary
                    // episode. Only a reversal or an unresolved pattern lasts.
                    int amount = Math.Min(16 - loss, betrayal ? 8 : reversal ? 5 : repeated ? 3 : 0);
                    open.Add(revision, amount);
                    if (amount == 0) continue;
                    pair.Unsettled.Add(revision);
                    Emit(contradicted ? "revelation" : betrayal ? "betrayal" : reversal ? "reversal" : pressure ? "pressure" : "breach", -amount,
                        contradicted ? "An independent check contradicted an earlier account. The reason remains unknown." :
                        betrayal ? "A breach of established trust left a lasting loss of respect." :
                        reversal ? "An adverse encounter reversed an earlier experience of support." :
                        pressure ? "Repeated pressure after an unresolved incident eroded respect." :
                        "Another unresolved breach eroded respect.", preceding);

                    void Emit(string kind, int delta, string reason, int? parent)
                    {
                        if (delta == 0) return;
                        loss -= delta;
                        var key = RecordKey(actor, other, "respect", at.Scene.Chapter);
                        if (!Changes.TryGetValue(key, out var track)) Changes.Add(key, track = []);
                        track.Add(new(at.Time, revision, at.Scene.Id, delta, 0, reason, Lasting: true, ParentRevision: parent));
                        Report(at, actor, other, kind, key.Trait, delta, reason);
                    }
                }
            }
        }

        private static bool SameScope(Moment at)
        {
            if (!at.SameViewpoint || at.Turn.Participation != null || at.Turn.Interior != null || at.Turn.ReportedSpeech)
                return false;
            var action = at.Scene.Actions.Find(a => a.Id == at.Turn.ActionId);
            return action == null || !action.IsReaderControl && !ReadingControls.Utility(action) &&
                action.ParticipationRequires == null && PersonalSignal.Performed(at.Scene, action, at.Turn);
        }

        private void Report(Moment at, string actor, string? target, string kind, string trait, int delta, string reason)
        {
            if (owners.At(actor, target, at.Scene.Chapter) == owners.At(actor, target, chapter))
                Turning.Add(new(at.Turn.Revision, at.Scene.Chapter, (int)(at.Time % MinutesPerChapter),
                    actor, target, kind, trait, delta, reason));
        }
    }
}
