using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class StudioVirtualReaderChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-virtual-review-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var (project, _) = await StudioRouteChecks.InstallAsync(host.Workspace, StudioRouteChecks.Edition());
            var directory = host.Workspace.BuildPath(project);
            var package = StoryPackage.Load(directory);
            var draft = new StudioDraft(new("1930", "Station", [], [], []), [], []);
            var saved = await EditionPlaytest.RunAsync(package, draft);
            var readers = saved.VirtualReaders!;
            var commands = Enumerable.Range(1, 18)
                .Select(i => new VirtualStep("entrance", "custom", $"Script command {i:D2}")).ToArray();
            var fault = new VirtualFailure("contradiction", "Different destination.", "booth", 18);
            var failed = new VirtualPath("failed-path", "Écluse inspection", null, "entrance", "failed", "offline", null, commands, fault)
                { Completion = new("booth", 17, "failed", 24) };
            var success = readers.Paths.Single(p => p.Id == "source");
            var skipped = readers.Paths.Single(p => p.Id == "live");
            var badPair = new VirtualPair(success.Id, failed.Id, "Failed comparison", fault);
            var cleanPair = new VirtualPair(success.Id, skipped.Id, "Clean comparison", null)
                { Progress = new(0, "different-scenes", "entrance", "booth") };
            var report = readers with { Paths = [success, skipped, failed], Pairs = [cleanPair, badPair] };
            var path = Path.Combine(directory, "authoring", EditionPlaytest.FileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Task Write(VirtualReaderReport value) =>
                File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(saved with { VirtualReaders = value }, StudioWorkspace.Json));
            await Write(report);
            var page = $"/manuscripts/{project.Id}/review";
            var initial = await host.GetAsync(page);
            Check.That(initial.IndexOf("id=\"path-failed-path\"", StringComparison.Ordinal) <
                initial.IndexOf("id=\"path-source\"", StringComparison.Ordinal) &&
                initial.Contains("The paths reached different scenes") &&
                initial.Contains("Copy replay command for failed-path"), "put failures first and show the reason a comparison stopped");
            var filtered = await host.GetAsync(page + "?readerQuery=ecluse&readerStatus=failed&readerMode=offline&pairStatus=failed");
            Check.That(filtered.Contains("Reading paths · 1 of 3") && filtered.Contains("Failed comparison") &&
                !filtered.Contains("Clean comparison") && !filtered.Contains("id=\"path-source\"") &&
                filtered.Contains("Inspect 18 recorded steps") && !filtered.Contains("Script command 01"),
                "combine path search, mode and result with a separate comparison filter");
            var detailed = await host.GetAsync(page + "?path=failed-path&readerStatus=failed&readerMode=offline&pairStatus=failed");
            Check.That(detailed.Contains("Page 2 of 2") && detailed.Contains("Script command 18") &&
                detailed.Contains("Previous steps") && !detailed.Contains("Script command 01") &&
                detailed.Contains("readerMode=offline") && detailed.Contains("readerStatus=failed"),
                "open a failed trace near the failure and keep filters when moving between command pages");
            var first = await host.GetAsync(page + "?path=failed-path&tracePage=1");
            Check.That(first.Contains("Script command 12") && !first.Contains("Script command 13") && first.Contains("Next steps"),
                "show up to twelve recorded commands on a trace page");
            await Write(report with { Digest = "old-build" });
            var stale = await host.GetAsync(page + "?path=failed-path");
            Check.That(stale.Contains("Replay commands are available when the report matches the current build") &&
                !stale.Contains("Copy replay command for failed-path") && stale.Contains("Script command 18"),
                "retain the editorial trace when a stale report can no longer be replayed");
        }
        finally { root.Delete(true); }
        Console.WriteLine("Passed Studio virtual-reader filters, trace paging, comparison outcomes and stale replay links.");
    }
}
