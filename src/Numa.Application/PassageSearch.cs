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
                sources[turn] = !arrived && turn > 0 ? sources[turn - 1] : new(view.Chapter, view.ViewpointName);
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

    public IEnumerable<int> Turns(int chapter, string viewpoint)
    {
        for (int turn = sources.Length - 1; turn >= 0; turn--)
        {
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

    public IEnumerable<PassageMatch> Find(string query, int chapter, string viewpoint, int skip, int count)
    {
        var term = Fold(query.Trim(), out _);
        if (term.Length == 0) yield break;
        foreach (var turn in Turns(chapter, viewpoint).Skip(skip).Take(count))
        foreach (var paragraph in AnnotationText.Read(view, turn, segment, seenThrough))
        {
            var source = Source(paragraph);
            if (!Includes(source, chapter, viewpoint)) continue;
            var original = paragraph.Text;
            var folded = Fold(original, out var offsets);
            int position = 0, word = paragraph.Start - 1;
            for (int i = folded.IndexOf(term, StringComparison.OrdinalIgnoreCase); i >= 0;
                 i = folded.IndexOf(term, i + term.Length, StringComparison.OrdinalIgnoreCase))
            {
                var first = offsets?[i] ?? i;
                var end = (offsets?[i + term.Length - 1] ?? (i + term.Length - 1)) + 1;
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
