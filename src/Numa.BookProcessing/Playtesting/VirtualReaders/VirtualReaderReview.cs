using Numa.Web.Services;

namespace Numa.BookStudio;

internal sealed class VirtualReaderReview
{
    private const int PageSize = 12;

    internal sealed record TraceWindow(int Start, int End, int Page, int Pages);

    internal VirtualReaderReport Report { get; }
    internal string Query { get; }
    internal string Status { get; }
    internal string Mode { get; }
    internal string PairStatus { get; }
    internal VirtualPath? Selected { get; }
    internal IReadOnlyList<VirtualPath> Paths { get; }
    internal IReadOnlyList<VirtualPair> Pairs { get; }
    internal bool Filtered => Query.Length > 0 || Status.Length > 0 || Mode.Length > 0 || PairStatus.Length > 0;
    private readonly int stepPage;

    internal VirtualReaderReview(VirtualReaderReport report, string? query, string? status, string? mode,
        string? pairStatus, string? selected, int stepPage)
    {
        Report = report;
        var term = query?.Trim() ?? "";
        Query = term[..Math.Min(term.Length, 120)];
        Status = status is "passed" or "failed" or "skipped" ? status : "";
        Mode = mode is "offline" or "live" ? mode : "";
        PairStatus = pairStatus is "passed" or "failed" ? pairStatus : "";
        this.stepPage = stepPage;
        Selected = report.Paths.FirstOrDefault(path => path.Id == selected);
        Paths = report.Paths.Where(Matches).OrderBy(path => path.Failure == null).ToArray();
        Pairs = report.Pairs.Where(pair => PairStatus.Length == 0 || (pair.Failure == null) == (PairStatus == "passed"))
            .OrderBy(pair => pair.Failure == null).ToArray();
    }

    private bool Matches(VirtualPath path) =>
        (Status.Length == 0 || Status == path.Status) && (Mode.Length == 0 || Mode == path.Mode) &&
        (Query.Length == 0 || new[] { path.Id, path.Strategy, path.Scenario, path.StartScene,
            path.Completion?.SceneId, path.Failure?.SceneId, path.Failure?.Code }
            .Any(value => value != null && PassageSearch.ContainsLabel(value, Query)));

    internal TraceWindow Trace(VirtualPath path)
    {
        var count = path.Steps.Count;
        if (path.Id != Selected?.Id)
        {
            var end = Math.Clamp(path.Failure?.Turn ?? count, 0, count);
            return new(Math.Max(0, end - 5), end, 0, 0);
        }
        var pages = Math.Max(1, (count + PageSize - 1) / PageSize);
        var failurePage = path.Failure is { Turn: > 0 } failed ? (failed.Turn - 1) / PageSize + 1 : 1;
        var page = Math.Clamp(stepPage > 0 ? stepPage : failurePage, 1, pages);
        var start = (page - 1) * PageSize;
        return new(start, Math.Min(count, start + PageSize), page, pages);
    }

    internal Dictionary<string, string> Link(string path, int? page = null, bool keepPathFilters = true)
    {
        var values = new Dictionary<string, string> { ["path"] = path };
        if (keepPathFilters)
        {
            if (Query.Length > 0) values["readerQuery"] = Query;
            if (Status.Length > 0) values["readerStatus"] = Status;
            if (Mode.Length > 0) values["readerMode"] = Mode;
        }
        if (PairStatus.Length > 0) values["pairStatus"] = PairStatus;
        if (page is int number) values["tracePage"] = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return values;
    }

    internal static string StopLabel(string stop) => stop switch
    {
        "both-ended" => "Both paths ended",
        "first-ended" => "The first path ended",
        "second-ended" => "The second path ended",
        "budget" => "Reached the shared turn budget",
        "different-scenes" => "The paths reached different scenes",
        "no-common-action" => "No shared onward action was available",
        "failed" => "A comparison check failed",
        _ => "Comparison ended"
    };
}
