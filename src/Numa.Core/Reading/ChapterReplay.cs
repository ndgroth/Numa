namespace Numa.Core;

public sealed record ChapterRoute(string? ScenarioId, IReadOnlyList<string> Actions);

// Plan from an authored opening. The caller replays the returned commands
// through the reader so the normal passages, menus and receipts are saved.
public static class ChapterReplay
{
    private const int MaxTurns = 512, MaxAttempts = 1024, MaxOpenings = 8, MaxPending = 32;

    public static IEnumerable<Scene> Targets(BookEdition book) =>
        Chapters(book, book.Scenes).Select(group => group.FirstOrDefault(s => !s.Ending) ?? group.First());

    private static IEnumerable<IGrouping<(int Chapter, string ViewpointId), Scene>> Chapters(BookEdition book, IEnumerable<Scene> scenes) =>
        scenes.Where(s => s.Chapter > 0 && s.HistoryScope == null && !PovChoices.IsPicker(book, s) && s.ReplyReturn == null)
            .GroupBy(s => (s.Chapter, s.ViewpointId));

    public static ChapterRoute? Plan(BookEdition book, int chapter, string viewpointId,
        Func<string?, Reading> start, CancellationToken token,
        Func<Reading, IReadOnlyList<StoryAction>, IReadOnlyList<string>>? menu = null, string? targetScene = null)
    {
        token.ThrowIfCancellationRequested();
        var target = Chapters(book, book.Chapters?[chapter] ?? book.Scenes)
            .FirstOrDefault(group => group.Key == (chapter, viewpointId));
        if (target == null) return null;
        // A numbered final chapter may itself be an ending. Ignore closing
        // screens when the same character has a playable scene in the chapter.
        var ending = target.All(s => s.Ending);
        var distance = Distances(book, target.Where(s => s.Ending == ending &&
            (targetScene == null || targetScene == s.Id)), token);
        var openings = book.Scenarios.Select(s => (Id: (string?)s.Id, s.Scene))
            .Prepend((Id: (string?)null, Scene: book.StartScene))
            .Where(s => distance.ContainsKey(s.Scene))
            .OrderByDescending(s => book.FindScene(s.Scene)!.ViewpointId == viewpointId)
            .ThenByDescending(s => s.Id == null)
            .ThenBy(s => book.FindScene(s.Scene)!.Chapter)
            .Take(MaxOpenings);

        int attempts = 0;
        foreach (var opening in openings)
        {
            token.ThrowIfCancellationRequested();
            var pending = new LinkedList<Step>();
            pending.AddFirst(new Step(start(opening.Id), null, []));
            while (pending.First is { Value: var step })
            {
                token.ThrowIfCancellationRequested();
                if (++attempts > MaxAttempts) return null;
                pending.RemoveFirst();
                var state = step.Before;
                if (step.Action != null)
                {
                    // This is an eligible action from the exact state below.
                    // Skip hypothetical decision comparisons during the search.
                    try { state = StoryEngine.ApplyResolved(book, state, step.Action); }
                    catch (InvalidOperationException) { continue; }
                    // Suggestions depend on what was offered on previous turns.
                    if (step.Menu.Count > 0)
                        state.Turns[^1] = state.Turns[^1] with { Offered = [.. step.Menu] };
                }
                if (!distance.TryGetValue(state.SceneId, out var remaining)) continue;
                if (remaining == 0)
                    return new(opening.Id, state.Turns.Select(ActionTiming.SelectedActionId).ToArray());
                if (state.Revision + remaining > MaxTurns) continue;

                var available = StoryEngine.Available(book, state);
                var offered = menu?.Invoke(state, available) ?? StoryEngine.Suggest(book, state).Select(a => a.Id).ToArray();
                token.ThrowIfCancellationRequested();
                var choices = Choices(book, state, viewpointId, distance, available, offered);
                // Follow the preferred path first. Retain only recent forks so
                // a long book cannot retain a full history for every branch.
                foreach (var action in choices.Take(MaxPending).Reverse())
                {
                    pending.AddFirst(new Step(state, action, offered));
                    if (pending.Count > MaxPending) pending.RemoveLast();
                }
            }
        }
        return null;
    }

