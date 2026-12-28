using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal sealed record RouteInstruction(string ActionId, string Label)
{
    internal static RouteInstruction From(Turn turn) => new(turn.ActionId, turn.Label);
}

internal sealed record RouteDestination(string SceneId, string Title, int Chapter);

internal sealed record RouteComparison(string Role, string Name, string Scene, int Chapter,
    IReadOnlyList<ChoiceCard> Options, ChoiceCard First, ChoiceCard Second, MatchedComparison Result,
    bool AfterObservation, bool ReturnedFromDetour, string Opening, string? ScenarioId, string SceneId, string EditionDigest,
    IReadOnlyList<RouteInstruction> Approach, IReadOnlyList<RouteInstruction> FirstReturn, IReadOnlyList<RouteInstruction> SecondReturn)
{
    internal int ApproachSteps => Approach.Count;
}

internal sealed record RouteSearch(RouteComparison? Comparison, bool TriedObservation, bool Limited = false);

internal static partial class MatchedHistory
{
    internal const int ApproachDepth = 16;
    internal const int ChapterApproachDepth = 112;
    internal const int ComparisonDepth = 8;
    internal const int CallbackDepth = 48;
    internal const int ReturnDepth = 2;
    private const int ApproachBudget = 32;
    private const int OpeningLimit = 8;

    // Work on fresh previews only. No submitted text, engine IDs from another
    // viewpoint, live model calls or changes to the editor's current reading.
    internal static async Task<RouteComparison?> TryRouteAsync(PublishedBook edition, string role,
        string? first, string? second, CancellationToken token) =>
        (await SearchRouteAsync(edition, role, first, second, token)).Comparison;

