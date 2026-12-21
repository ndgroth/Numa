using System.Globalization;

namespace Numa.Web.Services;

public sealed record PassageSource(int Chapter, string? Viewpoint);
public sealed record PassageMatch(int Turn, PassageSource Source, int Start, int End,
    string Before, string Words, string After, int Character);

// Keep only labels for the visited turns. Decode the displayed words lazily,
// after narrowing the search to one batch of the reader's chosen visits.
public sealed class PassageSearch
{
    private readonly ReadingView view;
    private readonly int segment, seenThrough;
    private readonly PassageSource[] sources;
    public IReadOnlyList<int> Chapters { get; }
    public IReadOnlyList<string> Viewpoints { get; }

    public PassageSearch(ReadingView view, int segment, int seenThrough, bool arrived)
    {
        this.view = view;
        this.segment = segment;
        this.seenThrough = seenThrough;
        var current = view.History.Count - 1;
        sources = new PassageSource[view.Personas.Count == 0 ? view.History.Count : 0];
        var scenes = new Dictionary<string, PassageSource>(StringComparer.Ordinal);
        var moments = view.Snapshot?.Save.Moments;
        for (var turn = 0; turn < sources.Length; turn++)
        {
            // A journal card labels the decision's origin. The next decision
            // starts at this turn's destination, including after a role switch.
            if (turn == current)
            {
                // Paging back changes the current page, not the last word already read.
                var seenArrival = arrived || turn == 0 ||
                    (uint)segment < (uint)Math.Max(1, view.SourceSegments.Count) &&
                    ReadingPaths.VisiblePassage(view, turn, segment).Any(b => b.BeginsArrival && b.WordStart < seenThrough);
                sources[turn] = seenArrival ? new(view.Chapter, view.ViewpointName) : sources[turn - 1];
                break;
            }
            var scene = moments?[turn].SceneId;
            if (scene == null || !scenes.TryGetValue(scene, out var source))
            {
                var card = view.History[turn + 1];
                source = new(card.Chapter, card.Viewpoint);
                if (scene != null) scenes.Add(scene, source);
            }
            sources[turn] = source;
        }
        Chapters = sources.Select(s => s.Chapter).Where(c => c > 0).Distinct().Order().ToArray();
        Viewpoints = sources.Select(s => s.Viewpoint).OfType<string>().Where(n => n.Length > 0)
            .Distinct().Order(StringComparer.Ordinal).ToArray();
    }

    public PassageSource Source(ReadingExcerpt excerpt) =>
        sources[excerpt.BeforeArrival && excerpt.Turn > 0 ? excerpt.Turn - 1 : excerpt.Turn];

    public (PassageSource? Source, string Quote, bool Complete) Describe(PersonalMark mark)
    {
        if ((uint)mark.Turn >= (uint)sources.Length) return (null, "", false);
        var excerpts = AnnotationText.Read(view, mark.Turn, segment, seenThrough, mark.Start, mark.End).ToArray();
        if (excerpts.Length == 0) return (null, "", false);
        return (Source(excerpts[0]), string.Join("\n\n", excerpts.Select(e => e.Text)),
            excerpts[0].Start == mark.Start && excerpts[^1].End == mark.End);
    }

    public IEnumerable<int> Turns(int chapter, string viewpoint, bool bookmarksOnly = false, bool readingOrder = false)
    {
        // The journal keeps bookmarks in turn order. Walk the chosen index
        // directly, so a sparse bookmark filter never decodes other visits.
        var count = bookmarksOnly ? view.Bookmarks.Count : sources.Length;
        for (int i = 0; i < count; i++)
        {
            var index = readingOrder ? i : count - 1 - i;
            var turn = bookmarksOnly ? view.Bookmarks[index].Index : index;
            if ((uint)turn >= (uint)sources.Length) continue;
            var destination = sources[turn];
            // A turn may contain an outcome in the preceding chapter and
            // an arrival in the next. Check the actual split again per block.
            if (Includes(destination, chapter, viewpoint) ||
                turn > 0 && sources[turn - 1].Viewpoint == destination.Viewpoint &&
                Includes(sources[turn - 1], chapter, viewpoint)) yield return turn;
        }
    }

    private static bool Includes(PassageSource source, int chapter, string viewpoint) =>
        (chapter == 0 || source.Chapter == chapter) && (viewpoint.Length == 0 || source.Viewpoint == viewpoint);

    public IEnumerable<PassageMatch> Find(string query, int chapter, string viewpoint, int skip, int count,
        bool bookmarksOnly = false, bool readingOrder = false, bool wholeWords = false)
    {
        var term = Fold(query.Trim(), out _);
        if (term.Length == 0) yield break;
        foreach (var turn in Turns(chapter, viewpoint, bookmarksOnly, readingOrder).Skip(skip).Take(count))
        foreach (var paragraph in AnnotationText.Read(view, turn, segment, seenThrough))
        {
            var source = Source(paragraph);
            if (!Includes(source, chapter, viewpoint)) continue;
            var original = paragraph.Text;
            int position = 0, word = paragraph.Start - 1;
            foreach (var (first, end) in Matches(original, term, wholeWords))
            {
                var startWord = 0;
                // Advance once, even when a paragraph contains many hits.
                for (; position < end; position++)
                {
                    if (!char.IsWhiteSpace(original[position]) &&
                        (position == 0 || char.IsWhiteSpace(original[position - 1]))) word++;
                    if (position == first) startWord = word;
                }
                var left = Math.Max(0, first - 72);
                var right = Math.Min(original.Length, end + 72);
                if (left > 0 && char.IsLowSurrogate(original[left])) left--;
                if (right < original.Length && char.IsLowSurrogate(original[right])) right++;
                yield return new(turn, source, startWord, word + 1,
                    (left > 0 ? "…" : "") + original[left..first], original[first..end],
                    original[end..right] + (right < original.Length ? "…" : ""), first);
            }
        }
    }

