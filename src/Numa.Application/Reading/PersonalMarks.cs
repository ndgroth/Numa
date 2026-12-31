namespace Numa.Web.Services;

public enum PersonalMarkKind { Highlight, Bookmark, Note, Character, Object, Location, Theory }
public sealed record PersonalMark(Guid Id, int Turn, int Start, int End, PersonalMarkKind Kind, string Subject, string Body);
public sealed record HighlightRange(int Start, int End);
public sealed record ReadingExcerpt(int Turn, int Start, int End, string Text)
{
    internal bool BeforeArrival { get; init; }
}

// Anchor personal marks to immutable display words, never to an entire source
// paragraph, an undisclosed transition or the page number on a particular screen.
public static class AnnotationText
{
    public static IEnumerable<ReadingExcerpt> Read(ReadingView view, int turn, int segment, int seenThrough,
        int start = 0, int end = int.MaxValue)
    {
        if (turn < 0 || turn >= view.History.Count || start < 0 || end <= start) yield break;
        if (turn == view.History.Count - 1)
        {
            if (view.Personas.Count != 0 || segment < 0 || segment >= Math.Max(1, view.SourceSegments.Count)) yield break;
            end = Math.Min(end, seenThrough);
        }
        var blocks = ReadingPaths.VisiblePassage(view, turn, segment);
        var beforeArrival = blocks.Any(b => b.BeginsArrival);
        foreach (var block in blocks)
        {
            if (block.WordStart >= end) yield break;
            if (block.BeginsArrival) beforeArrival = false;
            if (WordRange(block.Text, block.WordStart, start, end, out var after) is { } range)
                yield return new(turn, Math.Max(start, block.WordStart), after, block.Text[range])
                    { BeforeArrival = beforeArrival };
        }
    }

    // Use the same word boundaries for a saved quote and its in-context highlight.
    // Only the already clipped text can be returned to the preview.
    public static Range? Selection(ReadingExcerpt paragraph, int first, int end) =>
        first >= end || first >= paragraph.End || end <= paragraph.Start ? null :
            WordRange(paragraph.Text, paragraph.Start, first, Math.Min(end, paragraph.End), out _);

    private static Range? WordRange(string text, int word, int first, int end, out int after)
    {
        int from = -1, to = -1;
        bool inWord = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i])) { inWord = false; continue; }
            if (!inWord)
            {
                if (word == end) break;
                if (from < 0 && word >= first) from = i;
                inWord = true;
                word++;
            }
            to = i + 1;
        }
        after = word;
        return from < 0 ? null : from..to;
    }

    public static string Quote(ReadingView view, PersonalMark mark, int segment, int seenThrough) =>
        string.Join("\n\n", Read(view, mark.Turn, segment, seenThrough, mark.Start, mark.End).Select(b => b.Text));

    public static IEnumerable<ReadingExcerpt> Search(ReadingView view, int segment, int seenThrough,
        string query, int latestTurn, int count)
    {
        var term = PassageSearch.Fold(query.Trim(), out _);
        if (term.Length == 0) yield break;
        for (var turn = Math.Min(latestTurn, view.History.Count - 1); turn >= 0 && count-- > 0; turn--)
            foreach (var paragraph in Read(view, turn, segment, seenThrough))
                if (PassageSearch.Fold(paragraph.Text, out _).Contains(term, StringComparison.OrdinalIgnoreCase))
                    yield return paragraph;
    }
}

public interface IPersonalMarkStore
{
    Task<IReadOnlyList<PersonalMark>> PersonalMarksAsync(string owner, Guid reading, int offset,
        PersonalMarkKind? kind, string query, CancellationToken token);
    Task<IReadOnlyList<HighlightRange>> HighlightsAsync(string owner, Guid reading, int turn, CancellationToken token);
    Task SaveMarkAsync(string owner, Guid reading, int revision, PersonalMark mark, CancellationToken token);
    Task DeleteMarkAsync(string owner, Guid reading, Guid mark, CancellationToken token);
    Task NamePathAsync(string owner, Guid reading, string name, CancellationToken token);
}

public sealed partial class ReaderLibrary
{
    public const int MarksPerPage = 16;
    private IPersonalMarkStore PrivateStore => store as IPersonalMarkStore ??
        throw new InvalidOperationException("Private reading notes are unavailable.");

    public async Task<IReadOnlyList<PersonalMark>> PersonalMarksAsync(Guid reading, int offset, PersonalMarkKind? kind,
        string query, CancellationToken token) =>
        await PrivateStore.PersonalMarksAsync(await OwnerAsync(), reading, Math.Max(0, offset), kind, query.Trim(), token);

    public async Task<IReadOnlyList<HighlightRange>> HighlightsAsync(Guid reading, int turn, CancellationToken token) =>
        await PrivateStore.HighlightsAsync(await OwnerAsync(), reading, turn, token);

    public async Task SaveMarkAsync(ReadingView view, PersonalMark mark, int segment, int seenThrough, CancellationToken token)
    {
        mark = mark with { Subject = mark.Subject.Trim(), Body = mark.Body.Trim() };
        if (mark.Id == Guid.Empty || !Enum.IsDefined(mark.Kind) || mark.Subject.Length > 160 || mark.Body.Length > 2000 ||
            mark.Body.Contains('\0') || mark.Subject.Any(char.IsControl) ||
            mark.Kind is PersonalMarkKind.Character or PersonalMarkKind.Object or PersonalMarkKind.Location && mark.Subject.Length == 0 ||
            mark.Kind is not (PersonalMarkKind.Highlight or PersonalMarkKind.Bookmark) && mark.Body.Length == 0)
            throw new ArgumentException("Enter a note and a valid subject.");
        var visible = AnnotationText.Read(view, mark.Turn, segment, seenThrough, mark.Start, mark.End).ToArray();
        if (visible.Length == 0 || visible[0].Start != mark.Start || visible[^1].End != mark.End)
            throw new InvalidOperationException("Return to the passage before saving this note.");
        if (mark.Kind==PersonalMarkKind.Theory && store is IPersonalTheoryStore theories)
            await SaveTheoryNoteAsync(theories,view,mark,segment,seenThrough,token);
        else await PrivateStore.SaveMarkAsync(await OwnerAsync(), view.Id, view.Revision, mark, token);
    }

    public async Task DeleteMarkAsync(Guid reading, Guid mark, CancellationToken token) =>
        await PrivateStore.DeleteMarkAsync(await OwnerAsync(), reading, mark, token);

    public async Task NamePathAsync(Guid reading, string name, CancellationToken token)
    {
        name = name.Trim();
        if (name.Length > 80 || name.Any(char.IsControl)) throw new ArgumentException("Use up to 80 characters on one line.");
        await PrivateStore.NamePathAsync(await OwnerAsync(), reading, name, token);
    }
}
