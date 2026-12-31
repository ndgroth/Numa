using Numa.Core;

namespace Numa.Web.Services;

// The page is transient input, never a turn or part of a saved receipt.
public sealed record ChoicePage(int Start, int End)
{
    // Positions in the public list only. The client may narrow what was
    // displayed for an ordinal request, never authorize an action.
    public int? VisibleMask { get; init; }

    public static IReadOnlyDictionary<string, ChoiceWindow>? Project(PublishedBook book, SavedRun reading,
        IReadOnlyList<StoryAction>? available = null)
    {
        var current = reading.Moments[^1];
        if (current.Detour!=null) return null;
        var windows = book.Metadata.ChoiceWindows?.GetValueOrDefault(current.SceneId);
        if (windows == null || Locate(book, reading) is not { } position)
        {
            var moment = book.Book.FindScene(current.SceneId)?.Interior;
            bool interior = windows == null && (moment?.Attention != null || moment?.Adaptation != null);
            if (!interior && book.Book.Continuations == null) return null;
            var attention=(available ?? StoryEngine.Available(book.Book,reading.State))
                .Where(a=>a.ContinuationOf != null || interior && (a.AttentionPath!=null || a.Stance!=null)).ToArray();
            if (attention.Length==0) return null;
            var final=new ChoiceWindow(ChoiceWindow.WordCount(current.Text));
            return attention.ToDictionary(a=>a.Id,_=>final,StringComparer.Ordinal);
        }
        // A consequence can precede the opening. Rebase the authored numbers
        // after any previous local answer, including a linked role excerpt.
        var shift = ChoiceWindow.WordCount(current.Text.AsSpan(0, position.Start)) +
            ChoiceWindow.WordCount(position.Source.Passage.AsSpan(0, position.Anchor)) -
            ChoiceWindow.WordCount(position.Source.Passage.AsSpan(0, position.Offset));
        // These contacts are known at the end of the scene. The earlier
        // page must not reveal their names, offers or shared circumstances.
        var afterPassage = (available ?? StoryEngine.Available(book.Book,reading.State))
            .Where(a => a.ContinuationOf != null || a.IsConversation || a.FulfillsIntention != null ||
                a.AttentionPath!=null || a.Stance!=null).ToArray();
        if (shift == 0 && afterPassage.Length == 0) return windows;
        var projected = windows.ToDictionary(pair => pair.Key, pair =>
            new ChoiceWindow(Math.Max(1, pair.Value.FirstWord + shift), pair.Value.LastWord + shift), StringComparer.Ordinal);
        if (afterPassage.Length != 0)
        {
            var end = new ChoiceWindow(ChoiceWindow.WordCount(current.Text));
            foreach (var action in afterPassage) projected[action.Id] = end;
        }
        return projected;
    }

    private static (Scene Source, int Start, int Offset, int Anchor)? Locate(PublishedBook book, SavedRun reading)
    {
        var role = book.Scene(reading.State.SceneId);
        var parts = PassageLayout.Parts(book.Book, reading, reading.Moments.Count - 1);
        if (parts.ArrivalStart is not int start || parts.Opening.Passage != parts.Scene.Passage) return null;
        var anchor = parts.Scene.Id == role.Id ? 0 :
            role.SourceEntryOffset ?? parts.Scene.Passage.IndexOf(role.Passage, StringComparison.Ordinal);
        if (anchor < 0 || !parts.Scene.Passage.AsSpan(anchor).StartsWith(role.Passage, StringComparison.Ordinal))
            return null;
        return (parts.Scene, start, parts.OpeningOffset, anchor);
    }

    // Keep exactly the unread suffix of the displayed passage, never a later
    // section of a linked source chapter. The journal stores the words read.
    internal (int Through, int Offset, string Remainder)? Remainder(PublishedBook book, SavedRun reading)
    {
        var current = reading.Moments[^1];
        if (book.Metadata.ChoiceWindows?.ContainsKey(current.SceneId) != true ||
            Locate(book, reading) is not { } position || position.Source.Interventions.Count != 0) return null;
        var text = current.Text;
        var word = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i]) || i != 0 && !char.IsWhiteSpace(text[i - 1])) continue;
            if (word++ < End) continue;
            var start = Math.Max(i, position.Start);
            var offset = position.Offset + start - position.Start;
            if (offset >= position.Source.Passage.Length ||
                !position.Source.Passage.AsSpan(offset).StartsWith(text.AsSpan(start), StringComparison.Ordinal))
                return null;
            return (text.AsSpan(0, start).TrimEnd().Length, offset, text[start..]);
        }
        return null;
    }

    internal IReadOnlyList<StoryAction> Available(PublishedBook book, SavedRun reading,
        IReadOnlyList<StoryAction> pool, string? actionId, string? request)
    {
        if (Project(book, reading, pool) is not { } windows) return pool;
        bool Allowed(string id) => !windows.TryGetValue(id, out var window) || window.Overlaps(Start, End);
        if (Start < 0 || End <= Start || End > ChoiceWindow.WordCount(reading.Moments[^1].Text) ||
            actionId != null && !Allowed(actionId) ||
            request != null && StoryEngine.MatchAction(pool, request) is { } named && !Allowed(named))
            throw new InvalidOperationException("That choice is unavailable on this page.");
        return pool.Where(a => Allowed(a.Id)).ToArray();
    }
}
