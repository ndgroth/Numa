namespace Numa.BookStudio;

public sealed record VirtualReplayDifference(string Message, int? Step = null);

public static partial class VirtualReaders
{
    private static int ReplayLimit(VirtualPath path) =>
        path.Id.EndsWith("-stress", StringComparison.Ordinal) ? StressLimit : SourceLimit;

    internal static bool HasOfflineReplay(VirtualPath path)
    {
        var limit = ReplayLimit(path);
        return path.Mode == "offline" && path.Status is "passed" or "failed" &&
            path.Steps != null && path.Steps.Count <= limit &&
            (path.Completion == null || path.Completion.Budget > 0 && path.Completion.Budget <= limit &&
                path.Completion.Budget >= path.Steps.Count && path.Completion.Revision >= 0 &&
                !string.IsNullOrWhiteSpace(path.Completion.SceneId) &&
                path.Completion.Reason is "failed" or "budget" or "ending" or "probe-complete") &&
            path.Steps.All(s => s != null && s.Input is { Length: > 0 and <= 600 } && s.Target?.Length is not > 120 &&
                s.Mode?.Length is not > 128 && !string.IsNullOrWhiteSpace(s.SceneId) &&
                s.Kind is "choice" or "intervention" or "custom" or "dialogue" or "environment" or "idle-clock" or
                  "reject" or "reject-choice" or "reject-dialogue" or "reject-intervention" or "reject-gate" or "verify") &&
            !path.Steps.SkipLast(1).Any(step => step.Kind == "verify");
    }

    private static VirtualPath ReplayPath(VirtualReaderReport report, string pathId)
    {
        if (report.Paths is not { Count: <= 20 } ||
            report.Paths.Where(p => p?.Id == pathId).Take(2).ToArray() is not [var path])
            throw new InvalidDataException("The report must identify one matching playtest path.");
        if (!HasOfflineReplay(path))
            throw new InvalidDataException("This path has no valid bounded offline replay.");
        return path;
    }

    public static VirtualReplayDifference? FirstReplayDifference(VirtualPath expected, VirtualPath observed)
    {
        for (var i = 0; i < Math.Min(expected.Steps.Count, observed.Steps.Count); i++)
        {
            var before = expected.Steps[i];
            var after = observed.Steps[i];
            if (before != (after with { Receipt = before.Receipt == null ? null : after.Receipt }))
                return new("The recorded command or turn receipt changed.", i + 1);
        }
        if (expected.Failure != observed.Failure)
            return new("The first failure changed.", observed.Failure?.Turn ?? expected.Failure?.Turn);
        if (expected.Steps.Count != observed.Steps.Count)
            return new("The replay stopped at a different command.", Math.Min(expected.Steps.Count, observed.Steps.Count) + 1);
        if (expected.Status != observed.Status || expected.Completion != null && expected.Completion != observed.Completion)
            return new("The ending, budget or final scene changed.");
        return null;
    }
}
