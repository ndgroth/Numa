using System.IO.Compression;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Numa.BookStudio;

namespace Numa.Checks;

internal static class ApprovedArtworkChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-approved-artwork-");
        try
        {
            await VerifyAsync(root.FullName);
            await SoundReviewChecks.RunAsync(root.FullName, Path.Combine(root.FullName, ApprovedArtwork.InputName));
            await CastAsync(root.FullName);
        }
        finally { root.Delete(recursive: true); }
    }

    private static async Task VerifyAsync(string target)
    {
        Directory.CreateDirectory(Path.Combine(target, "assets"));
        await File.WriteAllTextAsync(Path.Combine(target, "book.json"), """
            {"formatVersion": 30, "cover": "original.png", "characters": [{"id":"mara","name":"Mara Vale"}],
             "scenes": [
                {"id":"source-one","chapter":1,"viewpointId":"source-narrator","passage":"The gate\n\nwas ajar. The house\u00adsitter carried a note."},
                {"id":"mara-one","chapter":1,"viewpointId":"mara","passage":"The gate was ajar. The bell rang. The bell rang."},
                {"id":"mara-two","chapter":2,"viewpointId":"mara","passage":"The gate was ajar."},
                {"id":"mara-end","chapter":2,"viewpointId":"mara","ending":true,"passage":"She tucked the key away."},
                {"id":"garden","chapter":1,"viewpointId":"mara","historyScope":"walk","passage":"The gate was ajar."}]}
            """);
        await using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            await using (var manifest = zip.CreateEntry("artwork.json").Open())
                await JsonSerializer.SerializeAsync(manifest, new { version = 1, pictures = new object[]
                {
                    new { file = "opening.png", chapter = 1 },
                    new { file = "gate.png", chapter = 1, afterText = "The gate was ajar.", alt = "A gate", side = "center" },
                    new { file = "mara.png", chapter = 1, viewpoint = "Mara Vale", afterText = "The gate was ajar.", alt = "The same gate" },
                    new { file = "other.png", chapter = 2, afterText = "The gate was ajar.", alt = "An unapproved view" },
                    new { file = "bell.png", chapter = 1, viewpoint = "mara", afterText = "The bell rang.", alt = "A bell" },
                    new { file = "note.png", chapter = 1, afterText = "The house-sitter carried a note.", alt = "A note" },
                    new { file = "key.png", chapter = 2, viewpoint = "mara", afterText = "She tucked the key away.", alt = "A key" },
                    new { file = "gate.png", chapter = 1, viewpoint = "mara", sceneIds = new[]{"garden"}, afterText = "The gate was ajar.", alt = "The gate from the garden" },
                }});
            using var png = new MemoryStream();
            new StbImageWriteSharp.ImageWriter().WritePng(new byte[3], 1, 1, StbImageWriteSharp.ColorComponents.RedGreenBlue, png);
            foreach (var name in new[] {"opening.png", "gate.png", "mara.png", "other.png", "bell.png", "note.png", "key.png"})
            {
                await using var entry = zip.CreateEntry(name).Open();
                await entry.WriteAsync(png.ToArray());
            }
        }
        zipBytes.Position = 0;
        var upload = new FormFile(zipBytes, 0, zipBytes.Length, "artwork", "artwork.zip");
        await ApprovedArtwork.StageAsync(upload, target, default);
        var results = await ApprovedArtwork.ApplyAsync(Path.Combine(target, ApprovedArtwork.InputName), target, default);
        Check.That(results.Select(row => row.Scene).SequenceEqual(new string?[] {"source-one", "source-one", "mara-one", null, null, "source-one", "mara-end", "garden"}),
            "approved artwork requires a unique anchor and explicitly targets an alternate history");
        using var book = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(target, "book.json")));
        var narrator = book.RootElement.GetProperty("scenes")[0];
        Check.That(narrator.GetProperty("image").GetString() == "approved-opening.png" &&
            narrator.GetProperty("insets")[0].GetProperty("afterText").GetString() == "The gate\n\nwas ajar." &&
            narrator.GetProperty("insets")[0].GetProperty("side").GetString() == "center" &&
            narrator.GetProperty("insets")[1].GetProperty("side").GetString() == "right" &&
            narrator.GetProperty("insets")[1].GetProperty("afterText").GetString() == "The house\u00adsitter carried a note." &&
            !File.Exists(Path.Combine(target,"assets","approved-other.png")) &&
            !File.Exists(Path.Combine(target,"assets","approved-bell.png")),
            "the compiled edition preserves the selected passage text and excludes unmatched images");
    }

    private static async Task CastAsync(string target)
    {
        await using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, leaveOpen:true))
        {
            await using (var manifest = zip.CreateEntry("cast.json").Open())
                await JsonSerializer.SerializeAsync(manifest, new
                {
                    version = 1, characters = new[] { new
                    {
                        profile = "mara/profile.md", aliases = new[] {"Mara"},
                        portraits = new[] { new { file = "mara/early.png", fromChapter = 1, toChapter = 1 },
                            new { file = "mara/later.png", fromChapter = 2, toChapter = 3 } }
                    }}
                });
            await using (var text = new StreamWriter(zip.CreateEntry("mara/profile.md").Open()))
                await text.WriteAsync("# Mara Vale\n\n## Motivation\nShe hid the key.");
            byte color = 0;
            foreach (var name in new[] {"early", "later", "private"})
            {
                using var png = new MemoryStream();
                new StbImageWriteSharp.ImageWriter().WritePng(new byte[] {color++,0,0}, 1, 1,
                    StbImageWriteSharp.ColorComponents.RedGreenBlue, png);
                await using var file = zip.CreateEntry($"mara/{name}.png").Open();
                await file.WriteAsync(png.ToArray());
            }
        }
        zipBytes.Position = 0;
        var digest = await CastPackage.StageAsync(new FormFile(zipBytes, 0, zipBytes.Length, "castPackage", "cast.zip"), target, default);
        var path = Path.Combine(target, "cast.zip");
        var package = await CastPackage.LoadAsync(path, digest, default);
        var source = new ImportedBook("test.pdf","test",1,[new(1,"Gate",[new("gate",1,1,"Mara opened the gate. Mara Vale spoke.")])],[]);
        package.WriteIdentities(target, source, default);
        var register = FullBookCompiler.ReadCastIdentities(target, source);
        var draft = FullBookCompiler.CreateDraft(source, new("Gate","Writer","",["Mara","Mara Vale"],false),register:register);
        var person = package.BindProfiles(draft).Cast.Single(c => c.Id != FullBookCompiler.BaselineId);
        Check.That(person.Name == "Mara Vale" && person.Aliases.Contains("Mara") && person.Motivation == "She hid the key.",
            "a chapter citation merges explicit names and the author profile supplies the private motivation");
        await package.ApplyAsync(target,default);
        var raw = await File.ReadAllTextAsync(Path.Combine(target,"book.json"));
        using var book = JsonDocument.Parse(raw);
        var scenes = book.RootElement.GetProperty("scenes");
        Check.That(!raw.Contains("hid the key") && !book.RootElement.GetProperty("characters")[0].TryGetProperty("portrait",out _) &&
            scenes[1].GetProperty("viewpointPortrait").GetString() != scenes[2].GetProperty("viewpointPortrait").GetString() &&
            !scenes[4].TryGetProperty("viewpointPortrait",out _) &&
            Directory.GetFiles(Path.Combine(target,"assets"), "cast-*.png").Length == 2 &&
            Directory.GetFiles(Path.Combine(target,"authoring","cast"),"*.png").Length == 3,
            "only approved appearances reach the reader, and the author archive retains every reference");
        await Check.ThrowsAsync<InvalidDataException>(() => CastPackage.LoadAsync(path,"wrong",default),
            "the original cast package is hash checked on resume");
    }
}
