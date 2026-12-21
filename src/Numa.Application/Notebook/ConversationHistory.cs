namespace Numa.Web.Services;

// A response can appear before the arrival in the same recorded turn.
// Only the arrival boundary may be read beyond the last visible paragraph.
internal readonly record struct VisitDialogue(IReadOnlyList<PassageBlock> Blocks, int Arrival)
{
    internal static VisitDialogue Read(ReadingView view, int turn, int segment, int seenThrough)
    {
        var blocks = ReadingPaths.SeenPassage(view, turn, segment, seenThrough);
        if (blocks.Count == 0) return new(blocks, 0);
        var passage = turn == view.History.Count - 1
            ? ReadingPaths.VisiblePassage(view, turn, segment) : blocks;
        for (int i = 0; i < passage.Count; i++)
            if (passage[i].BeginsArrival) return new(blocks, i);
        return new(blocks, 0);
    }

    internal static string? Speaker(PassageBlock block) => !block.IsCorrespondence &&
        !string.IsNullOrWhiteSpace(block.Speaker) && !string.IsNullOrWhiteSpace(block.Text) ? block.Speaker : null;

    internal const int NearbyBlocks = 3;
    internal static bool BreaksExchange(PassageBlock block) => block.BeginsArrival || block.IsCorrespondence;
    internal static bool Question(string words) => words.AsSpan().ContainsAny('?', '？', '؟');

    // A compact speech tag may share the display block with the line.
    internal static string Words(PassageBlock block) =>
        block.VoicedLength > 0 && block.VoicedLength < block.Text.Length
            ? block.Text[..block.VoicedLength] : block.Text;
}

public sealed record SpokenExcerpt(RecordedVisit Visit, int Block, string Speaker, string Words)
{
    // A reply before arrival belongs to the previous place, but its passage
    // and artwork remain attached to the turn that recorded it.
    public RecordedVisit Source { get; init; } = Visit;
    public bool HasQuestion => VisitDialogue.Question(Words);
    internal int Index { get; init; }
    internal string FoldedWords { get; } = PassageSearch.Fold(Words, out _);
    internal string FoldedSpeaker { get; } = PassageSearch.Fold(Speaker, out _);
}

public sealed record ExchangeFilter(bool QuestionsOnly = false, bool? SpeakerChanges = null,
    string NextSpeaker = "", string NextWords = "");

// One notebook session, tied to a single viewpoint and browser position.
// Decode earlier passages only on demand. Never read unfiltered HistoryCard.Text.
public sealed class ConversationHistory
{
    private readonly ReadingView view;
    private readonly int segment, seenThrough;
    private readonly IReadOnlyList<RecordedVisit> visits;
    private readonly List<SpokenExcerpt> lines = [];
    private readonly SortedSet<string> speakers = new(StringComparer.Ordinal);
    private readonly SortedSet<string> locations = new(StringComparer.Ordinal);
    private readonly SortedSet<int> chapters = [];
    private readonly Dictionary<int, (IReadOnlyList<PassageBlock> Blocks, int First)> passages = [];
    private int cursor;
    public bool HasOlder => cursor > 0;
    public IReadOnlyCollection<string> Speakers => speakers;
    public IReadOnlyCollection<string> Locations => locations;
    public IReadOnlyCollection<int> Chapters => chapters;

    public ConversationHistory(ReadingView view, int segment, int seenThrough)
    {
        this.view = view;
        this.segment = segment;
        this.seenThrough = seenThrough;
        visits = view.Personas.Count == 0 ? view.Notes?.Value.Visits ?? [] : [];
        cursor = visits.Count;
        LoadOlder();
    }

