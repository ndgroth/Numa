using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class DecisionJournal
{
    private sealed class HistoryGates
    {
        private readonly ILookup<int, SituationRecord> situations;
        private readonly ILookup<int, ArcProgress> progress;
        private readonly ILookup<int, CharacterDevelopment> practice;
        private readonly Dictionary<string, List<SituationRecord>> values = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (ArcProgress Start, ArcProgress Latest)> stages = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Actor, string Key), List<CharacterDevelopment>> levels = [];
        private readonly Dictionary<(string Actor, string? Scope, string Topic),
            Dictionary<(string Scene, string Action), RecordedTurn>> efforts = [];

        internal HistoryGates(Reading state, int first, int last)
        {
            // The three histories are append-only and ordered by revision.
            // Include the initial values only when the opening is in range.
            ILookup<int, T> Window<T>(List<T> rows, Func<T, int> revision)
            {
                var (start, end) = RevisionRange(rows, revision, first == 1 ? 0 : first, last - 1);
                // A partial history could lose a reset and point to a stale cause.
                return rows.Skip(start).Take(end - start > Horizon ? 0 : end - start).ToLookup(revision);
            }
            situations = Window(state.SituationHistory, r => r.Revision);
            progress = Window(state.Progress, r => r.Revision);
            practice = Window(state.DevelopmentHistory, r => r.Revision);
            if (first == 1) Advance(0);
        }

        // A decision reads the state from before its own turn. Advance even
        // when the turn was private, automatic or taken by another character.
        internal void Advance(int revision)
        {
            foreach (var row in situations[revision])
            {
                if (!values.TryGetValue(row.SituationId, out var changes)) values[row.SituationId] = changes = [];
                changes.Add(row);
            }
            foreach (var row in progress[revision])
            {
                var key = row.Change.ArcId;
                // A new status or audience can leave the required stage unchanged.
                var start = stages.TryGetValue(key, out var previous) && previous.Latest.Change.Stage == row.Change.Stage
                    ? previous.Start : row;
                stages[key] = (start, row);
            }
            foreach (var row in practice[revision])
            {
                var key = (row.ActorId, row.Key);
                if (!levels.TryGetValue(key, out var changes)) levels[key] = changes = [];
                changes.Add(row);
            }
        }

        internal void Link(BookEdition book, EvidenceWindow result, Dictionary<int, RecordedTurn> decisions,
            RecordedTurn step, StoryAction action)
        {
            var actor = step.Origin.ViewpointId;
            StoryAction? Direct(int revision, string scene, string kind, string key)
            {
                if (!decisions.TryGetValue(revision, out var cause) || !SameRoute(cause, step) ||
                    cause.Turn.Minute > step.Before.Minute || cause.Origin.Id != scene ||
                    cause.Turn.Audit?.Changes.Any(c => c.Kind == kind &&
                        c.Subject == key && c.CauseRevision == revision && c.KnownTo.Contains(actor)) != true) return null;
                return RecordedTurn.AuthoredAction(book, cause.Origin, cause.Turn.ActionId);
            }

            foreach (var gate in action.SituationRequires)
            {
                if (!values.TryGetValue(gate.SituationId, out var history)) continue;
                // Find the start of the uninterrupted qualifying interval.
                // A later increase within it did not unlock the option again.
                for (int i = history.Count - 1; i >= 0; i--)
                {
                    var row = history[i];
                    if (row.Observation || row.Cause != SituationCause.Action || !row.KnownTo.Contains(actor) ||
                        !Situations.Matches(row, gate) ||
                        Direct(row.Revision, row.SceneId, "situation", row.SituationId) is not { } source ||
                        source.Id != row.SourceId || row.Minute != decisions[row.Revision].Turn.Minute ||
                        !source.SituationChanges.Any(c => c.SituationId == row.SituationId && !c.Observe))
                        break;
                    if (i == 0 && result.First > 1) break;
                    if (i > 0 && (!history[i - 1].KnownTo.Contains(actor) || history[i - 1].Minute > row.Minute)) break;
                    if (i > 0 && Situations.Matches(history[i - 1], gate)) continue;
                    result.Join(row.Revision, step.Number, Basis.Situation);
                    break;
                }
            }

            foreach (var gate in action.ArcRequires)
            {
                if (!stages.TryGetValue(gate.ArcId, out var stage) || !stage.Latest.Change.KnownTo.Contains(actor)) continue;
                var row = stage.Start;
                if (row.Change.Stage != gate.Stage ||
                    !row.Change.KnownTo.Contains(actor) || !book.Arcs.Any(a => a.Id == gate.ArcId && a.ReaderVisible) ||
                    Direct(row.Revision, row.SceneId, "arc", gate.ArcId) is not { } source ||
                    !source.ArcChanges.Any(c => c.ArcId == gate.ArcId && c.Stage == gate.Stage &&
                        c.Status == row.Change.Status && c.KnownTo.Contains(actor))) continue;
                result.Join(row.Revision, step.Number, Basis.Stage);
            }

            foreach (var track in step.Origin.World?.Development ?? [])
            {
                if (track.Dependent || track.Actor(step.Origin) != actor || !track.Gates(action.Id) ||
                    !levels.TryGetValue((actor, track.Key), out var entries)) continue;
                var history=entries.Where(row=>book.FindScene(row.SceneId)?.HistoryScope==step.Origin.HistoryScope).ToArray();
                if (history.Length==0) continue;
                var after = track.After.Contains(action.Id);
                if (track.Adaptation != null && At(history[^1], step.Before.Minute) != after) continue;
                for (int i = history.Length - 1; i >= 0; i--)
                {
                    var row = history[i];
                    if ((row.Level >= track.Threshold) != after ||
                        Direct(row.Revision, row.SceneId, "development", row.Key) is not { } source ||
                        row.ActionId != source.Id) break;
                    var origin = book.ScenesById[row.SceneId];
                    if (origin.World?.Development?.Any(t => t.Key == track.Key && t.Actor(origin) == actor &&
                        t.SameScale(track) && t.Experiences.Any(e => e.ActionId == source.Id)) != true) break;
                    if (i > 0 && row.Previous != history[i - 1].Level) break;
                    bool before = row.Previous >= track.Threshold;
                    if (track.Adaptation != null)
                    {
                        // Previous stores the last recorded level. Inactivity
                        // may already have moved it across the threshold.
                        if (row.PractisedAt is not int at || at != decisions[row.Revision].Turn.Minute ||
                            i == 0 && result.First > 1) break;
                        before = i == 0 ? track.Initial >= track.Threshold : At(history[i - 1], at);
                    }
                    if (before == after) continue;
                    result.Join(row.Revision, step.Number, Basis.Practice);
                    break;
                }

                bool At(CharacterDevelopment prior, int minute) =>
                    CharacterGrowth.LevelAt(prior,minute,track)>=track.Threshold;
            }

            var scope = step.Origin.HistoryScope;
            if (action.Pursuit is { } pursuit && efforts.TryGetValue((actor, scope, pursuit.Topic), out var prior))
            {
                var eligible = prior.Values.Where(p => SameRoute(p, step));
                var sources = eligible.DistinctBy(p => p.Origin.Id).Take(pursuit.DistinctScenes).ToList();
                if (sources.Count == pursuit.DistinctScenes)
                {
                    var chosen = sources.Select(p => p.Number).ToHashSet();
                    sources.AddRange(eligible.Where(p => !chosen.Contains(p.Number)).Take(pursuit.DistinctActions - sources.Count));
                    if (sources.Count == pursuit.DistinctActions)
                        foreach (var cause in sources) result.Join(cause.Number, step.Number, Basis.Pursuit);
                }
            }
            if (step.Turn.Topic is not { } topic || !EmergentThreads.Contributes(book, step.Origin, step.Turn)) return;
            var key = (actor, scope, topic);
            if (!efforts.TryGetValue(key, out var contributions)) efforts[key] = contributions = [];
            contributions.TryAdd((step.Origin.Id, action.Id), step);
        }
    }
}
