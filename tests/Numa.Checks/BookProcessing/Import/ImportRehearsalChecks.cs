using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ImportRehearsalChecks
{
    private sealed record Result(string Draft, string World, string Routes, string Sections, string Artwork);

    internal static async Task RunAsync()
    {
        var folder = Environment.GetEnvironmentVariable("NUMA_TEST_GOLD_RUSH_PROJECT") ??
            Path.GetFullPath(Path.Combine(NumaLocalConnection.SolutionRoot(AppContext.BaseDirectory), "..", "..", "Prv", "Gold Rush"));
        var root = Directory.CreateTempSubdirectory("numa-rehearsal-");
        try { await CompareAsync(root.FullName, folder); }
        finally { root.Delete(recursive: true); }
    }

    private static IHost Open(string path)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
        builder.Configuration["Numa:Studio:Path"] = path;
        builder.Services.AddSingleton<StudioWorkspace>();
        return builder.Build();
    }

    private static async Task CompareAsync(string root, string folder)
    {
        var workspace = Path.Combine(root, "studio");
        Result clean;
        Guid interrupted;
        var first = new BookProjectImportChecks.RevisionChoices();
        var pictures = BookProjectImportChecks.ProjectPictures(folder);
        var watch = Stopwatch.StartNew();
        using (var host = Open(workspace))
        {
            var studio = host.Services.GetRequiredService<StudioWorkspace>();
            var project = await studio.ImportAsync(null, default, projectFolder: folder);
            var all = studio.Source(project.Id).Chapters.Select(c => c.Number).Order().ToArray();
            clean = await CompileAsync(studio, project, Path.Combine(root, "clean"), watch, all, pictures);
            watch.Restart();
            var copy = await studio.ImportAsync(null, default, projectFolder: folder);
            interrupted = copy.Id;
            using var pause = new CancellationTokenSource();
            await Check.ThrowsAsync<OperationCanceledException>(() => new SourceOpportunities(first).PrepareAsync(
                studio.Source(copy.Id), copy.Title, "", Path.Combine(studio.Folder(copy.Id), "section-cache"),
                new PauseAfterBatch(pause), pause.Token, concurrency: 1), "the import pauses after a durable chapter batch");
            Check.That(first.Chapters.Count > 0 && first.Chapters.Count < all.Length, "pause must interrupt a partial import");
        }

        using var restart = Open(workspace);
        var resumed = restart.Services.GetRequiredService<StudioWorkspace>();
        var current = resumed.Project(interrupted);
        var source = resumed.Source(interrupted);
        var remaining = source.Chapters.Select(c => c.Number).Except(first.Chapters).Order().ToArray();
        var result = await CompileAsync(resumed, current, Path.Combine(root, "resumed"), watch, remaining, pictures);
        Check.That(result == clean, "resumed import reproduces the cast, evidence, chapters, choices, routes and artwork");

        var castPath = Path.Combine(resumed.Folder(interrupted), PersonalUploadInput.CastPackage);
        var cast = await CastPackage.LoadAsync(castPath, current.CastDigest!, default);
        using var patch = new MemoryStream();
        var (person, affected) = MakePatch(castPath, source, cast, patch);
        watch.Restart();
        var revision = await resumed.ImportAsync(null, default, castPackage: new FormFile(patch, 0, patch.Length, "file", "revision.zip"),
            revisionOf: (interrupted, "source"));
        Check.That(resumed.Revision(revision.Id) is { } plan && plan.Profiles.SequenceEqual([person]) &&
            plan.ChangedChapters.Count + plan.AddedChapters.Count + plan.RemovedChapters.Count +
            plan.WorldChapters.Count + plan.Portraits.Count == 0 && plan.ReviewChapters.SequenceEqual(affected),
            "only one profile and the chapters mentioning or citing it enter review");
        var cache = Path.Combine(workspace, "revision-analysis", interrupted.ToString("N"), "section-cache");
        var revised = await CompileAsync(resumed, revision, Path.Combine(root, "profile"), watch, affected, pictures, cache);
        Check.That(revised == clean, "an editorial note leaves the original cast identities, citations, routes and artwork intact");
        Console.WriteLine($"Resume reused {first.Chapters.Count} chapters. One profile edit reopened {affected.Length} chapters. " +
            "Section responses are offline fixtures. Editorial corrections and provider rejection rates require an editorial trial.");
    }

    private static async Task<Result> CompileAsync(StudioWorkspace studio, StudioProject project, string output,
        Stopwatch watch, int[] expected, IReadOnlyList<ApprovedArtwork.Picture> pictures, string? cache = null)
    {
        var staged = studio.Folder(project.Id);
        var source = studio.Source(project.Id);
        var provider = new BookProjectImportChecks.RevisionChoices();
        // Check the real cache and schema with deterministic replies. Keep these out of the playable source draft.
        var sections = await new SourceOpportunities(provider).PrepareAsync(source, project.Title, "",
            cache ?? Path.Combine(staged, "section-cache"), new Progress<StudioProgress>(), default, concurrency: 1);
        Check.That(provider.Chapters.Order().SequenceEqual(expected) && sections.All(section => section.Generated),
            "prepare exactly the missing chapter receipts without retries or fallbacks");
        var cast = await CastPackage.LoadAsync(Path.Combine(staged, PersonalUploadInput.CastPackage), project.CastDigest!, default);
        cast.WriteIdentities(staged, source, default);
        var prepared = cast.BindProfiles(FullBookCompiler.CreateDraft(source,
            new(project.Title, "Author not listed", "", []) { DeferParticipation = true },
            register: FullBookCompiler.ReadCastIdentities(staged, source)));
        var draft = ParticipantAnalysis.Enrich(ParticipationImport.Prepare(prepared, source, default), source);
        var routes = draft.Scenes.Select(scene => scene.Viewpoint).Distinct(StringComparer.Ordinal).ToArray();
        var importedRoles = draft.Scenes.SelectMany(s => s.Participants).Where(p => p.ImportedRole != null).ToArray();
        var conversations = new ConversationReview(source).Scan(draft, includeGaps: false);
        SourceDialogueChecks.Report(draft, source);
        if (Path.GetFileName(output) == "clean" && new ManuscriptDialogue(draft, source).Scan().Any(e => e.Reply.Opportunity != null))
            await ReplySceneChecks.RehearseAsync(draft, source, routes, output + "-replies", project, async directory =>
            {
                SourceOpportunities.Bind(directory, source, sections);
                await studio.RestoreArtworkRoutesAsync(project, source, directory, default);
                await cast.ApplyAsync(directory, default);
                var placed = await ApprovedArtwork.ApplyAsync(Path.Combine(staged, ApprovedArtwork.InputName), directory, default);
                Check.That(placed.Count > 0, "reply scenes preserve the approved artwork package");
            });
        Console.WriteLine($"Participation · {importedRoles.Length} inferred roles including {importedRoles.Count(p => p.CanConverse)} speakers. " +
            $"{conversations.Sites.Count} pairs available for editorial review.");
        EditionCompiler.Write(output, project.BookId, "1.0.0", project.Title, "Author not listed", draft, source, routes);
        await studio.RestoreArtworkRoutesAsync(project, source, output, default);
        await cast.ApplyAsync(output, default);
        var art = await ApprovedArtwork.ApplyAsync(Path.Combine(staged, ApprovedArtwork.InputName), output, default);
        var (published, package) = BookCatalog.LoadEditionFolder(output);
        var book = package.Book;
        var baseline = book.Scenes.Where(s => s.ViewpointId == FullBookCompiler.BaselineId && !s.Ending).OrderBy(s => s.Chapter).ToArray();
        var start = package.StartReading();
        var entry = StoryEngine.Available(book, start).Single(action => action.To == baseline[0].Id);
        var opening = StoryEngine.Apply(book, start, entry.Id);
        Check.That(baseline.Length == source.Chapters.Count && routes.Length > 1 && art.Count > 0 &&
            opening.SceneId == baseline[0].Id && StoryEngine.Available(book, opening).Count > 0,
            "the first chapter is playable in a complete multi-viewpoint edition with approved art");
        var elapsed = watch.Elapsed;
        var result = new Result(ConversionFingerprint.For(draft),
            ManuscriptCast.Hash(new { source.Sha256, source.WorldHints, source.WorldFingerprints }),
            ManuscriptCast.Hash(book.Scenes.OrderBy(s => s.Id, StringComparer.Ordinal).Select(s => new
            {
                s.Id, s.ViewpointId, s.Chapter, s.Ending, s.Passage, Actions = s.Actions.Select(a => new { a.Id, a.To, a.Label })
            })), ManuscriptCast.Hash(sections.OrderBy(s => s.Chapter)),
            BookProjectImportChecks.VerifyPictures(pictures, output, published, art));
        Console.WriteLine($"{project.Title} {Path.GetFileName(output)} in {elapsed.TotalSeconds:F2}s to playable source, " +
            $"{baseline.Length} chapters, {routes.Length} generated routes, {provider.Chapters.Count} sections prepared, " +
            $"{art.Count(item => item.Scene is null)}/{art.Count} unresolved art. " +
            $"Draft {result.Draft[..12]}, world {result.World[..12]}, routes {result.Routes[..12]}, " +
            $"sections {result.Sections[..12]}, artwork {result.Artwork[..12]}.");
        return result;
    }

    private static (string Name, int[] Affected) MakePatch(string path, ImportedBook source, CastPackage cast, Stream target)
    {
        var profiles = cast.RevisionProfiles();
        var text = source.Chapters.ToDictionary(c => c.Number, c =>
            c.Paragraphs.Select(p => $" {StudioSource.Key(p.Text)} ").ToArray());
        using var archive = ZipFile.OpenRead(path);
        foreach (var file in archive.Entries.Where(e => e.FullName.EndsWith("/profile.md", StringComparison.OrdinalIgnoreCase)))
        {
            using var reader = new StreamReader(file.Open());
            var original = reader.ReadToEnd();
            var person = profiles[StudioSource.Key(original.Split('\n', 2)[0].Trim()[2..])];
            var names = person.Names.Select(name => $" {StudioSource.Key(name)} ").ToArray();
            var affected = text.Where(pair => pair.Value.Any(line => names.Any(name => line.Contains(name, StringComparison.Ordinal))))
                .Select(pair => pair.Key).Union(person.CitedChapters).Order().ToArray();
            if (affected.Length == 0 || affected.Length >= text.Count / 2) continue;
            using (var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true))
            using (var writer = new StreamWriter(zip.CreateEntry("actor/profile.md").Open(), new UTF8Encoding(false)))
                writer.Write(original + "\n\n## Editorial note\nCheck this profile against the manuscript.\n");
            target.Position = 0;
            return (person.Name, affected);
        }
        throw new InvalidDataException("A profile referenced by a subset of chapters is needed for the revision check.");
    }

    private sealed class PauseAfterBatch(CancellationTokenSource stop) : IProgress<StudioProgress>
    {
        public void Report(StudioProgress value)
        {
            if (value.Completed > 0 && value.Completed < value.Total) stop.Cancel();
        }
    }
}
