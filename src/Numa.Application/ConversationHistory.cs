namespace Numa.Web.Services;

public sealed record SpokenExcerpt(RecordedVisit Visit, int Block, string Speaker, string Words);

// One notebook session, tied to a single viewpoint and browser position.
// Decode earlier passages only on demand. Never read unfiltered HistoryCard.Text.
public sealed class ConversationHistory
{
    private readonly ReadingView view;
    private readonly int segment, seenThrough;
    private readonly IReadOnlyList<RecordedVisit> visits;
    private readonly List<SpokenExcerpt> lines = [];
    private readonly SortedSet<string> speakers = new(StringComparer.Ordinal);
    private int cursor;
    public bool HasOlder => cursor > 0;
    public IReadOnlyCollection<string> Speakers => speakers;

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
            var blocks = ReadingPaths.SeenPassage(view, visit.Turn, segment, seenThrough);
            foreach (var (index, block) in blocks.Index())
            {
                if (block.IsCorrespondence || string.IsNullOrWhiteSpace(block.Speaker) ||
                    string.IsNullOrWhiteSpace(block.Text)) continue;
                // A compact speech tag may share the display block with the line.
                var words = block.VoicedLength > 0 && block.VoicedLength < block.Text.Length
                    ? block.Text[..block.VoicedLength] : block.Text;
                lines.Add(new(visit, index, block.Speaker, words));
                speakers.Add(block.Speaker);
            }
        }
    }

    public IEnumerable<SpokenExcerpt> Search(string query, string speaker)
    {
        var term = query.Trim();
        return lines.Where(line => (speaker.Length == 0 || line.Speaker == speaker) &&
            (term.Length == 0 || line.Words.Contains(term, StringComparison.OrdinalIgnoreCase) ||
             line.Speaker.Contains(term, StringComparison.OrdinalIgnoreCase)));
    }

    public IReadOnlyList<PassageBlock> Context(SpokenExcerpt line)
    {
        if (!lines.Contains(line)) return [];
        var blocks = ReadingPaths.SeenPassage(view, line.Visit.Turn, segment, seenThrough);
        return blocks.Skip(Math.Max(0, line.Block - 2)).Take(Math.Min(2, line.Block) + 3).ToArray();
    }
}
