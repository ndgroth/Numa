namespace Numa.Web.Services;

public enum PathSearch { FirstDifference, EarlierDifference, LaterDifference, MatchChapter }

public sealed record PathDecision(int Turn, string Title, int Chapter, string? Viewpoint, int Minute,
    int? ElapsedMinutes, int? EarlierChoiceTurn);

// One comparison belongs to two already authorized snapshots. Only the active
// reading has a browser position, so the other path's latest prose stays closed.
public sealed class PathComparison
{
    private const int Window = 24;
    private readonly ReadingView current, other;
    private readonly int? split;
    private int resume;
    public int Turn { get; private set; }
    public int OtherTurn { get; private set; }
    public int LastTurn => Math.Max(current.History.Count, other.History.Count) - 1;
    public int FirstTurn => (split ?? -1) + 1;
    public PathDecision? Current { get; private set; }
    public PathDecision? Other { get; private set; }
    public PathSearch? Pending { get; private set; }
    public string? Status { get; private set; }

    public PathComparison(ReadingView current, ReadingView other, int? sharedTurn)
    {
        if (current.Id == other.Id || current.BookId != other.BookId ||
            current.Snapshot?.Save.EditionDigest != other.Snapshot?.Save.EditionDigest ||
            current.History.Count == 0 || other.History.Count == 0)
            throw new InvalidOperationException("Choose two saved readings of the same edition.");
        this.current = current;
        this.other = other;
        split = sharedTurn is >= 0 && sharedTurn < Math.Min(current.History.Count, other.History.Count)
            ? sharedTurn : null;
        Select(FirstTurn);
    }

    public void Select(int index)
    {
        Turn = OtherTurn = Math.Clamp(index, 0, LastTurn);
        Current = Decision(current, Turn);
        Other = Decision(other, OtherTurn);
        Status = null;
        Pending = null;
    }

    private PathDecision? Decision(ReadingView view, int index)
    {
        if ((uint)index >= (uint)view.History.Count) return null;
        var card = view.History[index];
        int? elapsed = split is int cut && index >= cut && card.Minute >= view.History[cut].Minute
            ? card.Minute - view.History[cut].Minute : null;
        int? cause = card.EarlierChoiceTurn is int earlier && earlier > 0 && earlier < index ? earlier : null;
        return new(index, card.Title, card.Chapter, card.Viewpoint, card.Minute, elapsed, cause);
    }

    public PathDecision? Cause(bool active)
    {
        var decision = active ? Current : Other;
        return decision?.EarlierChoiceTurn is int index ? Decision(active ? current : other, index) : null;
    }

    public IReadOnlyList<PassageBlock> Passage(bool active, int segment, int seenThrough, bool cause = false)
    {
        var decision = cause ? Cause(active) : active ? Current : Other;
        var view = active ? current : other;
        if (decision == null || view.Personas.Count > 0 ||
            decision.Turn == view.History.Count - 1 && (!active || seenThrough <= 0)) return [];
        return ReadingPaths.SeenPassage(view, decision.Turn, active ? segment : 0, active ? seenThrough : 0);
    }

    public void Find(PathSearch search)
    {
        Pending = null;
        if (search == PathSearch.MatchChapter && Current is not { Chapter: > 0, Viewpoint.Length: > 0 })
        {
            Status = "This decision has no recorded chapter and viewpoint to match.";
            return;
        }
        Scan(search, search switch
        {
            PathSearch.EarlierDifference => Turn - 1,
            PathSearch.LaterDifference => Math.Max(FirstTurn, Turn + 1),
            PathSearch.MatchChapter when Turn < FirstTurn => Turn,
            _ => FirstTurn
        });
    }

    public void Continue()
    {
        if (Pending is { } search) Scan(search, resume);
    }

    private void Scan(PathSearch search, int index)
    {
        Pending = null;
        var align = search == PathSearch.MatchChapter;
        var step = search == PathSearch.EarlierDifference ? -1 : 1;
        var first = align ? 0 : FirstTurn;
        var last = align ? other.History.Count - 1 : LastTurn;
        for (int i = 0; index >= first && index <= last && i < Window; i++, index += step)
        {
            if (align)
            {
                var match = other.History[index];
                if (match.Chapter != Current!.Chapter || match.Viewpoint != Current.Viewpoint) continue;
                OtherTurn = index;
                Other = Decision(other, index);
                Status = $"Same chapter and viewpoint at turns {Turn} and {OtherTurn}.";
                return;
            }
            if (!Different(index)) continue;
            Select(index);
            Status = Current == null || Other == null ? $"Only one path has reached turn {Turn}." :
                Turn == 0 ? "The openings differ." : $"The paths differ at turn {Turn}.";
            return;
        }
        if (index >= first && index <= last)
        {
            resume = index;
            Pending = search;
            Status = $"Checked {Window} turns. More remain.";
        }
        else Status = align ? "No matching chapter and viewpoint on that path." :
            "No further differences in saved decisions or completed passages.";
    }

    private bool Different(int index)
    {
        if (index >= current.History.Count || index >= other.History.Count) return true;
        var a = current.History[index];
        var b = other.History[index];
        if (a.Title != b.Title || a.Chapter != b.Chapter || a.Viewpoint != b.Viewpoint ||
            a.Minute != b.Minute || a.EarlierChoiceTurn != b.EarlierChoiceTurn) return true;
        // Partial passages do not prove that the two outcomes differ. Never
        // use HistoryCard.Text, which may contain undisclosed transitions.
        if (index == current.History.Count - 1 || index == other.History.Count - 1) return false;
        static IEnumerable<(string?, string, bool)> Visible(ReadingView view, int turn) =>
            ReadingPaths.SeenPassage(view, turn, 0, 0).Select(b => (b.Speaker, b.Text, b.IsCorrespondence));
        return !Visible(current, index).SequenceEqual(Visible(other, index));
    }
}
