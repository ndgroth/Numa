using System.Runtime.CompilerServices;

namespace Numa.Core;

public static partial class ProfileTimeline
{
    private readonly record struct Track(string Actor, string? Target, string Trait, ProfileOwners Owners);
    private readonly record struct Moment(Scene Scene, Turn Turn, long Time)
    {
        internal bool SameViewpoint { get; init; }
    }
    private sealed record Shift(long Time, int Revision, string Scene, int Delta, int Estimate, string Reason,
        int? Confidence = null, bool Lasting = false, bool Easing = false, int Recovery = FeelingMinutes, int? ParentRevision = null)
    {
        internal ProfilePoint Point(Track key, long at, int value, int? through) =>
            new(key.Actor, key.Target, key.Trait, (int)(at / MinutesPerChapter), (int)(at % MinutesPerChapter),
                value, true, $"This reading · Turn {Revision} · {Reason}", Scene, through);
    }

    // One bounded projection per immutable reading instance. A fork or a
    // reload supplies a different key. During a turn the engine may append
    // receipts or replace the last entry before returning the final reading.
    private static readonly ConditionalWeakTable<Reading, HistoryCell> History = new();
    private sealed class HistoryCell { internal Evolution? Value; }

    private static Evolution Experiences(BookEdition book, Reading state, Scene here)
    {
        var cell = History.GetValue(state, static _ => new());
        var value = Volatile.Read(ref cell.Value);
        if (value != null && value.Matches(book, state)) return value;
        lock (cell)
        {
            if (cell.Value == null || !cell.Value.Matches(book, state))
                Volatile.Write(ref cell.Value, new Evolution(book, state, here));
            return cell.Value!;
        }
    }

    private readonly record struct Tail(int Count, object? Last)
    {
        internal static Tail Of<T>(List<T> rows) => new(rows.Count, rows.Count == 0 ? null : rows[^1]);
        internal bool Same<T>(List<T> rows) => Count == rows.Count && (Count == 0 || ReferenceEquals(Last, rows[^1]));
    }

    private sealed partial class Evolution
    {
        internal readonly HashSet<string> Observed = new(StringComparer.Ordinal);
        internal readonly HashSet<int> Chapters = [];
        internal readonly int Elapsed;
        internal readonly int Day;
        private readonly Dictionary<int, int> starts = [];
        internal readonly Dictionary<string, int> FirstObserved = new(StringComparer.Ordinal);
        private readonly int clock;
        private readonly IReadOnlyList<Turn> journal;

        internal long Age(Shift earlier, long position, int revision = 0)
        {
            // Long visits share the chart's last minute. Their actual
            // timestamps remain available in the validated turn journal.
            long Timestamp(int index, long time) => index > 0 && index <= journal.Count &&
                journal[index - 1].Revision == index ? journal[index - 1].Minute :
                starts.GetValueOrDefault((int)(time / MinutesPerChapter)) + time % MinutesPerChapter;
            long through = revision == 0 && position == Position(chapter, Elapsed) ? clock : Timestamp(revision, position);
            return Math.Max(0, through - Timestamp(earlier.Revision, earlier.Time));
        }
        internal readonly Dictionary<Track, List<Shift>> Changes = [];
        internal readonly Dictionary<Track, ProfilePoint[]> Edits;
        internal readonly Dictionary<Track, HashSet<ProfileOwners>> Dates = [];
        private readonly ProfileIdentityIndex owners;
        private readonly int chapter;
        private readonly IReadOnlyDictionary<string, Scene> scenes;
        private readonly IReadOnlyDictionary<(string, string), VisibleAction> sights;
        private readonly ILookup<(string, string?, string), ProfilePoint> baseline, authors;
        private readonly Tail turns, memories, social, body, growth, identities, objects, occurrences;

        internal bool Matches(BookEdition book, Reading state) =>
            ReferenceEquals(scenes, book.ScenesById) && ReferenceEquals(sights, book.VisibleActions) &&
            ReferenceEquals(baseline, book.ProfileBaseline) && ReferenceEquals(authors, book.ProfileAuthors) &&
            ReferenceEquals(owners, book.ProfileIdentities) && turns.Same(state.Turns) &&
            memories.Same(state.CharacterMemories) && social.Same(state.SocialHistory) &&
            body.Same(state.BodyHistory) && growth.Same(state.DevelopmentHistory) && identities.Same(state.ExperienceHistory) &&
            objects.Same(state.PersonalItems) && occurrences.Same(state.Events);