    internal static async Task<RouteSearch> SearchRouteAsync(PublishedBook edition, string role,
        string? first, string? second, CancellationToken token, int? chapter = null, string? targetScene = null)
    {
        token.ThrowIfCancellationRequested();
        var book = edition.Book;
        if (role.Length is 0 or > 200 || role == FullBookCompiler.BaselineId) return new(null, false);
        if (first != null && first == second)
            throw new InvalidOperationException("Choose two different options from the current decision.");
        // A scene link narrows the ordinary search. Never start a reading at an
        // arbitrary scene or assume the choices listed in an edition are active.
        if (targetScene != null)
        {
            if (book.FindScene(targetScene) is not { Ending: false } target || target.ViewpointId != role ||
                PovChoices.IsPicker(book, target) || chapter.HasValue && target.Chapter != chapter)
                return new(null, false);
            chapter = target.Chapter;
        }
        if (chapter != null && !book.Scenes.Any(s => s.ViewpointId == role && s.Chapter == chapter && !s.Ending))
            return new(null, false);
        var depthLimit = chapter.HasValue ? ChapterApproachDepth : ApproachDepth;
        int remaining = ApproachBudget + depthLimit - ApproachDepth;
        bool observed = false;
        bool limited = false;
        var approach = new List<RouteInstruction>(depthLimit);
        var openings = book.Scenarios.Where(s => book.FindScene(s.Scene) is { Ending: false } scene &&
            scene.ViewpointId == role).Select(s => (Id: (string?)s.Id, s.Scene));
        if (book.FindScene(book.StartScene)?.ViewpointId == role && !book.Scenarios.Any(s => s.Scene == book.StartScene))
            openings = openings.Prepend((null,book.StartScene));
        // Keep one shared search budget across authored openings, including
        // scenarios with the same entry scene but different initial knowledge.
        var candidatesByOpening = openings.OrderByDescending(s => s.Scene == targetScene)
            .ThenByDescending(s => chapter.HasValue && book.FindScene(s.Scene)?.Chapter == chapter)
            .ThenByDescending(s => s.Id == "as-" + role).ThenByDescending(s => s.Scene == book.StartScene)
            .Take(OpeningLimit + 1).ToArray();
        foreach (var opening in candidatesByOpening.Take(OpeningLimit))
        {
            token.ThrowIfCancellationRequested();
            var start = edition.StartReading(opening.Id);
            var result = await SearchAsync(PreviewNavigation.Open(edition, start), null);
            if (result != null) return new(result, observed);
        }
        if (first != null || second != null)
            throw new InvalidOperationException("The selected choices were not offered together on the paths tested.");
        return new(null, observed, limited || candidatesByOpening.Length > OpeningLimit);

        async Task<RouteComparison?> SearchAsync(SavedRun current, string? returnTo)
        {
            token.ThrowIfCancellationRequested();
            var scene = edition.Scene(current.State.SceneId).At(current.State);
            if (scene.Ending || scene.ViewpointId != role || PovChoices.IsPicker(book, scene)) return null;
            var candidates = VisibleChoices(edition, current, scene, out var shown);
            var options = shown.Where(c => candidates.Any(a => a.Id == c.Id && RouteReview.IsSceneChoice(a)) &&
                    scene.Actions.Any(a => a.Id == c.Id))
                .DistinctBy(c => c.Label.Trim(), StringComparer.OrdinalIgnoreCase)
                .Take(StoryEngine.MaximumSuggestions).ToArray();
            if (options.Length >= 2 && (chapter == null || chapter == scene.Chapter) &&
                (targetScene == null || scene.Id == targetScene) &&
                (first == null || options.Any(c => c.Id == first)) &&
                (second == null || options.Any(c => c.Id == second)))
            {
                var a = options.First(o => first == null ? o.Id != second : o.Id == first);
                var b = options.First(o => second == null ? o.Id != a.Id : o.Id == second);
                var left = await PlayAsync(edition, Reload(current), a.Id, token);
                var right = await PlayAsync(edition, Reload(current), b.Id, token);
                RouteInstruction[] firstReturn = [];
                RouteInstruction[] secondReturn = [];
                var returned = false;
                if (returnTo != null &&
                    await ReturnAsync(edition, left, scene.Id, returnTo, token) is { } leftHome &&
                    await ReturnAsync(edition, right, scene.Id, returnTo, token) is { } rightHome)
                {
                    firstReturn = leftHome.State.Turns.Skip(left.State.Revision).Select(RouteInstruction.From).ToArray();
                    secondReturn = rightHome.State.Turns.Skip(right.State.Revision).Select(RouteInstruction.From).ToArray();
                    left = leftHome;
                    right = rightHome;
                    returned = true;
                }
                var comparison = await CompareRunsAsync(edition, Reload(left), Reload(right), null, token,
                    forkMinute: current.State.Minute, routeRole: role);
                var opening = book.Scenarios.FirstOrDefault(s => s.Id == current.State.ScenarioId)?.Title
                    ?? edition.Scene(book.StartScene).Title;
                return new(role, scene.ViewpointName ?? role, scene.Title, scene.Chapter, options, a, b, comparison,
                    current.State.Turns.Any(t => t.FromSceneId == t.SceneId), returned, opening, current.State.ScenarioId, scene.Id,
                    edition.Digest, approach.ToArray(), firstReturn, secondReturn);
            }

            // Re-evaluate the menu after each observation. Inventory counts alone cannot
            // distinguish a pair from two mutually exclusive steps in a sequence.
            // A chapter filter is a request to play towards that chapter. Prefer an
            // onward step over an optional stop until we get there. Retain the same
            // reader menus, costs and disclosure rules on the entire approach.
            var approaching = targetScene != null ? scene.Id != targetScene : chapter.HasValue && scene.Chapter < chapter.Value;
            foreach (var action in candidates.OrderByDescending(a => targetScene != null && a.To == targetScene)
                .ThenBy(a => Forward(book, scene, a) != approaching))
            {
                var local = action.To == null || action.To == scene.Id;
                if (local ? current.State.Turns.Any(t => t.FromSceneId == scene.Id && t.ActionId == action.Id)
                    : !Forward(book, scene, action) || current.State.Turns.Any(t => t.FromSceneId == action.To)) continue;
                if (remaining == 0 || current.State.Turns.Count >= depthLimit)
                {
                    limited = true;
                    break;
                }
                remaining--;
                var next = await PlayAsync(edition, current, action.Id, token);
                observed |= local;
                var home = scene.Actions.Any(a => a.Id == action.Id) ? returnTo : scene.Id;
                approach.Add(RouteInstruction.From(next.State.Turns[^1]));
                if (await SearchAsync(next, home) is { } pair) return pair;
                approach.RemoveAt(approach.Count - 1);
            }
            return null;
        }
    }

    // A shared travel link can lead to alternatives away from the main route.
    // Compare back at the departure scene only if both previews actually get home.
    private static async Task<SavedRun?> ReturnAsync(PublishedBook edition, SavedRun run, string fork, string home,
        CancellationToken token)
    {
        for (int i = 0; i < ReturnDepth && run.State.SceneId != home; i++)
        {
            token.ThrowIfCancellationRequested();
            var scene = edition.Scene(run.State.SceneId).At(run.State);
            if (scene.Ending || scene.ViewpointId != edition.Scene(home).ViewpointId) return null;
            var links = VisibleChoices(edition, run, scene);
            var back = links.FirstOrDefault(a => a.To == home) ??
                links.FirstOrDefault(a => scene.Id != fork && a.To == fork);
            if (back == null) return null;
            run = await PlayAsync(edition, run, back.Id, token);
        }
        return run.State.SceneId == home ? run : null;
    }