    // Half-open ranges in the original text, suitable for rendering with
    // escaped Razor text even when the query uses different punctuation.
    public static IEnumerable<(int Start, int End)> MatchSpans(string text, string query) =>
        Matches(text, Fold(query.Trim(), out _));

    // Display labels are searched by a reader who may not have the same
    // accents or typographic punctuation on their keyboard.
    public static bool ContainsLabel(string text, string query) =>
        ContainsFoldedLabel(Fold(text, out _), Fold(query.Trim(), out _));

    internal static bool ContainsFoldedLabel(string text, string term) =>
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, term,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private static IEnumerable<(int Start, int End)> Matches(string text, string term, bool wholeWords = false)
    {
        if (term.Length == 0) yield break;
        var folded = Fold(text, out var offsets);
        var next = 0;
        while (true)
        {
            var i = folded.IndexOf(term, next, StringComparison.OrdinalIgnoreCase);
            if (i < 0) yield break;
            var end = i + term.Length;
            if (wholeWords && (InsideWord(folded, i) || InsideWord(folded, end)))
            {
                // A rejected prefix can overlap a valid phrase later in the same line.
                next = i + 1;
                continue;
            }
            next = end;
            var last = end - 1;
            yield return (offsets?[i] ?? i, (offsets?[last] ?? last) + 1);
        }
    }

    // Apostrophes join letters within a word but can also enclose a quotation.
    // Search boundaries are independent of whitespace-based annotation offsets.
    private static bool InsideWord(string text, int at)
    {
        if (at == 0 || at == text.Length) return false;
        if (char.IsSurrogatePair(text, at - 1)) return true;
        var left = WordCharacter(text, at - 1);
        var right = WordCharacter(text, at);
        return left && right ||
            left && text[at] == '\'' && at + 1 < text.Length && WordCharacter(text, at + 1) ||
            right && text[at - 1] == '\'' && at > 1 && WordCharacter(text, at - 2);
    }

    private static bool WordCharacter(string text, int index)
    {
        if (index > 0 && char.IsSurrogatePair(text, index - 1)) index--;
        return char.IsLetterOrDigit(text, index) || CharUnicodeInfo.GetUnicodeCategory(text, index) is
            UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or
            UnicodeCategory.ConnectorPunctuation or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber;
    }

    // Typographic equivalents compare alike. A run of whitespace needs an
    // offset map so that highlighting and jumps still use the original text.
    internal static string Fold(string value, out int[]? offsets)
    {
        offsets = null;
        char[]? buffer = null;
        var length = 0;
        for (int i = 0; i < value.Length; i++)
        {
            var c = value[i] switch
            {
                '‘' or '’' => '\'',
                '“' or '”' => '"',
                '‐' or '‑' or '–' or '—' => '-',
                var ch when char.IsWhiteSpace(ch) => ' ',
                var ch => ch
            };
            if (c == ' ' && i > 0 && char.IsWhiteSpace(value[i - 1]))
            {
                buffer ??= value.ToCharArray();
                if (offsets == null)
                {
                    offsets = new int[value.Length];
                    for (int j = 0; j < length; j++) offsets[j] = j;
                }
                continue;
            }
            if (c != value[i]) buffer ??= value.ToCharArray();
            if (buffer != null) buffer[length] = c;
            if (offsets != null) offsets[length] = i;
            length++;
        }
        return buffer == null ? value : new string(buffer, 0, length);
    }
}

public sealed class PassagePreview
{
    private const int Size = 4;
    private readonly ReadingExcerpt[] paragraphs;
    private readonly int origin;
    private int offset;
    // Keep every page aligned with the match, even when the opening page
    // contains fewer than four paragraphs. Back and forward are then inverses.
    private int PageSize => Math.Min(
        offset == 0 && origin % Size != 0 ? origin % Size : Size, paragraphs.Length - offset);
    public IReadOnlyList<ReadingExcerpt> Page => new ArraySegment<ReadingExcerpt>(paragraphs, offset, PageSize);
    public bool HasPrevious => offset > 0;
    public bool HasNext => offset + PageSize < paragraphs.Length;
    public bool AtMatch => offset == origin;

    public PassagePreview(ReadingView view, int turn, int segment, int seenThrough, int start)
    {
        paragraphs = AnnotationText.Read(view, turn, segment, seenThrough).ToArray();
        var index = Array.FindIndex(paragraphs, p => p.Start <= start && p.End > start);
        if (index < 0) paragraphs = [];
        offset = origin = Math.Max(0, index - 1);
    }

    public void Previous() => offset = Math.Max(0, offset - Size);
    public void Next() { if (HasNext) offset += PageSize; }
    public void ReturnToMatch() => offset = origin;
}
