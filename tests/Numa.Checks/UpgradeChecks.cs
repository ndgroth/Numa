using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class UpgradeChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-upgrade-");
        try
        {
            var source = root.CreateSubdirectory("first");
            var assets = source.CreateSubdirectory("assets");
            var modules = source.CreateSubdirectory("world");
            var output = Path.Combine(root.FullName,"candidates");
            var original = Path.Combine(source.FullName,"book.json");
            await File.WriteAllTextAsync(original,"""
                {"id":"galley","edition":"1.0","title":"The galley","description":"An overnight stop.",
                 "author":"Example","cover":"cover.png","startScene":"night","allowIncidentalItems":true,
                 "scenes":[{"id":"night","location":"Kitchen","title":"Night","viewpointName":"Nori","chapter":1,
                 "passage":"Rain tapped the window. “The door slammed,” said Nori. If birds chirped, I would know.",
                 "actions":[{"id":"read-on","label":"Stay for breakfast","passage":"I stay.","to":"morning"}]}]}
                """);
            await File.WriteAllTextAsync(Path.Combine(source.FullName,"world.json"),"""{"entries":[]}""");
            await File.WriteAllTextAsync(Path.Combine(modules.FullName,"tomorrow.json"),"""
                {"entries":[],"scenes":[{"id":"morning","location":"Kitchen","title":"Morning","chapter":2,
                 "passage":"The door closed.","actions":[{"id":"finish","label":"Continue","passage":"I leave.","to":"done"}]},
                 {"id":"done","title":"The end","location":"Pier","chapter":3,"passage":"It is quiet.","ending":true}]}
                """);
            await File.WriteAllBytesAsync(Path.Combine(assets.FullName,"cover.png"),[3,5,8]);
            await File.WriteAllBytesAsync(Path.Combine(assets.FullName,"private.png"),[13]);
            await File.WriteAllTextAsync(Path.Combine(source.FullName,"catalog.json"),"""{"minimumAge":15}""");
            await File.WriteAllTextAsync(Path.Combine(source.FullName,"private.md"),"Private draft");
            var installed = new BookCatalog(source.FullName).Current("galley");
            var saved = PreviewNavigation.Open(installed,installed.StartReading(null));
            var persisted = JsonSerializer.SerializeToUtf8Bytes(saved);
            var result = await EditionUpgrade.CreateAsync(source.FullName,output,"2.0");
            var both = new BookCatalog(root.FullName);
            var previous = both.For(JsonSerializer.Deserialize<SavedRun>(persisted)!);
            var current = both.Current("galley");
            using var rules = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(result.Directory,"authoring","upgrade-rules.json")));
            var hint = rules.RootElement.GetProperty("proposals").EnumerateArray().Single();
            Check.That(rules.RootElement.GetProperty("basis").GetString()=="proposal" &&
                hint.GetProperty("start").GetInt32()==current.Scene("night").Passage.IndexOf("If birds",StringComparison.Ordinal) &&
                current.Scene("night").World==null,"conditional language is located for review without becoming a rule");
            Check.That(previous.Book.FormatVersion==1 && previous.Digest==installed.Digest &&
                current.Book is {FormatVersion:12,Edition:"2.0"} && current.Metadata.MinimumAge==15 &&
                current.Digest!=previous.Digest,"opening an upgraded edition preserves old saves and listing restrictions");
            var scene = current.Scene("night");
            Check.That(scene.Speech is [{CharacterId:"protagonist"}] && scene.PassageSounds is [{Cue:"rain"}] &&
                current.Scene("morning").PassageSounds is [{Cue:"door"}] &&
                scene.Media?.Music is { } score && current.Scene("morning").Media?.Music==score,
                "local attribution, literal sound and repeated settings include modular scenes and exclude quoted or conditional sounds");
            var toast = new PickupIntent("toast",null);
            Check.That(IncidentalActions.IsLocallyPlausible(current.Book,scene,toast) &&
                IncidentalActions.IsProtected(current.Book,new("passport",null)) &&
                !IncidentalActions.IsLocallyPlausible(current.Book,current.Scene("done"),toast),
                "legacy incidental object permissions remain local");
            var prior = await PreviewNavigation.AdvanceAsync(previous,saved,"read-on",null,()=>null);
            var next = await PreviewNavigation.AdvanceAsync(current,PreviewNavigation.Open(current,current.StartReading(null)),
                "read-on",null,()=>null);
            Check.That(prior.Moments[^1].Text==next.Moments[^1].Text && next.State.SceneId=="morning" && result.Commands>0,
                "an existing save and a new reading reach the same next scene");
            Check.That(!File.Exists(Path.Combine(result.Directory,"private.md")) &&
                !File.Exists(Path.Combine(result.Directory,"assets","private.png")) &&
                File.Exists(Path.Combine(result.Directory,"authoring","upgrade.json")) &&
                File.ReadAllBytes(Path.Combine(result.Directory,"assets","cover.png")).SequenceEqual(new byte[]{3,5,8}),
                "only referenced artwork is copied with a traceable upgrade report");
            await Check.ThrowsAsync<IOException>(()=>EditionUpgrade.CreateAsync(source.FullName,output,"2.0"),
                "a candidate cannot be replaced");
            await Check.ThrowsAsync<InvalidDataException>(()=>EditionUpgrade.CreateAsync(source.FullName,source.FullName,"3.0"),
                "candidate output cannot overlap the source");
            await Check.ThrowsAsync<InvalidDataException>(()=>EditionUpgrade.CreateAsync(source.FullName,output,"1.0"),
                "published edition numbers cannot be reused");
            File.Delete(Path.Combine(assets.FullName,"cover.png"));
            await Check.ThrowsAsync<FileNotFoundException>(()=>EditionUpgrade.CreateAsync(source.FullName,output,"3.0"),
                "a missing public image cannot create a partial edition");
            Check.That(Directory.EnumerateDirectories(Path.Combine(output,"galley")).Single()==result.Directory,
                "failed upgrades clean up staging files and retain the independent copy");
        }
        finally { root.Delete(true); }
        Console.WriteLine("Passed independent edition upgrades, retained saves, literal evidence and route parity.");
    }
}
