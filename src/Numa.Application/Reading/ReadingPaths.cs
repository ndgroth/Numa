namespace Numa.Web.Services;

// Project only the saved links and public shelf labels. Reading the passages is
// a separate, owner-checked operation on the one path chosen for comparison.
public sealed record ReadingPathHead(Guid Id, Guid? ParentId, int? ParentTurn, int Turns, string Scene, string Action,
    string? Name = null);

public interface IReadingPathStore
{
    Task<IReadOnlyList<ReadingPathHead>> PathHeadsAsync(string owner, Guid reading, int limit, CancellationToken token);
}

public sealed record JournalPath(Guid Id, int Number, int Depth, int? ParentNumber, int? ForkTurn,
    int? SharedTurn, int Turns, string Scene, string Action, string? Name = null);

public sealed record ReadingPaths(IReadOnlyList<JournalPath> Nodes, bool Truncated)
{
    public const int Limit = 160;

    public static ReadingPaths Arrange(Guid current, IReadOnlyList<ReadingPathHead> heads)
    {
        var saved = heads.Take(Limit).ToDictionary(row => row.Id);
        if (!saved.TryGetValue(current, out var selected))
            throw new KeyNotFoundException("This reading is no longer available.");

        ReadingPathHead? Parent(ReadingPathHead row) =>
            row.ParentId is Guid id && saved.TryGetValue(id, out var parent) &&
            row.ParentTurn is int turn && turn >= 0 && turn <= Math.Min(row.Turns, parent.Turns)
                ? parent : null;

        // A path may itself have been forked *before* its parent's fork.
        // The earliest cut along the two paths bounds their shared history.
        var ancestry = new Dictionary<Guid, int>();
        int shared = selected.Turns;
        for (var node = selected; node != null && ancestry.TryAdd(node.Id, shared); node = Parent(node))
            shared = Math.Min(shared, node.ParentTurn ?? shared);

        var children = saved.Values.ToLookup(row => Parent(row)?.Id);
        var visited = new HashSet<Guid>();
        var nodes = new List<JournalPath>(saved.Count);
        void Visit(ReadingPathHead row, JournalPath? parent)
        {
            if (!visited.Add(row.Id)) return;
            int? fork = parent is null ? null : row.ParentTurn;
            int? common = ancestry.TryGetValue(row.Id, out int inherited) ? inherited :
                parent?.SharedTurn is int previous && fork is int cut ? Math.Min(previous, cut) : null;
            var path = new JournalPath(row.Id, nodes.Count + 1, parent is null ? 0 : parent.Depth + 1,
                parent?.Number, fork, common, row.Turns, row.Scene, row.Action, row.Name);
            nodes.Add(path);
            foreach (var child in children[row.Id].OrderBy(child => child.ParentTurn).ThenBy(child => child.Id))
                Visit(child, path);
        }

        foreach (var root in children[null].OrderBy(row => row.Id))
            Visit(root, null);
        if (nodes.Count != saved.Count)
            throw new InvalidOperationException("The saved paths contain a circular reference.");
        return new(nodes, heads.Count > Limit);
    }

    // Notebook panels share this stricter cutoff. Reaching a segment does
    // not imply every paragraph in it has been shown on the current screen.
    public static IReadOnlyList<PassageBlock> SeenPassage(ReadingView view, int turn, int segment, int seenThrough)
    {
        var current = view.History.Count - 1;
        if (turn < 0 || turn > current) return [];
        if (turn == current && view.SourceSegments.Count > 0)
        {
            if (segment < 0 || segment >= view.SourceSegments.Count) return [];
        }
        else if (turn >= view.Passages.Count) return [];
        var blocks = VisiblePassage(view, turn, segment);
        if (turn < current) return blocks;
        return blocks.TakeWhile(b => b.WordStart < seenThrough &&
            b.WordStart + b.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length <= seenThrough).ToArray();
    }

    public static IReadOnlyList<PassageBlock> VisiblePassage(ReadingView view, int turn, int segment = 0)
    {
        // Only this browser's active reading can have a known position past
        // the first intervention. HistoryCard.Text is not disclosure-filtered.
        if (turn == view.History.Count - 1 && view.SourceSegments.Count > 0)
            return view.SourceSegments.Take(segment + 1).SelectMany(part => part.Blocks).ToArray();
        return view.Passages[turn].Value;
    }
}

public sealed partial class ReaderLibrary
{
    public async Task<ReadingPaths> PathsAsync(Guid current, CancellationToken token)
    {
        if (store is not IReadingPathStore paths)
            throw new InvalidOperationException("The reading store does not support path comparisons.");
        var heads = await paths.PathHeadsAsync(await OwnerAsync(), current, ReadingPaths.Limit + 1, token);
        return ReadingPaths.Arrange(current, heads);
    }
}
