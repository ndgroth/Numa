using Numa.Web.Services;

namespace Numa.BookStudio;

internal enum MenuDifference { None, Reordered, Contents }

// Each checkpoint is counted once, even when several categories differ.
// The first difference after an equal opening is an onset, not a return.
internal readonly record struct ComparisonTrace(int Changed, int Longest, int Returns)
{
    internal static ComparisonTrace Inspect(IReadOnlyList<MatchedStep> steps)
    {
        int changed = 0, length = 0, longest = 0, returns = 0;
        foreach (var step in steps)
        {
            if (step.Differences.Length == 0) { length = 0; continue; }
            if (length == 0 && changed > 0) returns++;
            changed++;
            longest = Math.Max(longest, ++length);
        }
        return new(changed, longest, returns);
    }

    // Compare the wording seen on the two menus. Sorting preserves duplicate
    // labels and avoids counting changes to private IDs as presentation changes.
    internal static MenuDifference CompareMenus(ChoiceCard[] first, ChoiceCard[] second)
    {
        if (first.Length != second.Length) return MenuDifference.Contents;
        var left = first.Select(c => c.Label);
        var right = second.Select(c => c.Label);
        if (left.SequenceEqual(right, StringComparer.Ordinal)) return MenuDifference.None;
        return left.Order(StringComparer.Ordinal).SequenceEqual(right.Order(StringComparer.Ordinal), StringComparer.Ordinal)
            ? MenuDifference.Reordered : MenuDifference.Contents;
    }
}
