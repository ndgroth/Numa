using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SoundReviewChecks
{
    internal static async Task RunAsync(string root, string approvedZip)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
        builder.Configuration["Numa:Studio:Path"] = Path.Combine(root, "studio");
        builder.Services.AddSingleton<StudioWorkspace>();
        using var host = builder.Build();
        var studio = host.Services.GetRequiredService<StudioWorkspace>();
        using var manuscript = new MemoryStream(Encoding.UTF8.GetBytes("""
            # The crossing

            ## The question

            Ada asked Liv about the copper compass. Liv smiled.

            ## The crossing

            Ada watched the river.

            ## The landing

            Ada held the copper compass. Liv nodded.
            """));
        using var pictures = File.OpenRead(approvedZip);
        var imported = await studio.ImportAsync(new FormFile(manuscript, 0, manuscript.Length, "file", "crossing.md"),
            default, artwork: new FormFile(pictures, 0, pictures.Length, "artwork", "artwork.zip"));
        // Start from an older, unstamped build with both a matched plate and unresolved insets.
        var build = Guid.NewGuid().ToString("N");
        var original = imported with { Author = "Author", Draft = build, Build = build, Published = build };
        var source = studio.Source(original.Id);
        var draft = FullBookCompiler.CreateDraft(source, new(original.Title, original.Author, "", ["Ada", "Liv"]));
        var directory = studio.BuildPath(original);
        var folder = studio.Folder(original.Id);
        EditionCompiler.Write(directory, original.BookId, original.Edition, original.Title, original.Author, draft, source,
            [draft.Cast.Single(p => p.Name == "Ada").Id]);
        var placements = await ApprovedArtwork.ApplyAsync(Path.Combine(folder, ApprovedArtwork.InputName), directory, default);
        var targeted=placements.Single(p=>p.IntendedSceneIds is { Count:>0 });
        var reopened=JsonSerializer.Deserialize<ArtworkPlacement>(JsonSerializer.Serialize(targeted));
        Check.That(reopened==targeted && reopened.GetHashCode()==targeted.GetHashCode() &&
            reopened!=targeted with { IntendedSceneIds=["another-site"] },
            "reloaded artwork preserves specific scene targets and detects a changed target");
        var unresolved = placements.Count(p => p.Scene == null);
        Check.That(unresolved > 0 && unresolved < placements.Count, "the fixture has both matched and omitted artwork");
        var prior = await EditionPlaytest.RunAsync(StoryPackage.Load(directory), draft, source: source);
        var reportPath = Path.Combine(directory, "authoring", EditionPlaytest.FileName);
        static Task Save<T>(string path, T value) => File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(value, StudioWorkspace.Json));
        await Save(Path.Combine(folder, "project.json"), original);
        await Save(studio.DraftPath(original), draft);
        await Save(reportPath, prior);
        using var wave = new MemoryStream(LocalReadingSpeech.Wave([0f, .1f, 0f]));
        var upload = new FormFile(wave, 0, wave.Length, "recording", "footsteps.wav");
        Task AddSound() => studio.UpdateSoundFilesAsync(original.Id, [upload], [], null, original.Build, default);
        await Check.ThrowsAsync<InvalidDataException>(AddSound, "absent artwork evidence cannot be treated as a clear review");

        await Save(reportPath, prior with { Artwork = placements });
        await AddSound();
        var withSound = studio.Project(original.Id);
        void CheckReview(StudioProject project, int sounds)
        {
            var report = studio.PlaytestReport(project)!;
            var stamp = project.Review ?? throw new InvalidDataException("A fresh review was not recorded.");
            var review = PublicationReadiness.Inspect(studio.BuildPath(project), stamp.Fingerprint);
            Check.That(stamp.Build == project.Build && project.Published == null &&
                report.Artwork?.SequenceEqual(placements) == true && review.ReviewEvidence == "current" &&
                review.Sounds == sounds && !review.ReviewClear && review.UnresolvedArtwork == unresolved,
                "changing only sound keeps the original placement outcomes and pins the new playtest");
        }
        Check.That(withSound.Edition != original.Edition && withSound.Build != original.Build,
            "a sound change to a published build creates a new edition");
        CheckReview(withSound, 1);
        await studio.UpdateSoundFilesAsync(original.Id, [], ["footsteps.wav"], withSound.SoundRevision, withSound.Build, default);
        var withoutSound = studio.Project(original.Id);
        CheckReview(withoutSound, 0);
        Check.That(withoutSound.Review != withSound.Review && studio.PlaytestReport(original)!.Artwork!.SequenceEqual(placements),
            "removing the recording refreshes the review without modifying the original");
        var path = Path.Combine(studio.BuildPath(withoutSound), "authoring", EditionPlaytest.FileName);
        await File.AppendAllTextAsync(path, " ");
        await Check.ThrowsAsync<InvalidDataException>(() => studio.UpdateSoundFilesAsync(original.Id, [upload], [],
            withoutSound.SoundRevision, withoutSound.Build, default), "a sound update cannot endorse a modified review");
        Check.That(studio.Project(original.Id).Build == withoutSound.Build, "the refused change leaves the active build in place");
    }
}
