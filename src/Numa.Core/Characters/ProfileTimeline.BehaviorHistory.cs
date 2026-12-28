using System.Runtime.CompilerServices;
using Baseline = Numa.Core.BehaviorBaseline;

namespace Numa.Core;

public static partial class ProfileTimeline
{
    // The current page is not evidence that the whole opening was seen.
    // beforeRevision lets an observer compare a new cue to the earlier norm.
    public static BehaviorBaseline BehaviorBaseline(BookEdition book, Reading state, string actorId,
        string? targetId = null, int? beforeRevision = null)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || state.Revision < 1 ||
            state.Turns.Count != state.Revision || string.IsNullOrWhiteSpace(actorId) || actorId == targetId ||
            beforeRevision is <= 1 || book.FindScene(state.SceneId) is not { } here ||
            !UsesBaseline(state, actorId, targetId) || Hidden(actorId) || targetId != null && Hidden(targetId))
            return Baseline.Empty;
        var history = Experiences(book, state, here);
        var route = history.Behaviors.GetValue(book, b => new(b, state, here, history));
        return route.For(actorId, targetId, beforeRevision ?? int.MaxValue, UsesBaseline(state, actorId, null));

        bool Hidden(string id) => id != here.ViewpointId && (CharacterReality.Masked(here, state, id) ||
            DiscreetAddress.Restricted(here, state, id));
    }

    private sealed record BehaviorLine(int Revision, string Actor, string Target, string Words, bool Reply, bool InCompany);

    private sealed partial class Evolution
    {
        // The edition view can change independently of the saved reading.
        internal readonly ConditionalWeakTable<BookEdition, BehaviorRoute> Behaviors = new();
        internal readonly List<BehaviorLine> BehaviorLines = [];
    }

    private sealed class BehaviorRoute
    {
        private readonly record struct Visit(Scene Scene, Turn Turn, bool Passage, StoryAction? Action, int Minute);
        private readonly List<Visit> visits = [];
        private readonly BookEdition book;
        private readonly Scene here;
        private readonly ILookup<int, ProfileAssessment> assessed;
        private readonly ILookup<int, BehaviorLine> lines;
        private readonly HashSet<(int Revision, string Scene, string Actor, string Other, int Minute)> silences;
        private readonly Dictionary<(string Actor, string? Target, int Before), Baseline> cache = [];
        private readonly Dictionary<string, int> recognizedAfter = new(StringComparer.Ordinal);

        internal BehaviorRoute(BookEdition book, Reading state, Scene here, Evolution history)
        {
            this.book = book;
            this.here = here;
            assessed = history.Assessments.Where(a => a.Cues.Count > 0).ToLookup(a => a.Revision);
            lines = history.BehaviorLines.ToLookup(s => s.Revision);
            silences = state.SocialHistory.TakeLast(HistoryLimit)
                .Where(e => e is { Kind: "exchange", DeliberateReply: true, Response: "silent" or "reviewed-silence", Speech: null })
                .Select(e => (e.Revision, e.SceneId, e.ActorId, e.SubjectId, e.Minute)).ToHashSet();
            foreach (var entry in state.ExperienceHistory.TakeLast(HistoryLimit))
            {
                if (entry.Kind != "identity" || entry.ActorId != here.ViewpointId || entry.SubjectId is not { } id ||
                    entry.Revision > state.Revision || entry.Minute > state.Minute) continue;
                if (entry.State != "recognized") recognizedAfter[id] = int.MaxValue;
                else if (recognizedAfter.GetValueOrDefault(id) == int.MaxValue) recognizedAfter[id] = entry.Revision;
            }

            string next = state.SceneId;
            int until = state.Minute;
            int first = Math.Max(0, state.Turns.Count - HistoryLimit);
            for (int i = state.Turns.Count - 1; i >= first; i--)
            {
                var turn = state.Turns[i];
                if (turn.Revision != i + 1 || turn.SceneId != next || turn.Minute > until ||
                    book.FindScene(turn.FromSceneId) is not { } origin)
                {
                    first = i + 1;
                    break;
                }
                next = turn.FromSceneId;
                until = turn.Minute;
                if (origin.HistoryScope != here.HistoryScope || origin.Chapter > here.Chapter ||
                    origin.ViewpointId != here.ViewpointId || origin.ReplyReturn != null ||
                    turn.Environment != null || turn.Interior != null || turn.ReportedSpeech ||
                    turn.Participation != null || ActionTiming.WasInterrupted(turn) ||
                    turn.Attempt?.Result is "failure" or "partial") continue;
                bool passage = turn.ObservedPassage && history.Observed.Contains(origin.Id) && book.HasBehaviorEvidence(origin.Id);
                var action = book.BehaviorPatterns.Contains((origin.Id, turn.ActionId))
                    ? origin.Actions.Find(a => a.Id == turn.ActionId) : null;
                if (action == null || action.Participation != null || ReadingControls.Utility(action) ||
                    !PersonalSignal.Performed(origin, action, turn)) action = null;
                if (!lines.Contains(turn.Revision) && !assessed.Contains(turn.Revision) && !passage && action == null) continue;
                visits.Add(new(origin, turn, passage, action, turn.Minute));
            }
            // Derive chapter-relative timing once. Keep only the oldest full
            // presentation of a repeated passage, not a vote for each reread.
            if (visits.Count == 0) return;
            int start = first == 0 ? book.Scenarios.Find(s => s.Id == state.ScenarioId)?.StartMinute ?? 0 :
                state.Turns[first].Minute;
            int v = visits.Count - 1;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = first; i < state.Turns.Count && v >= 0; i++)
            {
                var turn = state.Turns[i];
                if (ReferenceEquals(visits[v].Turn, turn))
                {
                    visits[v] = visits[v] with
                    {
                        Minute = Math.Clamp(turn.Minute - start, 0, MinutesPerChapter - 1),
                        Passage = visits[v].Passage && seen.Add(turn.FromSceneId)
                    };
                    v--;
                }
                if (book.FindScene(turn.FromSceneId) is { } from && book.FindScene(turn.SceneId) is { } destination &&
                    (from.Chapter != destination.Chapter || from.HistoryScope != destination.HistoryScope))
                    start = turn.Minute;
            }
        }

        internal Baseline For(string actor, string? target, int before, bool personal)
        {
            var key = (actor, target, before);
            lock (cache)
            {
                if (cache.TryGetValue(key, out var saved)) return saved;
                var events = Collect(actor, target, before, personal).Take(512).ToArray();
                var result = events.Length == 0 ? Baseline.Empty : new Baseline(events);
                if (cache.Count < 128) cache.Add(key, result);
                return result;
            }
        }

        private IEnumerable<BehaviorEvidence> Collect(string actor, string? target, int before, bool personal)
        {
            int after = Math.Max(recognizedAfter.GetValueOrDefault(actor),
                target == null ? 0 : recognizedAfter.GetValueOrDefault(target));
            var identities = book.ProfileIdentities;
            foreach (var (scene, turn, passage, action, minute) in visits)
            {
                if (turn.Revision <= after) yield break;
                if (turn.Revision >= before || Blocked(actor) || target != null && Blocked(target)) continue;
                bool Blocked(string id) => scene.People.Exists(p => p.Id == id && (p.Masked || p.LocalAddress));
                bool Matches(string? to) => (to == null ? personal : to == target) &&
                    identities.At(actor, to, scene.Chapter) == identities.At(actor, to, here.Chapter);

                var delivered = lines[turn.Revision].FirstOrDefault(line => line.Actor == actor &&
                    (target == null || line.Target == target));
                if (delivered != null && Matches(target))
                    yield return new(scene.Chapter, scene.Id, delivered.Reply ? "reply" : "speech", delivered.Words)
                    {
                        Minute = minute, Public = true, InCompany = delivered.InCompany, Revision = turn.Revision, TargetId = target
                    };
                if (delivered == null && Matches(target) && (target == null || target == scene.ViewpointId) &&
                    silences.Contains((turn.Revision, scene.Id, actor, scene.ViewpointId, turn.Minute)) &&
                    lines[turn.Revision].Any(line => !line.Reply && line.Target == actor && line.Actor == scene.ViewpointId) &&
                    CharacterDialogue.CanConvey(scene, actor, scene.ViewpointId))
                    yield return new(scene.Chapter, scene.Id, "silence", "No spoken answer was recorded.")
                    {
                        Minute = minute, Public = true, Revision = turn.Revision, TargetId = target
                    };
                foreach (var live in assessed[turn.Revision])
                {
                    if (live.ActorId != actor || live.TargetId != null && target != null && live.TargetId != target) continue;
                    foreach (var cue in live.Cues)
                    {
                        var to = ProfileCharacteristic.Find(cue.Trait)?.Directed == true ? live.TargetId : null;
                        if (!Matches(to)) continue;
                        // A model citation can be half a sentence. Only a
                        // complete, attributed line contributes to cadence.
                        var line = live.Kind == "dialogue" && delivered?.Target == live.TargetId ? delivered?.Words : null;
                        yield return new(scene.Chapter, scene.Id, live.Kind, line ?? cue.Evidence)
                        {
                            Minute = minute, Public = live.Kind != "decision", Revision = turn.Revision,
                            InCompany = line == null ? null : delivered?.InCompany,
                            Trait = cue.Trait, Value = cue.Value, TargetId = to
                        };
                    }
                }
                IEnumerable<BehaviorPattern> patterns = action == null ? [] : book.BehaviorPatterns[(scene.Id, action.Id)];
                if (passage) patterns = patterns.Concat(book.BehaviorPatterns[(scene.Id, null)]);
                foreach (var pattern in patterns)
                {
                    if (pattern.ActorId != actor || !Matches(pattern.TargetId) ||
                        !pattern.Public && scene.ViewpointId != actor && scene.ViewpointId != "source-narrator") continue;
                    var source = pattern.ActionId == null ? passage ? scene.Passage : null :
                        action != null && pattern.ActionId == action.Id ? action.Passage : null;
                    if (source == null || pattern.Start < 0 || pattern.Length is < 1 or > 420 ||
                        pattern.Start > source.Length - pattern.Length ||
                        pattern.ActionId == null && pattern.Minute > minute) continue;
                    yield return new(scene.Chapter, scene.Id, pattern.Kind, source.Substring(pattern.Start, pattern.Length))
                    {
                        Minute = pattern.ActionId == null ? pattern.Minute : minute,
                        Public = pattern.Public, Revision = turn.Revision, Trait = pattern.Trait,
                        Value = pattern.Value, TargetId = pattern.TargetId, Delivery = pattern.Delivery
                    };
                }
            }
        }
    }
}
