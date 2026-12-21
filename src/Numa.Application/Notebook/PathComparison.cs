namespace Numa.Web.Services;

public enum PathSearch { FirstDifference, EarlierDifference, LaterDifference, MatchChapter }

[Flags]
public enum PathDifference
{
    None = 0, Decision = 1, Passage = 2, Time = 4, EarlierChoice = 8, Progress = 16,
    Any = Decision | Passage | Time | EarlierChoice | Progress
}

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
    private PathDifference filter = PathDifference.Any;
    public int Turn { get; private set; }
    public int OtherTurn { get; private set; }
    public int LastTurn => Math.Max(current.History.Count, other.History.Count) - 1;
    public int OtherLastTurn => other.History.Count - 1;
    public int FirstTurn => (split ?? -1) + 1;
    public PathDecision? Current { get; private set; }
    public PathDecision? Other { get; private set; }
    public PathSearch? Pending { get; private set; }
    public string? Status { get; private set; }
    public PathDifference Differences => Compare(Turn, OtherTurn, PathDifference.Any);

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
        CancelSearch();
    }

    public void SelectOther(int index)
    {
        OtherTurn = Math.Clamp(index, 0, OtherLastTurn);
        Other = Decision(other, OtherTurn);
        CancelSearch();
    }

    public void CancelSearch()
    {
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

    public void Find(PathSearch search, PathDifference difference = PathDifference.Any)
    {
        Pending = null;
        if (search == PathSearch.MatchChapter)
        {
            if (Current is { Chapter: > 0, Viewpoint.Length: > 0 }) Align(0);
            else Status = "This decision has no recorded chapter and viewpoint to match.";
            return;
        }
        filter = difference;
        Scan(search, search switch
        {
            PathSearch.EarlierDifference => Turn - 1,
            PathSearch.LaterDifference => Math.Max(FirstTurn, Turn + 1),
            _ => FirstTurn
        });
    }

    public void Continue()
    {
        if (Pending == PathSearch.MatchChapter) Align(resume);
        else if (Pending is { } search) Scan(search, resume);
    }

    private void Align(int offset)
    {
        Pending = null;
        var first = Turn < FirstTurn ? 0 : FirstTurn;
        if (first > OtherLastTurn)
        {
            Status = "The other path has no decisions after the split.";
            return;
        }
        var centre = Math.Clamp(Turn, first, OtherLastTurn);
        var earlier = centre - first;
        var later = OtherLastTurn - centre;
        var pairs = Math.Min(earlier, later);
        var lastOffset = earlier + later;
        var end = Math.Min(lastOffset + 1, offset + Window);
        // Check the same turn first, then the nearest recorded decisions.
        // At equal distances the earlier turn comes first.
        for (; offset < end; offset++)
        {
            var index = offset == 0 ? centre : offset > 2 * pairs
                ? (earlier > later ? centre - (offset - pairs) : centre + (offset - pairs))
                : centre + (offset % 2 == 0 ? offset / 2 : -(offset / 2 + 1));
            var match = other.History[index];
            if (match.Chapter != Current!.Chapter || match.Viewpoint != Current.Viewpoint) continue;
            SelectOther(index);
            Status = $"Same chapter and viewpoint at turns {Turn} and {OtherTurn}.";
            return;
        }
        if (offset <= lastOffset) Pause(PathSearch.MatchChapter, offset);
        else Status = "No matching chapter and viewpoint on that path.";
    }

    private void Scan(PathSearch search, int index)
    {
        Pending = null;
        var step = search == PathSearch.EarlierDifference ? -1 : 1;
        for (int i = 0; index >= FirstTurn && index <= LastTurn && i < Window; i++, index += step)
        {
            if (Compare(index, index, filter, firstOnly: true) == PathDifference.None) continue;
            Select(index);
            Status = Current == null || Other == null ? $"Only one path has reached turn {Turn}." :
                Turn == 0 ? "The openings differ." : $"The paths differ at turn {Turn}.";
            return;
        }
        if (index >= FirstTurn && index <= LastTurn) Pause(search, index);
        else Status = "No further matching differences.";
    }

    private void Pause(PathSearch search, int index)
    {
        resume = index;
        Pending = search;
        Status = $"Checked {Window} turns. More remain.";
    }

    private PathDifference Compare(int left, int right, PathDifference include, bool firstOnly = false)
    {
        if (left >= current.History.Count || right >= other.History.Count) return PathDifference.Progress & include;
        var a = current.History[left];
        var b = other.History[right];
        var difference = PathDifference.None;
        if (a.Title != b.Title || a.Chapter != b.Chapter || a.Viewpoint != b.Viewpoint)
            difference |= PathDifference.Decision;
        if (a.Minute != b.Minute) difference |= PathDifference.Time;
        if (a.EarlierChoiceTurn != b.EarlierChoiceTurn) difference |= PathDifference.EarlierChoice;
        difference &= include;
        if (firstOnly && difference != PathDifference.None) return difference;
        // Partial passages do not prove that the two outcomes differ. Never
        // use HistoryCard.Text, which may contain undisclosed transitions.
        static IEnumerable<(string?, string, bool)> Visible(ReadingView view, int turn) =>
            ReadingPaths.SeenPassage(view, turn, 0, 0).Select(b => (b.Speaker, b.Text, b.IsCorrespondence));
        if ((include & PathDifference.Passage) != 0 && left < current.History.Count - 1 &&
            right < other.History.Count - 1 && !Visible(current, left).SequenceEqual(Visible(other, right)))
            difference |= PathDifference.Passage;
        return difference;
    }
}