    // Follow only a shared onward action from the same scene. Stopping at a
    // divergence avoids treating two unrelated actions with the same ID as one.
    private static string? CommonStep(PublishedBook edition, SavedRun left, SavedRun right, string? planned)
    {
        if (left.State.SceneId != right.State.SceneId) return null;
        var scene = edition.Scene(left.State.SceneId);
        if (scene.Ending) return null;
        var available = VisibleChoices(edition, right, scene.At(right.State)).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        return VisibleChoices(edition, left, scene.At(left.State))
            .FirstOrDefault(a => available.Contains(a.Id) && Forward(edition.Book, scene, a) &&
                (planned == null ? scene.Actions.Any(x => x.Id == a.Id) : a.To == planned))?.Id;
    }

    private static bool Forward(BookEdition book, Scene scene, StoryAction action) =>
        action.To is { } next && next != scene.Id && book.FindScene(next)?.ViewpointId == scene.ViewpointId;

    // Use conditions only to locate the nearest possible callback. They never
    // enter the report or authorize a move. CommonStep still checks both menus.
    private static string[] CallbackPath(BookEdition book, Scene start, Reading left, Reading right, CancellationToken token)
    {
        var changed = left.Facts.ToHashSet(StringComparer.Ordinal);
        changed.SymmetricExceptWith(right.Facts);
        if (changed.Count == 0) return [];
        return DependencyPath(book, start, CallbackDepth - ComparisonDepth, token,
            action => action.Requires.Any(changed.Contains) || action.Forbids.Any(changed.Contains),
            scene => scene.Arrivals.Any(arrival => arrival.Requires.Any(changed.Contains)));
    }

    private static string[] DependencyPath(BookEdition book, Scene start, int depth, CancellationToken token,
        Func<StoryAction, bool> matches, Func<Scene, bool>? arrival = null)
    {
        const int nodeLimit = 128;
        var seen = new HashSet<string>(StringComparer.Ordinal) { start.Id };
        var queue = new Queue<(Scene Scene, string[] Path)>();
        queue.Enqueue((start, []));
        while (queue.TryDequeue(out var node))
        {
            token.ThrowIfCancellationRequested();
            var scene = node.Scene;
            if (node.Path.Length > 0 && arrival?.Invoke(scene) == true)
                return node.Path;
            var links = scene.Actions.Concat(book.Rules.Where(r => r.AppliesTo(scene)).Select(r => r.Action));
            foreach (var action in links)
            {
                if (node.Path.Length > 0 && !ReadingControls.Utility(action) && !action.IsIncidental && matches(action))
                    return node.Path;
                if (seen.Count == nodeLimit || node.Path.Length >= depth ||
                    action.To is not { } target || book.FindScene(target) is not { Ending: false } next ||
                    next.ViewpointId != start.ViewpointId || !seen.Add(target)) continue;
                queue.Enqueue((next, [.. node.Path, target]));
            }
        }
        return [];
    }

    private static StoryAction[] VisibleChoices(PublishedBook edition, SavedRun run, Scene scene) =>
        VisibleChoices(edition, run, scene, out _);

    private static StoryAction[] VisibleChoices(PublishedBook edition, SavedRun run, Scene scene,
        out IReadOnlyList<ChoiceCard> menu)
    {
        // Use the reader's actual authored choices at this position. A label
        // such as “Listen for the reply” is a button, not generated narration.
        // Unshown alternatives are never submitted as custom text here.
        var segment = FirstSegment(edition, run);
        var shown = segment?.Choices ?? run.Moments[^1].Menu ?? [];
        menu = shown;
        var eligible = StoryEngine.Available(edition.Book, run.State).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var links = edition.Book.Rules.Where(r => r.AppliesTo(scene) && Forward(edition.Book, scene, r.Action))
            .Select(r => r.Action);
        return scene.Actions.Concat(links).Where(a => eligible.Contains(a.Id) &&
            (segment == null && ReadingControls.Continue(a) ||
             !a.IsIncidental && !ReadingControls.Utility(a) && shown.Any(c => c.Id == a.Id && c.Label == a.Label))).ToArray();
    }
}