    public void LoadOlder()
    {
        var stop = Math.Max(0, cursor - 12);
        while (cursor > stop)
        {
            var visit = visits[--cursor];
            var (blocks, arrival) = VisitDialogue.Read(view, visit.Turn, segment, seenThrough);
            if (blocks.Count == 0) continue;
            var prior = cursor > 0 && visits[cursor - 1].Turn == visit.Turn - 1 ? visits[cursor - 1] : null;

            // Newest first even within one long scene. Appending another
            // batch leaves every existing line's position unchanged.
            for (int index = blocks.Count - 1; index >= 0; index--)
            {
                var block = blocks[index];
                if (VisitDialogue.Speaker(block) is not { } speaker) continue;
                var source = index < arrival ? prior : visit;
                if (source == null) continue;
                lines.Add(new(visit, index, speaker, VisitDialogue.Words(block)) { Source = source, Index = lines.Count });
                speakers.Add(speaker);
                if (source.Chapter > 0) chapters.Add(source.Chapter);
                if (!string.IsNullOrWhiteSpace(source.Location)) locations.Add(source.Location);
                passages.TryAdd(visit.Turn, (blocks, prior == null ? arrival : 0));
            }
        }
    }

    public IEnumerable<SpokenExcerpt> Search(string query, string speaker, int chapter = 0, string location = "",
        ExchangeFilter? exchange = null)
    {
        var term = PassageSearch.Fold(query.Trim(), out _);
        var matches = lines.Where(line => (speaker.Length == 0 || line.Speaker == speaker) &&
            (chapter == 0 || line.Source.Chapter == chapter) &&
            (location.Length == 0 || line.Source.Location == location) &&
            (term.Length == 0 || line.FoldedWords.Contains(term, StringComparison.OrdinalIgnoreCase) ||
             line.FoldedSpeaker.Contains(term, StringComparison.OrdinalIgnoreCase)));
        if (exchange == null) return matches;
        if (exchange.QuestionsOnly) matches = matches.Where(line => line.HasQuestion);
        var words = PassageSearch.Fold(exchange.NextWords.Trim(), out _);
        if (!exchange.SpeakerChanges.HasValue && words.Length == 0 && exchange.NextSpeaker.Length == 0) return matches;
        return matches.Where(line =>
        {
            var next = NextSpeaker(line);
            if (exchange.SpeakerChanges is bool changes && changes != (next != null)) return false;
            return (exchange.NextSpeaker.Length == 0 || next?.Speaker == exchange.NextSpeaker) &&
                (words.Length == 0 || next?.FoldedWords.Contains(words, StringComparison.OrdinalIgnoreCase) == true);
        });
    }

    private bool Includes(SpokenExcerpt line) => ReferenceEquals(lines.ElementAtOrDefault(line.Index), line);
    public SpokenExcerpt? Previous(SpokenExcerpt line) => Includes(line) ? lines.ElementAtOrDefault(line.Index + 1) : null;
    public SpokenExcerpt? Next(SpokenExcerpt line) => Includes(line) ? lines.ElementAtOrDefault(line.Index - 1) : null;

    // Proximity identifies who spoke next, without guessing who answered whom.
    // Adjacent results in the index can be separated by chapters or letters.
    public SpokenExcerpt? NextSpeaker(SpokenExcerpt line)
    {
        if (!Includes(line)) return null;
        var blocks = passages[line.Visit.Turn].Blocks;
        var index = line.Index;
        for (int i = line.Block + 1; i < blocks.Count && i <= line.Block + VisitDialogue.NearbyBlocks; i++)
        {
            var block = blocks[i];
            if (VisitDialogue.BreaksExchange(block)) break;
            if (VisitDialogue.Speaker(block) == null) continue;
            if (--index < 0 || lines[index].Visit.Turn != line.Visit.Turn || lines[index].Block != i) break;
            if (lines[index].Speaker != line.Speaker) return lines[index];
        }
        return null;
    }

    public IReadOnlyList<PassageBlock> Context(SpokenExcerpt line)
    {
        if (!Includes(line)) return [];
        var (blocks, first) = passages[line.Visit.Turn];
        var start = Math.Max(first, line.Block - 2);
        return blocks.Skip(start).Take(line.Block - start + 3).ToArray();
    }
}
