using Numa.Core;

namespace Numa.Web.Services;

internal sealed record DetourReturn(int Version, int Revision, string SceneId, string ActionId, string Label);
internal sealed record DetourGoal(int Version, int Revision, string SceneId, string ActorId, string ActionId,
    string Purpose, string Progress, int Episode);

public static partial class ReaderDetours
{
    internal const int MaximumEpisodes = 8;

    // The branch can retain a genuine earlier loss. Neither the progress
    // sentence nor any number of episodes satisfies the missing condition.
    internal static ReadingWorld.Disruption? GoalFor(PublishedBook book, SavedRun save)
    {
        var state = save.State;
        var moment = save.Moments[^1];
        if (!CanDevelop(book.Book,book.Scene(state.SceneId),state,episode:true) ||
            moment.Detour is { Visiting:true } or { Independent:true } or { Recollection:true } ||
            moment.Repair != null || moment.ReadThrough != null || moment.ReturnCut != null ||
            book.Metadata.ChoiceWindows?.ContainsKey(state.SceneId) == true ||
            moment.Location != book.Scene(state.SceneId).Location || save.EditionDigest != book.Digest) return null;
        var previous = moment.Detour?.Goal;
        if (previous == null) return ReadingWorld.InterruptedGoal(book.Book,state);
        return VerifiedGoal(book,state,previous);
    }

    private static ReadingWorld.Disruption? VerifiedGoal(PublishedBook book, Reading state, DetourGoal goal)
    {
        if (!CanDevelop(book.Book,book.Scene(state.SceneId),state,episode:true) ||
            goal is not { Version:1, Episode: >= 1 and <= MaximumEpisodes, Progress.Length: >= 8 and <= 240 } ||
            goal.Revision < 1 || goal.Revision > state.Turns.Count || goal.SceneId != state.SceneId ||
            book.Scene(state.SceneId).ViewpointId != goal.ActorId ||
            state.Turns[goal.Revision - 1] is not { ActionId: "reader-detour" } turn ||
            turn.Revision != goal.Revision || turn.FromSceneId != goal.SceneId || turn.SceneId != goal.SceneId ||
            !turn.Passage.Contains(goal.Progress,StringComparison.Ordinal) ||
            !PassageSafety.Allows(book.Book,book.Scene(goal.SceneId),state,goal.Progress)) return null;
        var current = ReadingWorld.InterruptedGoal(book.Book,state,goal.ActionId);
        return current?.Purpose == goal.Purpose ? current : null;
    }

    internal static DetourGoal? AdvanceGoal(PublishedBook book, SavedRun save, ReadingWorld.Disruption aim,
        ReaderDetour detour, string progress)
    {
        var scene = book.Scene(save.State.SceneId);
        var count = save.Moments[^1].Detour?.Goal?.Episode ?? 0;
        if (!CanDevelop(book.Book,scene,save.State,episode:true) ||
            count >= MaximumEpisodes || detour.Location != scene.Location || detour.Independent || detour.Recollection ||
            detour.Visiting || detour.Choices.Count != 1 || detour.Choices[0].Next != null ||
            progress.Length is < 8 or > 240 || progress.Any(char.IsControl) ||
            !detour.Passage.Contains(progress,StringComparison.Ordinal) ||
            save.Moments.TakeLast(2 * MaximumEpisodes).Any(m => m.Detour?.Goal?.Progress == progress) ||
            !PassageSafety.Allows(book.Book,scene,save.State,progress)) return null;
        return new(1,save.State.Revision + 1,scene.Id,scene.ViewpointId,aim.ActionId,aim.Purpose,progress,count + 1);
    }