    private sealed record Step(Reading Before, StoryAction? Action, IReadOnlyList<string> Menu);

    // An inspection can lead to another scene on success. Its actual outcome
    // is resolved only when the engine plays the action.
    private static string? Destination(StoryAction action) => action.Inspection?.FoundTo ?? action.To;

    private static IEnumerable<StoryAction> Choices(BookEdition book, Reading state, string viewpointId,
        Dictionary<string, int> distance, IReadOnlyList<StoryAction> available, IReadOnlyList<string> offered)
    {
        var scene = book.FindScene(state.SceneId)!.At(state);
        HashSet<string>? roles = null;
        bool Candidate(StoryAction action)
        {
            if (Destination(action) is not { } to || to == scene.Id)
            {
                // A local decision may be the prerequisite for an exit.
                if (!offered.Contains(action.Id) || action.IsIncidental) return false;
            }
            else
            {
                if (!distance.ContainsKey(to)) return false;
                if (!ReadingControls.PassageLink(action) && !offered.Contains(action.Id))
                {
                    // A marker-bound perspective cannot be selected at page end.
                    if (scene.Interventions.Any(c => c.ActionId == action.Id)) return false;
                    roles ??= PovChoices.ForOpening(book, scene).Concat(PovChoices.InSection(book, scene))
                        .Select(p => p.Action.Id).ToHashSet(StringComparer.Ordinal);
                    if (!roles.Contains(action.Id)) return false;
                }
            }
            return !state.Turns.Any(t => t.FromSceneId == scene.Id && t.ActionId == action.Id);
        }

        // Prefer normal chapter links, then a forward decision on this
        // character's route. Stable ordering breaks ties in edition order.
        return available.Where(Candidate)
            .Select(a => (Action: a, Next: book.FindScene(Destination(a) ?? scene.Id)!))
            .OrderByDescending(x => ReadingControls.Continue(x.Action))
            .ThenByDescending(x => x.Next.Id != scene.Id)
            .ThenByDescending(x => x.Next.ViewpointId == viewpointId)
            .ThenByDescending(x => x.Next.ViewpointId == scene.ViewpointId)
            .ThenBy(x => distance[x.Next.Id])
            .Select(x => x.Action);
    }

    // Static edges only guide the search. Every proposed step still has to
    // pass the live eligibility checks and actually reach its destination.
    private static Dictionary<string, int> Distances(BookEdition book, IEnumerable<Scene> targets, CancellationToken token)
    {
        var incoming = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var rules = book.Rules.Where(r => r.Action.To != null).ToLookup(r => r.Action.To!, StringComparer.Ordinal);
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            foreach (var action in scene.Actions)
            {
                if (Destination(action) is not { } to || to == scene.Id) continue;
                if (!incoming.TryGetValue(to, out var sources)) incoming[to] = sources = [];
                sources.Add(scene.Id);
            }
        }
        var distance = targets.ToDictionary(s => s.Id, _ => 0, StringComparer.Ordinal);
        var queue = new Queue<string>(distance.Keys);
        while (queue.TryDequeue(out var id))
        {
            token.ThrowIfCancellationRequested();
            if (distance[id] == MaxTurns) continue;
            if (incoming.TryGetValue(id, out var sources))
                foreach (var source in sources)
                    if (distance.TryAdd(source, distance[id] + 1)) queue.Enqueue(source);
            // An edition-wide link can apply to every scene. Check its
            // origins on demand instead of materializing all those edges.
            foreach (var rule in rules[id])
            {
                token.ThrowIfCancellationRequested();
                foreach (var scene in book.Scenes)
                    if (!distance.ContainsKey(scene.Id) && rule.AppliesTo(scene))
                    {
                        distance.Add(scene.Id, distance[id] + 1);
                        queue.Enqueue(scene.Id);
                    }
            }
        }
        return distance;
    }
}
