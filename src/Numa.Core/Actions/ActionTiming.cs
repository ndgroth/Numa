namespace Numa.Core;

// Offsets are measured from the beginning of a single choice. Ordinary action
// effects, travel, dialogue and outcome text belong to successful completion.
public sealed record ActionPhase(int Minute)
{
    public IReadOnlyList<string> Add { get; init; } = [];
    public IReadOnlyList<string> Remove { get; init; } = [];

    internal IEnumerable<string> Removals(BookEdition book) =>
        Remove.Concat(Add.SelectMany(id => book.ExclusiveFacts.GetValueOrDefault(id, [])));
}

public sealed record ActionTiming(string Interrupted)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WorkRule? Work { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Activity { get; init; }
    public IReadOnlyList<ActionPhase> Phases { get; init; } = [];

    // The colon is outside the alphabet of authored IDs. A failed attempt can
    // never match a completion trigger, a practice rule or a narrative payoff.
    private const string Prefix = "interrupted:";
    public static string SelectedActionId(Turn turn) => WasInterrupted(turn) ? turn.ActionId[Prefix.Length..] : turn.ActionId;
    internal static bool WasInterrupted(Turn turn) => turn.ActionId.StartsWith(Prefix, StringComparison.Ordinal);

    internal (Reading State, StoryAction Outcome, int Elapsed) Resolve(
        BookEdition book, Scene origin, Reading before, StoryAction action, int duration, WatchCondition? until)
    {
        var tracks = book.FormatVersion >= 20 && Activity != null;
        var prior = tracks ? ActivityProgress.Latest(before,origin.ViewpointId,origin.Id,action.Id) : null;
        if (prior?.Abandoned == true) prior = null;
        if (prior != null && (prior.Completed || prior.Remaining != duration) ||
            !ActivityProgress.Ready(book,origin,before,Work))
            throw new InvalidOperationException("The selected activity is no longer available.");
        int credit = prior?.MinutesWorked ?? 0;
        var finish = before.Minute + duration;
        var travelling = StoryEvents.InTransit(book, origin, action.To);
        var stop = before.Minute + StoryTime.WaitDuration(book, origin, before, duration, travelling);
        if (until?.Deadline is int deadline) stop = Math.Min(stop, deadline);
        var watches = ReaderIntentions.Watches(origin,before,until);
        if (travelling)
            watches = watches.Where(w => w.Kind is not ("arrival" or "weather" or "open" or "closed")).ToArray();
        var turn = new Turn
        {
            Revision = before.Revision + 1, Minute = before.Minute,
            FromSceneId = origin.Id, SceneId = origin.Id, Location = origin.Location,
            ActionId = Prefix + action.Id, Label = action.Label, Passage = Interrupted
        };
        // All checkpoints belong to the same revision. Only the final receipt
        // can leave this method. No intermediate state mutates the parent fork.
        var current = before with { Revision = turn.Revision, Turns = [..before.Turns, turn] };
        var phaseIndex = prior?.NextPhase ?? 0;
        // A stop exactly on a phase boundary occurs before that phase's
        // change. Run the deferred step only on a committed continuation.
        if (phaseIndex < Phases.Count && Phases[phaseIndex].Minute == credit)
        {
            current = ApplyPhase(book, origin, current, Phases[phaseIndex], travelling);
            phaseIndex++;
        }

        while (current.Minute < stop)
        {
            var nextPhase = phaseIndex < Phases.Count ? before.Minute + (Phases[phaseIndex].Minute-credit) : finish;
            var next = Math.Min(nextPhase, stop);
            foreach (var pending in current.Events)
                if (pending.Outcome == EventOutcome.Pending && pending.DueMinute > current.Minute)
                    next = Math.Min(next, pending.DueMinute);
            if (!travelling) next = CharacterReality.NextEncounter(origin, current, next);
            next = ActivityProgress.NextExpiry(book,current,Work,next);
            if (watches.Length != 0) next = ReaderIntentions.NextCheck(book,origin,current,next,watches);
            var lastMemory = current.CharacterMemories.Count;
            var lastExperience = current.ExperienceHistory.Count;
            current = current with { Minute = next };
            current.Turns[^1] = turn with { Minute = next };
            // The departure site still changes during a journey. Only those
            // who stayed behind can witness its events and encounters.
            if (!travelling) current = CharacterReality.StageElapsed(origin, current);
            current = StoryEvents.Advance(book, origin, origin, current, duringAction: true, travelling: travelling);
            if (ActivityProgress.Undone(origin,current,Work) || !ActivityProgress.Ready(book,origin,current,Work)) break;
            if (watches.Length != 0)
            {
                current = Correspondence.Deliver(book,current);
                if (next < finish && watches.Any(w => ReaderIntentions.Observed(book,origin,before,current,w))) break;
            }

            var encounters = current.ExperienceHistory.Skip(lastExperience);
            if (next == stop && stop < finish ||
                StoryEvents.Interrupted(book,origin,current,lastMemory) ||
                encounters.Any(e => e.State == "interrupt" && e.Detail != null))
                break;

            // An unobserved event cannot stop the traveller at a distance.
            // At a checkpoint the next operation itself tests its prerequisites.
            var observed = current.CharacterMemories.Skip(lastMemory)
                .Any(m => m.CharacterId == origin.ViewpointId && m.Kind == "event-observation");
            if ((observed || next == nextPhase || encounters.Any(e => e.Detail != null)) &&
                !StoryEngine.Available(book, current).Any(a => a.Id == action.Id))
                break;
            if (next == finish) return (Effects(true), action, duration);
            if (next == nextPhase)
                current = ApplyPhase(book, origin, current, Phases[phaseIndex++], travelling);
        }

        var elapsed = current.Minute - before.Minute;
        var interruption = new StoryAction
        {
            Id = turn.ActionId, Label = action.Label, Passage = Interrupted, Minutes = elapsed
        };
        return (Effects(false), interruption, elapsed);

        // The ordinary commit path owns the clock, turn and completion effects.
        // Keep only the work and event histories accumulated on the way.
        Reading Effects(bool complete)
        {
            var progress = current;
            if (tracks)
            {
                // Losing the prerequisite at the final checkpoint still
                // requires the last minute of work to be completed later.
                int spent = complete ? duration : Math.Min(duration-1,current.Minute-before.Minute);
                progress = ActivityProgress.Record(current,origin,action,credit+spent,duration-spent,phaseIndex);
            }
            return progress with { Minute = before.Minute, Revision = before.Revision, Turns = before.Turns };
        }
    }