    // Neither the provider nor a typed request can choose a destination.
    // Reuse only actions actually offered at the last complete encounter.
    private static ReadingWorld.Alternative? Alternative(PublishedBook book, SavedRun save, Reading state, DetourGoal? goal)
    {
        var scene = book.Scene(state.SceneId);
        if (!CanDevelop(book.Book,scene,state,episode:true) ||
            state.Branch != null || ReadingWorld.Position(state) >= 0 || state.Environment != null ||
            scene.Interventions.Count != 0 || scene.ReplyReturn != null || save.EditionDigest != book.Digest ||
            goal == null && !scene.Actions.Any(a => a.Method != null || a.To != null && a.Add.Count > 0 ||
                book.Book.AuthorPolicy?.RoutePurposes.ContainsKey(a.Id)==true)) return null;
        var pursuing = goal == null ? null : VerifiedGoal(book,state,goal);
        if (goal != null && pursuing == null) return null;
        foreach (var moment in save.Moments.TakeLast(32).Reverse())
        {
            if (moment.Detour is { Visiting:true, Independent:false } && moment.SceneId == scene.Id &&
                moment.ViewpointId == scene.ViewpointId) continue;
            if (moment.SceneId != scene.Id || moment.ViewpointId != scene.ViewpointId ||
                moment.Location != scene.Location || moment.ReadThrough != null || moment.ReturnCut != null ||
                moment.Detour is { Independent:true } or { Visiting:true } or { Recollection:true }) return null;
            if (moment.Detour != null) continue;
            if (moment.Menu is not { Count: > 0 and <= StoryEngine.MaximumSuggestions } menu ||
                moment.Repair != null || moment.SourceOffset != null && moment.Narration == null) return null;
            var offered = menu.DistinctBy(c => c.Id).ToDictionary(c => c.Id,c => c.Label,StringComparer.Ordinal);
            return ReadingWorld.Reconnection(book.Book,state,offered,
                id => book.Metadata.ChoiceWindows?.ContainsKey(id) == true,pursuing);
        }
        return null;
    }

    // This is the entire additional provider projection. No future title,
    // location, text, ID, unmet condition or projected effect may pass through.
    internal static object? InterruptedPurpose(PublishedBook book, SavedRun save) =>
        Alternative(book,save,save.State,save.Moments[^1].Detour?.Goal) is { } path ?
            new { path.Purpose, available = path.Label } : null;

    private static DetourReturn? OfferReturn(PublishedBook book, SavedRun save, Reading state, ReaderDetour detour)
    {
        if (save.Moments[^1].Detour == null || detour is { Independent:true } or { Recollection:true } or { Visiting:true } ||
            detour.Location != book.Scene(state.SceneId).Location || detour.Choices.Count > StoryEngine.MaximumSuggestions - 2 ||
            Alternative(book,save,state,detour.Goal) is not { } path ||
            path.ActionId is ReturnFromDetour or ContinueChapter or FollowDetour ||
            path.Label.ToLowerInvariant() is "return" or "go back" or "return to the story" ||
            detour.Choices.Index().Any(c => $"detour-{c.Index}" == path.ActionId ||
                StoryEngine.MatchText(c.Item.Label) == StoryEngine.MatchText(path.Label)) ||
            ReadingWorld.Available(book.Book,book.Scene(state.SceneId),state)
                .Any(a => a.Id == path.ActionId || StoryEngine.MatchText(a.Label) == StoryEngine.MatchText(path.Label)))
            return null;
        return new(1,state.Revision,state.SceneId,path.ActionId,path.Label);
    }

    internal static string? SelectReturn(PublishedBook book, SavedRun save, string? actionId, string? request)
    {
        var moment = save.Moments[^1];
        if (moment.Detour is not { ReturnAction: { } offer } detour ||
            !(request == null ? actionId == offer.ActionId : actionId == null &&
                string.Equals(request.Trim(),offer.Label,StringComparison.OrdinalIgnoreCase))) return null;
        if (moment.Menu?.Count(c => c.Id == offer.ActionId && c.Label == offer.Label) != 1 ||
            OfferReturn(book,save,save.State,detour) != offer)
            throw new InvalidOperationException("That route is no longer available.");
        return offer.ActionId;
    }
}