        internal Evolution(BookEdition book, Reading state, Scene here)
        {
            scenes = book.ScenesById;
            sights = book.VisibleActions;
            clock = state.Minute;
            journal = state.Turns;
            preferences = state.ProfileInfluences;
            baseline = book.ProfileBaseline;
            authors = book.ProfileAuthors;
            owners = book.ProfileIdentities;
            chapter = here.Chapter;
            Day = Math.Max(1, book.Calendar?.MinutesPerDay ?? 1440);
            Elapsed = ProfileTimeline.Elapsed(book, state);
            turns = Tail.Of(state.Turns);
            memories = Tail.Of(state.CharacterMemories);
            social = Tail.Of(state.SocialHistory);
            body = Tail.Of(state.BodyHistory);
            growth = Tail.Of(state.DevelopmentHistory);
            identities = Tail.Of(state.ExperienceHistory);
            objects = Tail.Of(state.PersonalItems);
            occurrences = Tail.Of(state.Events);
            Edits = (state.ProfileEdits ?? []).Where(p => ValidEdit(p) &&
                    (p.EditRevision == null || p.EditRevision >= 0 && p.EditRevision <= state.Revision))
                .GroupBy(p => RecordKey(p.ActorId, p.TargetId, p.CatalogTrait, p.Chapter))
                .ToDictionary(g => g.Key, g => g.OrderBy(Position).ToArray());
            if (SceneContinuity.Passage(here, state) == here.Passage) Observed.Add(here.Id);
            if (state.Turns.Count == 0 || state.Turns.Count != state.Revision) return;

            var actual = new Dictionary<int, Moment>();
            int first = Math.Max(0, state.Turns.Count - HistoryLimit);
            int start = first == 0 ? book.Scenarios.Find(s => s.Id == state.ScenarioId)?.StartMinute ?? 0 :
                state.Turns[first].Minute;
            // Only a continuous suffix ending at this reading's actual scene
            // can contribute. A fork cannot inherit a detached branch.
            string next = state.SceneId;
            int until = state.Minute;
            for (int i = state.Turns.Count - 1; i >= first; i--)
            {
                var candidate = state.Turns[i];
                if (candidate.Revision != i + 1 || candidate.SceneId != next || candidate.Minute > until ||
                    book.FindScene(candidate.FromSceneId) == null)
                {
                    first = i + 1;
                    if (first < state.Turns.Count) start = state.Turns[first].Minute;
                    break;
                }
                next = candidate.FromSceneId;
                until = candidate.Minute;
            }
            for (int i = first; i < state.Turns.Count; i++)
            {
                var turn = AssessedTurn(book, state, i);
                var origin = book.FindScene(turn.FromSceneId)!;
                var end = book.FindScene(turn.SceneId)!;
                if (origin.HistoryScope == here.HistoryScope) starts[origin.Chapter] = start;
                int minute = Math.Clamp(turn.Minute - start, 0, MinutesPerChapter - 1);
                if (origin.Chapter != end.Chapter || origin.HistoryScope != end.HistoryScope) start = turn.Minute;
                if (origin.HistoryScope != here.HistoryScope || origin.Chapter > here.Chapter) continue;
                Chapters.Add(origin.Chapter);
                if (turn.ObservedPassage)
                {
                    Observed.Add(origin.Id);
                    FirstObserved.TryAdd(origin.Id, turn.Revision);
                }
                if (origin.ViewpointId == "source-narrator" || ActionTiming.WasInterrupted(turn) ||
                    turn.Attempt?.Result is "failure" or "partial") continue;
                actual[turn.Revision] = new(origin, turn, Position(origin.Chapter, minute))
                {
                    SameViewpoint = end.ViewpointId == origin.ViewpointId && end.HistoryScope == origin.HistoryScope
                };
            }
            starts[chapter] = start;
            if (actual.Count == 0) return;
            Relationships(book, state, actual);
            PeerExchanges(book, state, actual);
            Decisions(book, state, actual);
            LearnSensitivity(state, actual);
            Predictions(actual);
            InterpretEncounters(book, state, actual);
            foreach (var ((actor, other), pair) in Encounters)
                if (pair.Contacts.Count > 1 && Encounters.TryGetValue((other, actor), out var replies))
                    pair.Learn(state, replies, Day);
            EarlierQuestions(book, state, here, first, next, until);
            Physical(state, actual);
            Landmarks(book, state, actual);
            Associate(book, state, here, actual);
            ProjectResilience(state, here, actual);
            foreach (var list in Changes.Values)
                list.Sort(static (a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) :
                    a.Revision != b.Revision ? a.Revision.CompareTo(b.Revision) : a.Lasting.CompareTo(b.Lasting));
        }

        internal Track Current(string actor, string? target, string trait) =>
            new(actor, target, trait, owners.At(actor, target, chapter));

        internal bool Current(Track key) => key.Owners == owners.At(key.Actor, key.Target, chapter);

        private Track RecordKey(string actor, string? target, string trait, int at)
        {
            var key = new Track(actor, target, trait, owners.At(actor, target, at));
            if (key.Owners != default)
            {
                var address = key with { Owners = default };
                if (!Dates.TryGetValue(address, out var dates)) Dates[address] = dates = [];
                dates.Add(key.Owners);
            }
            return key;
        }

        private void Add(Moment at, string actor, string? target, string trait, int delta, int estimate, string reason,
            bool easing = false, int recovery = FeelingMinutes)
        {
            if (actor == target || actor == "source-narrator" || target == "source-narrator") return;
            var key = RecordKey(actor, target, trait, at.Scene.Chapter);
            if (!Changes.TryGetValue(key, out var track)) Changes.Add(key, track = []);
            track.Add(new(at.Time, at.Turn.Revision, at.Scene.Id, delta, Math.Clamp(estimate, 0, 100), reason, Easing: easing, Recovery: recovery));
        }

        private void Physical(Reading state, Dictionary<int, Moment> actual)
        {
            foreach (var entry in state.BodyHistory.TakeLast(HistoryLimit))
            {
                if (!actual.TryGetValue(entry.Revision, out var at) || at.Scene.ViewpointId != entry.ActorId ||
                    at.Scene.World?.Body is not { Endurance: > 0 } profile || profile.Key != entry.Key ||
                    entry.Fatigue < 0 || entry.Fatigue > profile.Endurance) continue;
                int value = (int)Math.Round(100d * (profile.Endurance - entry.Fatigue) / profile.Endurance);
                Add(at, entry.ActorId, null, "energy", 0, value, "Remaining energy after exertion or rest.");
            }
        }
    }
}
