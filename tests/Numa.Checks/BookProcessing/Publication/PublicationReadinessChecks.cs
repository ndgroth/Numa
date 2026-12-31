using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PublicationReadinessChecks
{
    internal static async Task RunAsync()
    {
        CheckRouteReview();
        var root = Directory.CreateTempSubdirectory("numa-publication-");
        try
        {
            await CheckDirectoryCommitAsync(root);
            await CheckEditorialFilesAsync(root);
            var input = Path.Combine(root.FullName, "crossing.md");
            await File.WriteAllTextAsync(input, """
                # The crossing

                ## The question

                Ada asked Liv about the copper compass. Liv smiled.

                ## The crossing

                Ada watched the river.

                ## The landing

                Ada held the copper compass. Liv nodded.
                """);
            var trial = await ConversionRehearsal.RunAsync(input, "The crossing", "Author");
            Check.That(trial is { Sections: 3, SourceSectionsPreserved: 3, RepeatMatches: true } &&
                trial.Viewpoints == trial.CompletedRoutes, "the unattended import repeats without changing the source route");
            var source = await ManuscriptImporter.ImportAsync(input, default, useOcr: false);
            var draft = FullBookCompiler.CreateDraft(source, new("The crossing", "Author", "", ["Ada", "Liv"]));
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.Configuration["Numa:Studio:Path"] = root.FullName;
            await using var app = builder.Build();
            var workspace = new StudioWorkspace(builder.Configuration, app.Services, app.Lifetime);
            var project = new StudioProject(Guid.NewGuid(), "The crossing", "Author", "crossing", "1.0", "", "Ada",
                "crossing.md", 0, 3, 3, DateTimeOffset.UtcNow, Draft: "v1", Build: "v1");
            var folder = workspace.BuildPath(project);
            Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
            var lead = draft.Cast.Single(p => p.Name == "Ada").Id;
            EditionCompiler.Write(folder, "crossing", "1.0", "The crossing", "Author", draft, source, [lead]);
            var first = PublicationReadiness.Inspect(folder);
            Check.That(first is { OpeningsChecked: 3, Images: 1, ReviewClear: false, ReviewEvidence: "missing" },
                "playability cannot substitute for a review");
            Check.Throws<InvalidOperationException>(() => PublicationReadiness.Inspect(root.FullName),
                "a nested edition cannot substitute for a missing package");
            var report = await EditionPlaytest.RunAsync(StoryPackage.Load(folder), draft, default, source);
            Check.That(report.RouteReview is { Viewpoints: 2 } &&
                first.Behavior is { Scenes: > 0, Initiatives: 0, ScheduledCharacters: 0 } &&
                first.Behavior == report.Behavior, "readiness and playtest inspect the same compiled character rules");
            Check.That(report.EarnedCallbacksPlayed > 0, "play the earned response after a reload and compare the bypass");
            var path = Path.Combine(folder, "authoring", EditionPlaytest.FileName);
            async Task<PublicationReadiness.Result> Inspect(EditionPlaytestReport evidence)
            {
                await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(evidence, JsonSerializerOptions.Web));
                return PublicationReadiness.Inspect(folder, first.Fingerprint);
            }
            Check.That((await Inspect(report)).ReviewClear, "a matching report without priority findings clears the check");
            var manifest = Path.Combine(workspace.Folder(project.Id), "project.json");
            async Task Save(StudioProject value) =>
                await File.WriteAllBytesAsync(manifest, JsonSerializer.SerializeToUtf8Bytes(value, StudioWorkspace.Json));
            Task Reject(string reason) => Check.ThrowsAsync<InvalidDataException>(
                () => workspace.PublishAsync(project.Id, "v1"), reason);
            await Save(project);
            Check.That(PublicationReadiness.Summarize(project, workspace.PlaytestReport(project)) is null,
                "an older draft remains readable without claiming a verified review");
            await Reject("a legacy draft needs a matching review before publication");
            using (var stream = File.OpenRead(path))
                project = project with { Review = new("v1", first.Fingerprint, PublicationReadiness.HashReport(stream)) };
            await Save(project);
            Check.That(PublicationReadiness.VerifyReviewedBuild(folder, workspace.Project(project.Id)) == project.Review &&
                PublicationReadiness.Summarize(project, workspace.PlaytestReport(project)) is { HasFindings: false },
                "a verified review survives a workspace reload");
            var findings = report with { Quality = report.Quality! with { PriorityCount = 2 },
                Artwork = [new("illustration.jpg", 2, lead, null, "unresolved")] };
            Check.That(PublicationReadiness.Summarize(project, findings) is
                { HasFindings: true, Priority: 2, UnresolvedArtwork: 1 } &&
                PublicationReadiness.Summarize(project with { HasApprovedArtwork = true }, report) is null,
                "the publication summary distinguishes priority, unresolved and missing evidence");
            await Inspect(findings);
            await Reject("a different report for the same text and world cannot be substituted");
            Check.Throws<InvalidDataException>(() => workspace.PlaytestReport(project), "a swapped report cannot appear as approved");
            File.Delete(path);
            await Reject("a removed report prevents publication");
            Check.That(!(await Inspect(report with { CheckedWorldDigest = new string('0', 64) })).ReviewClear,
                "a stale report cannot clear the check");
            Check.That(!(await Inspect(report with { Quality = report.Quality! with { PriorityCount = 1 } })).ReviewClear &&
                !(await Inspect(report with { Artwork = [new("illustration.jpg", 2, lead, null, "unresolved")] })).ReviewClear,
                "a priority finding or an unresolved picture holds clearance");
            await Inspect(report);
            foreach (var file in new[] { "book.json", "world.json" })
            {
                var name = Path.Combine(folder, file);
                var original = await File.ReadAllBytesAsync(name);
                await File.AppendAllTextAsync(name, " ");
                await Reject($"a changed {file} invalidates the review before database access");
                await File.WriteAllBytesAsync(name, original);
            }
            var catalog = Path.Combine(folder, "catalog.json");
            var originalCatalog = await File.ReadAllBytesAsync(catalog);
            var node = JsonNode.Parse(await File.ReadAllTextAsync(catalog))!;
            node["tagline"] = "A revised description";
            await File.WriteAllTextAsync(catalog, node.ToJsonString());
            Check.Throws<InvalidDataException>(() => PublicationReadiness.Inspect(folder, first.Fingerprint),
                "changing catalogue metadata invalidates the package stamp");
            await Reject("a changed catalogue prevents publication");
            await File.WriteAllBytesAsync(catalog, originalCatalog);
            PublicationReadiness.VerifyReviewedBuild(folder, project);
            var cover = Path.Combine(folder, "assets", "cover.png");
            await File.AppendAllTextAsync(cover, "changed");
            await Reject("changing the cover invalidates the package stamp");
            File.Delete(cover);
            Check.Throws<FileNotFoundException>(() => PublicationReadiness.Inspect(folder), "missing media blocks publication checks");
            Console.WriteLine("Passed repeat conversion, paired callbacks, review evidence, catalogue and asset checks.");
        }
        finally { root.Delete(recursive: true); }
    }

    private static async Task CheckDirectoryCommitAsync(DirectoryInfo root)
    {
        var stage = root.CreateSubdirectory("staging").FullName;
        var existing = root.CreateSubdirectory("published").FullName;
        var destination = Path.Combine(root.FullName, "verified");
        var file = Path.Combine(stage, "item.txt");
        await File.WriteAllTextAsync(file, "ready");
        await File.WriteAllTextAsync(Path.Combine(existing, "item.txt"), "existing");
        Check.Throws<IOException>(() => EditionDirectory.Commit(stage, existing),
            "a publication never replaces a competing destination");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Check.ThrowsAsync<OperationCanceledException>(() => EditionDirectory.CommitAsync(stage, destination, stop.Token),
            "cancelling the rename leaves the prepared files alone");
        Task rename;
        using (File.OpenRead(file))
            rename = EditionDirectory.CommitAsync(stage, destination, default);
        await rename;
        Check.That(!Directory.Exists(stage) && await File.ReadAllTextAsync(Path.Combine(existing, "item.txt")) == "existing" &&
            await File.ReadAllTextAsync(Path.Combine(destination, "item.txt")) == "ready",
            "a brief file handle leaves a single, complete package after the directory rename");
    }

    private static async Task CheckEditorialFilesAsync(DirectoryInfo root)
    {
        var project = root.CreateSubdirectory("Project");
        var edition = project.CreateSubdirectory("Publication");
        var source = Path.Combine(project.FullName, "manuscript.md");
        var reference = Path.Combine(edition.FullName, "references.json");
        var text = "The crossing"u8.ToArray();
        await File.WriteAllBytesAsync(source, text);
        await File.WriteAllTextAsync(Path.Combine(project.CreateSubdirectory("Cast").FullName, "index.md"), "Ada");
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(text));
        await File.WriteAllTextAsync(reference, JsonSerializer.Serialize(new
            { manuscript = new { path = "manuscript.md", sha256 = hash } }));
        Task<IReadOnlyDictionary<string, byte[]>> Read() =>
            PostgresReadingStore.ReadEditorialSnapshotAsync(edition.FullName, project.FullName, default);
        var snapshot = await Read();
        Check.That(snapshot["manuscript.md"].SequenceEqual(text) && snapshot.ContainsKey("cast.md"),
            "snapshot the registered manuscript and cast index from the project root");
        await File.WriteAllTextAsync(source, "A later revision.");
        await Check.ThrowsAsync<InvalidDataException>(() => Read(), "a changed manuscript cannot replace a reviewed snapshot");
        var legacy = project.CreateSubdirectory("output");
        await File.WriteAllBytesAsync(Path.Combine(legacy.FullName, "Old title.md"), text);
        await File.WriteAllTextAsync(reference, """{"manuscript":{"path":"output/Old%20title.md"}}""");
        Check.That((await Read())["manuscript.md"].SequenceEqual(text), "older output-folder references still resolve");

        var report = Path.Combine(edition.FullName, "adaptation.json");
        using (var stream = File.Create(report)) stream.SetLength(8 * 1024 * 1024 + 1);
        void Validate(string key) => PostgresReadingStore.CheckEditorialInput(new FileInfo(report), key);
        Validate("authoring/adaptation.json");
        Validate("authoring/playtest.json");
        Check.Throws<InvalidDataException>(() => Validate("authoring/cast/adaptation.json"),
            "a matching leaf name does not raise the cast file limit");
        using (var stream = File.Create(report)) stream.SetLength(32 * 1024 * 1024 + 1);
        Check.Throws<InvalidDataException>(() => Validate("authoring/adaptation.json"),
            "full adaptations still have a hard size limit");
    }

    private static void CheckRouteReview()
    {
        static Scene At(string role, int chapter, params string[] labels) => new()
        {
            Id = $"{role}-{chapter}", Chapter = chapter, ViewpointId = role, ViewpointName = role,
            Actions = labels.Select((label, i) => new StoryAction { Id = $"role.{role}.{i}", Label = label }).ToList()
        };
        var book = new BookEdition { Scenes = [
            At("source-narrator", 1, "Read"), At("A", 2, "Commit this moment to memory"),
            At("B", 3, "Wait", "Leave"), At("B", 4, "Leave", "Wait"),
            At("C", 5, "Wait"), At("C", 6, "Leave")] };
        var review = RouteReview.Inspect(book);
        Check.That(review is { Viewpoints: 3, SingleScene: 1, WithoutChoices: 1, RepeatedMenus: 1,
                WithoutAlternatives: 2, LongestGap: 2 } &&
            review.Examples.Select(e => e.Name).SequenceEqual(["A", "B"]),
            "route review excludes reader controls and ignores changes in menu order");
        var profiles = RouteReview.Profiles(book).ToArray();
        Check.That(profiles.Single(r => r.Id == "C") is { LongestGap: 2, Focus.Chapter: 5 } &&
            profiles.Single(r => r.PairedScenes > 0).Id == "B",
            "two single options in different scenes do not constitute a paired decision");
        var reordered = new BookEdition { Scenes = [At("D", 8, "Wait"), At("D", 1, "Stay", "Go"),
            At("D", 5, "Wait", "WAIT"), At("D", 9, "Stop", "Return")] };
        var route = RouteReview.Profiles(reordered).Single();
        Check.That(route.LongestGap == 2 && route.Focus.Chapter == 5 && route.PairedScenes == 2,
            "chapter order, action label casing and later choices determine the first scene of the longest gap");
    }
}
