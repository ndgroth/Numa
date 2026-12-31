using Numa.Core;

namespace Numa.Web.Services;

internal static class ReaderConnections
{
    private const string Prefix = "connect:";

    internal static bool Request(string text) => text.StartsWith(Prefix,StringComparison.OrdinalIgnoreCase);

    internal static async Task<(StoryAction Action,Reading State)> CompareAsync(PublishedBook book,SavedRun save,
        IReadOnlyList<StoryAction> available,string request,Func<StoryWriter?> writerForRequest)
    {
        var state = save.State;
        var scene = book.Scene(state.SceneId).At(state);
        var cue = request[Prefix.Length..].Trim();
        if (ReaderIntentions.CueError(cue) != null || ReaderPlans.CompletePassage(book,save) is not { } passage)
            throw new InvalidOperationException("Choose a saved phrase from a complete character passage in Free mode.");

        // Exhaust the ordinary local choices before requesting a review.
        var existing = ReaderIntentions.Visible(book.Book,scene,state,available).FirstOrDefault(c => c.Cue == cue);
        if (existing?.ReadyAction is { } id && available.FirstOrDefault(a => a.Id == id) is { } local)
            return (local,StoryEngine.Apply(book.Book,state,id));

        var candidates = ReadingConnections.Candidates(book.Book,scene,state,passage,available,cue);
        if (candidates.Count != 1)
            throw new InvalidOperationException("Choose one saved phrase from an earlier scene on this character’s route.");
        if (writerForRequest() is not { Enabled:true } writer)
            throw new InvalidOperationException("Enable Live AI to check for a connection expressed in other words.");
        if (await writer.ReviewConnectionAsync(passage,candidates) is not { } match ||
            ReadingConnections.Compare(book.Book,state,match) is not { } comparison)
            throw new InvalidOperationException("The passages did not support a clear connection. The phrase is still saved.");
        return comparison;
    }

    // One opt-in discovery opportunity per arrival. A connection review
    // uses this opportunity instead of adding a second discovery request.
    internal static async Task<SavedRun> DiscoverAsync(PublishedBook book,SavedRun save,Func<StoryWriter?> writerForRequest,
        Action? deferMemoryReview = null)
    {
        var state = save.State;
        var moment = save.Moments[^1];
        var scene = book.Scene(state.SceneId).At(state);
        var discover = save.Generation?.DiscoverActions == true;
        // Only action discovery needs to choose between a menu change and
        // a memory before saving. Otherwise retrieve candidates in the worker.
        if (!discover && deferMemoryReview!=null)
        {
            if (moment.Connections==null && LiteraryArrival.CanReview(book,save,scene)) deferMemoryReview();
            return save;
        }
        if (discover && moment.Menu is { Count: < StoryEngine.MaximumSuggestions } menu &&
            state.Directives.Exists(d => d.Intention != null && d.ActorId == scene.ViewpointId) &&
            ReaderPlans.CompletePassage(book,save) is { Length: <= MemoryMatch.PassageLimit } passage)
        {
            var pool = StoryEngine.Available(book.Book,state);
            if (pool.Any(a => a.FulfillsIntention != null)) return save;
            var candidates = ReadingConnections.Candidates(book.Book,scene,state,passage,pool);
            if (candidates.Count != 0)
            {
                if (writerForRequest() is not { Enabled:true } writer ||
                    await writer.ReviewConnectionAsync(passage,candidates) is not { } match ||
                    ReadingConnections.Propose(book.Book,state,match) is not { } result ||
                    menu.Any(c => c.Id == result.Action.Id || c.Label == result.Action.Label)) return save;
                var updated = moment with { Menu = [..menu,ChoiceCard.From(result.Action)] };
                return save with { State = result.State, Moments = [..save.Moments.SkipLast(1),updated] };
            }
        }
        if (save.Generation?.ReviewMemories == true && moment.Connections == null &&
            LiteraryArrival.ForReview(book,save,scene) is { Count: > 0 } candidatesForReview)
        {
            if (deferMemoryReview != null)
            {
                deferMemoryReview();
                return save;
            }
            return writerForRequest() is { Enabled:true } reviewer
                ? await LiteraryArrival.ReviewAsync(book,save,scene,reviewer,candidatesForReview) : save;
        }
        return discover && StoryWriter.CanDiscover(book,save) && writerForRequest() is { Enabled:true } discovery
            ? await discovery.DiscoverArrivalAsync(book,save) : save;
    }
}
