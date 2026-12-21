using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StudioRecordingChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-recordings-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var studio = host.Workspace;
            using var manuscript = new MemoryStream(Encoding.UTF8.GetBytes("# The quay\n\n## Dusk\n\nAri heard the rain."));
            var project = await studio.ImportAsync(new FormFile(manuscript, 0, manuscript.Length, "file", "quay.md"), default);
            var bytes = LocalReadingSpeech.Wave([0f, .1f, 0f]);
            using var wave = new MemoryStream(bytes);
            IFormFile Recording(string name) => new FormFile(wave, 0, wave.Length, "soundFiles", name);
            await studio.UpdateSoundFilesAsync(project.Id,
                [Recording("Rain.wav"), Recording("chapter-1-rain.wav"), Recording("footsteps.wav")], [], null, null, default);
            var saved = studio.Project(project.Id);
            var files = studio.Recordings(saved);
            var chapter = files.Files.Single(file => file.Scope == "Chapter 1");
            Check.That(files.Usage.StartsWith("3 of 64 files") && files.Usage.Contains("of 64 MiB") &&
                chapter.Kind == "Ambience" && files.DefaultFor(chapter) == "rain.wav" &&
                files.Files.Single(file => file.Kind == "Effect").Name == "footsteps.wav",
                "review saved usage, chapter overrides, defaults and effects");
            var plan = files.Plan([("Rain.mp3", 6500L), ("bell.wav", 302L)], ["rain.wav", "footsteps.wav"]);
            Check.That(plan.Changes is [var replace, "Add bell.wav (302 bytes)", "Remove footsteps.wav"] &&
                replace.StartsWith("Replace rain.wav with rain.mp3") &&
                plan.Retained.Single() == chapter && plan.Usage.StartsWith("3 of 64 files") &&
                studio.Project(project.Id).SoundRevision == saved.SoundRevision,
                "plan replacements once even when checked for removal and keep the saved revision in place");
            Check.Throws<InvalidDataException>(() => files.Plan([("rain.wav", 100), ("rain.mp3", 100)], []),
                "a preview rejects duplicate cue slots");
            Check.Throws<InvalidDataException>(() => files.Plan([("rain.wav", StoryRecording.MaximumBytes + 1)], []),
                "a preview applies the recording size cap");
            var coast = new SoundClip(new string('b', 64), "Quiet waves on the coast.", 620, true,
                "field recording", true, DateTime.UnixEpoch);
            var ambient = new FoleyNeed("quay", "coast:0", "coast", "Quiet waves on the coast.", 12, true);
            Check.That(new FoleyLibraryIndex([coast]).Choose(ambient) == coast &&
                new FoleyLibraryIndex([coast with { Approved = false }]).Choose(ambient) is null,
                "a short coastal cue can select a long field recording only after approval");
            var route = $"/manuscripts/{project.Id}";
            var page = await host.GetAsync(route);
            Check.That(page.Contains("Overrides rain.wav") && page.Contains("Listen to chapter-1-rain.wav") &&
                page.Contains("handler=RecordingPlan") && page.Contains("recordings.js") && page.Contains("Edition default"),
                "render private previews and the recording change form in Studio");
            var token = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
            var cookie = string.Join("; ", host.Headers.SetCookie.Select(header => header!.Split(';')[0]));
            async Task<string> PreviewAsync(int status, params (string Field, string Value)[] edits)
            {
                var fields = edits.Select(pair => KeyValuePair.Create(pair.Field, pair.Value))
                    .Append(KeyValuePair.Create("__RequestVerificationToken", token))
                    .Append(KeyValuePair.Create("expectedSounds", saved.SoundRevision!.Value.ToString()))
                    .Append(KeyValuePair.Create("expectedBuild", ""));
                using var form = new FormUrlEncodedContent(fields);
                return await host.SendAsync(route + "?handler=RecordingPlan", status, form, cookie);
            }
            var preview = await PreviewAsync(200, ("recordingNames", "rain.mp3"), ("recordingSizes", "6500"),
                ("removeSoundFiles", "footsteps.wav"));
            using var changes = JsonDocument.Parse(preview);
            Check.That(changes.RootElement.GetProperty("changes").GetArrayLength() == 2 &&
                changes.RootElement.GetProperty("usage").GetString()!.StartsWith("2 of 64 files") &&
                preview.Contains("Replace rain.wav") && preview.Contains("Remove footsteps.wav") &&
                studio.Project(project.Id).SoundRevision == saved.SoundRevision,
                "Studio accepts a metadata preview without uploading or replacing the current recordings");
            await PreviewAsync(400, ("recordingNames", "rain.wav"));
            await PreviewAsync(400, ("recordingNames", "rain.wav"), ("recordingSizes", "10"));
            await PreviewAsync(200, ("recordingNames", "rain.mp3"), ("recordingSizes", "21600000"));
            await PreviewAsync(400, ("recordingNames", "rain.mp3"),
                ("recordingSizes", (StoryRecording.MaximumBytes + 1).ToString()));
            await PreviewAsync(400, ("recordingNames", "rain.mp3"), ("recordingSizes", "24000000"),
                ("recordingNames", "wind.mp3"), ("recordingSizes", "24000000"),
                ("recordingNames", "door.mp3"), ("recordingSizes", "24000000"));
            await PreviewAsync(200, ("removeSoundFiles", "footsteps.wav"));
            var audio = $"{route}?handler=Recording&revision={saved.SoundRevision}&name=";
            var content = await host.GetAsync(audio + chapter.Name);
            Check.That(content.StartsWith("RIFF") && host.Headers.ContentType.ToString() == "audio/wav" &&
                host.Headers.AcceptRanges.ToString() == "bytes" && host.Headers.CacheControl.ToString().Contains("private"),
                "the current local recording is seekable and private");
            var sample = await host.SendAsync(audio + chapter.Name, 206, range: "bytes=8-11");
            Check.That(sample == "WAVE" && host.Headers.ContentRange.ToString() == $"bytes 8-11/{bytes.Length}",
                "a seek returns just the requested audio bytes and the complete recording length");
            await host.GetAsync(audio + "../project.json", 404);
            await host.GetAsync(audio + "door.wav", 404);
            await studio.UpdateSoundFilesAsync(project.Id, [], [chapter.Name], saved.SoundRevision, saved.Build, default);
            await PreviewAsync(409, ("removeSoundFiles", "footsteps.wav"));
            await host.GetAsync(audio + chapter.Name, 404);
            await host.GetAsync(audio + "rain.wav", 404);
            Check.That(studio.Recordings(studio.Project(project.Id)).Files.Any(file => file.Name == "rain.wav"),
                "removing a chapter override leaves the default in the new revision and expires old links");
        }
        finally { root.Delete(true); }
        Console.WriteLine("Passed Studio recording usage, cue overrides, change plans, private audio and stale links.");
    }
}
