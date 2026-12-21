using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LocalFoleyChecks
{
    internal static async Task RunAsync(string folder)
    {
        var index = new FoleyPackIndex(folder);
        Check.That(index.Error is null && index.Clips.Count > 0, "valid local catalogue");
        var originals = index.Clips.Where(c => !c.IsTake).ToDictionary(c => (c.Archive,c.Member));
        foreach (var clip in index.Clips)
        {
            Check.That(clip.StartMs + clip.DurationMs <= originals[(clip.Archive,clip.Member)].DurationMs,
                "every excerpt is within the source");
            Check.That(clip.SharedEligible == (clip.Licence == "CC0"), "correct sharing scope");
            await index.ReadAudioAsync(clip, default);
        }
        Check.That(index.Search("rain without thunder", null, null, null).Any(), "local rain search");
        var candidates = index.Search("shore without thunder", null, null, "meaning").ToArray();
        Check.That(candidates.Length > 0 && candidates.All(c => c.SharedEligible) &&
            candidates.Any(c => !c.Title.Contains("shore", StringComparison.OrdinalIgnoreCase)) &&
            !index.Search("thunder", null, null, null).Intersect(candidates).Any(),
            "semantic search broadens positive terms, keeps exclusions and skips private recordings");
        var coast = index.Search("WATRWave", "Sonniss GDC 2026", "WATER", "long").First();
        var root = Directory.CreateTempSubdirectory("numa-foley-");
        try
        {
            await using var host = new StudioReviewHost(root, index);
            using var manuscript = new MemoryStream(Encoding.UTF8.GetBytes("# Harbor\n\n## Dusk\n\nThe wind lifted the sail."));
            var project = await host.Workspace.ImportAsync(
                new FormFile(manuscript, 0, manuscript.Length, "file", "harbor.md"), default);
            var route = "/Sounds?packs=true&id=" + project.Id;
            var page = await host.GetAsync(route + "&search=WATRWave&kind=long");
            Check.That(page.Contains(coast.Id) && page.Contains("Assign to book"), "local UCS search and assignment");
            Check.That(page.Contains("Conversion history") && index.Clips.Select(c => c.Archive)
                .Distinct().All(name => page.Contains(name)), "history covers every archive even during a search");
            var token = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
            var cookie = string.Join("; ", host.Headers.SetCookie.Select(header => header!.Split(';')[0]));
            using var form = new FormUrlEncodedContent(new Dictionary<string,string>
            {
                ["__RequestVerificationToken"] = token, ["clipId"] = coast.Id, ["cue"] = "coast",
                ["projectUse"] = "true"
            });
            await host.SendAsync(route + "&handler=Assign", 302, form, cookie);
            Check.That(host.Workspace.Recordings(host.Workspace.Project(project.Id)).Files.Single().Name == "coast.mp3",
                "assign a long local recording to a draft without PostgreSQL");
            var sample = await host.SendAsync("/Sounds?handler=Listen&clipId=" + coast.Id, 206, range:"bytes=0-2");
            Check.That(sample == "ID3", "range preview of the imported MP3");
            await host.GetAsync("/Sounds?handler=Listen&clipId=not-an-id", 404);
            var excerpts = await host.GetAsync(route + "&kind=take");
            Check.That(excerpts.Contains("Full recording"), "preview an excerpt alongside its source");
            await CheckDraftMatchesAsync(host, index);
            Console.WriteLine($"Verified {index.Clips.Count} playback files, UCS search, range preview and offline draft assignment.");
        }
        finally { root.Delete(true); }
    }

    private static async Task CheckDraftMatchesAsync(StudioReviewHost host, FoleyPackIndex index)
    {
        var book = new BookEdition
        {
            Id = "boat", Edition = "1.0", Title = "The boat", Description = "A return journey.", Author = "Writer",
            FormatVersion = 13, Cover = "cover.png", StartScene = "pier", IncidentalPolicy = new(),
            NarrativeStyle = new() { Tense = "Past", Perspective = "First person", Tone = "Quiet" },
            Scenes = [
                new() { Id = "pier", Title = "Dock", Location = "Pier", Chapter = 1, Ambience = "wind",
                    Passage = "I raised the pennant above the dock.",
                    Actions = [new() { Id = "leave", Label = "Leave the dock", Passage = "I pulled away.", To = "end" }] },
                new() { Id = "end", Title = "Home", Location = "Home", Chapter = 2, Passage = "I arrived.", Ending = true }
            ]
        };
        var project = new StudioProject(Guid.NewGuid(), book.Title, book.Author, book.Id, book.Edition, "", "",
            "boat.md", 1, 2, 2, DateTimeOffset.UtcNow, Build: Guid.NewGuid().ToString("N"));
        var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(host.Workspace.BuildPath(project), book);
        book = catalog.Current(project.BookId).Book;
        await File.WriteAllBytesAsync(Path.Combine(host.Workspace.Folder(project.Id), "project.json"),
            JsonSerializer.SerializeToUtf8Bytes(project, StudioWorkspace.Json));
        var needs = SoundDirector.ImportNeeds(book, default);
        var occupied = new HashSet<StoryRecording>();
        var match = FoleyLibraryIndex.SuggestForDraft(index.Clips, book, needs, occupied, default)
            .First(s => s.Cue == "wind" && index.Find(s.ClipId) is { SharedEligible: false, IsTake: false });
        var clip = index.Find(match.ClipId)!;
        var page = await host.GetAsync($"/Sounds?packs=true&id={project.Id}&kind=draft&source={Uri.EscapeDataString(clip.Pack)}");
        Check.That(page.Contains(match.ClipId) && page.Contains("Chapter 1") && page.Contains("name=\"projectUse\"") &&
            page.Contains("value=\"wind\"") && host.Workspace.Recordings(project).Files.Count == 0,
            "Studio suggests a private recording for an unrelated draft and requires explicit production use");
        occupied.Add(new("wind", 1));
        Check.That(FoleyLibraryIndex.SuggestForDraft([clip], book, needs, occupied, default).Count == 0 &&
            FoleyLibraryIndex.SuggestForDraft([clip with { IsTake = true, Take = 1 }], book, needs,
                new HashSet<StoryRecording>(), default).Count == 0, "protect prepared cues and skip detected excerpts");
    }
}