    private static Reading ApplyPhase(BookEdition book, Scene scene, Reading state, ActionPhase phase, bool travelling)
    {
        var facts = state.Facts.ToHashSet(StringComparer.Ordinal);
        facts.ExceptWith(phase.Removals(book));
        facts.UnionWith(phase.Add);
        state = state with { Facts = facts.Order(StringComparer.Ordinal).ToList() };
        // A temporary change can cancel a maintained event even if the next
        // phase restores the old condition before that event would fall due.
        return StoryEvents.Advance(book, scene, scene, state, duringAction: true, travelling: travelling);
    }

    internal static void Validate(BookEdition book, IReadOnlyDictionary<string, Scene> scenes)
    {
        var timedRules = book.Rules.Where(r => r.Action.Timing != null).ToArray();
        if (timedRules.Length == 0 && !book.Scenes.Any(s => s.Actions.Any(a => a.Timing != null))) return;
        var facts = book.Facts.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var permanent = book.EventRules.Where(r => r is { Permanent: true }).SelectMany(r => r.Add).ToHashSet();
        foreach (var scene in scenes.Values)
        foreach (var action in scene.Actions.Where(a => a.Timing != null)
            .Concat(timedRules.Where(r => r.AppliesTo(scene)).Select(r => r.Action)))
        {
            var timing = action.Timing!;
            if (timing.Work != null) ActivityProgress.Validate(book,scene,action,timing.Work);
            if (timing.Activity is { } activity && (book.FormatVersion < 19 || action.To != null ||
                string.IsNullOrWhiteSpace(activity) || activity.Length > 60 || activity.Any(char.IsControl) ||
                activity.Trim() != activity))
                throw new BookValidationException($"'{action.Id}' needs a local format 19 activity with a short name.");
            var minutes = WorldRules.Duration(scene, action);
            if (book.FormatVersion < 15 || minutes is < 1 or > 1440 ||
                scene.ViewpointId == "source-narrator" || scene.Id == "choose-viewpoint" ||
                action.To != null && scenes[action.To].ViewpointId != scene.ViewpointId ||
                string.IsNullOrWhiteSpace(timing.Interrupted) || timing.Interrupted.Length > 1200 ||
                timing.Interrupted.Any(char.IsControl) || timing.Interrupted == action.Passage ||
                timing.Phases is not { Count: <= 16 })
                throw new BookValidationException($"'{action.Id}' needs a timed character action of 1–1,440 minutes in format 15, with a separate interruption outcome.");

            var previous = -1;
            foreach (var phase in timing.Phases)
            {
                if (phase == null || phase.Minute <= previous || phase.Minute >= minutes ||
                    phase.Add is not { Count: <= 16 } || phase.Remove is not { Count: <= 16 } ||
                    phase.Add.Count + phase.Remove.Count == 0)
                    throw new BookValidationException($"'{action.Id}' needs distinct ordered phases before completion.");
                var ids = phase.Add.Concat(phase.Remove).ToArray();
                if (ids.Distinct().Count() != ids.Length ||
                    ids.Any(id => id == null || !facts.TryGetValue(id, out var fact) ||
                        fact.Fixture is { } fixture && !scene.Fixtures.Contains(fixture)) ||
                    phase.Removals(book).Any(id => phase.Add.Contains(id) || action.Requires.Contains(id) || permanent.Contains(id)) ||
                    phase.Add.Any(action.Forbids.Contains))
                    throw new BookValidationException($"'{action.Id}' needs compatible, accessible phase facts that preserve its prerequisites and permanent events.");
                previous = phase.Minute;
            }
        }
    }
}
