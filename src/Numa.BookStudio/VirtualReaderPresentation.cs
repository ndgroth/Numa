namespace Numa.BookStudio;

// Safe for an upload summary. Path names, prompts and failure diagnostics
// remain in the editorial report and are only displayed in Book Studio.
public static class VirtualReaderPresentation
{
    public static string Summary(VirtualReaderReport report)
    {
        var ran = report.Paths.Count(p => p.Status != "skipped");
        var skipped = report.Paths.Count - ran;
        var failures = report.Paths.Count(p => p.Status == "failed");
        var comparisons = report.Pairs.Count(p => p.Failure != null);
        if (ran == 0) return skipped switch
        {
            0 => "No paths were recorded.",
            1 => "The only path was skipped.",
            _ => $"All {skipped} paths were skipped."
        };
        var counts = skipped > 0 ? $"{ran} of {report.Paths.Count} paths tested · {skipped} skipped." :
            ran == 1 ? "One path tested." : $"{ran} paths tested.";
        if (failures + comparisons == 0) return counts + " No issues found on the paths tested.";
        var findings = new List<string>();
        if (failures > 0) findings.Add(failures == 1 ? "1 failed path" : $"{failures} failed paths");
        if (comparisons > 0) findings.Add(comparisons == 1 ? "1 failed comparison" : $"{comparisons} failed comparisons");
        return $"{counts} {string.Join(" and ",findings)}.";
    }
}
