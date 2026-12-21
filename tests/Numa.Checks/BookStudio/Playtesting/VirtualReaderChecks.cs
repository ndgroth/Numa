using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class VirtualReaderChecks
{
    internal static async Task RunAsync(string books, BookCatalog catalog)
    {
        foreach (var id in new[] { "gold-rush", "tom-sawyer", "war-and-peace" })
        {
            if (!catalog.Latest.Any(p=>p.Book.Id==id)) continue;
            var directory = Path.Combine(books,id,catalog.Current(id).Book.Edition);
            var package = StoryPackage.Load(directory);
            var report = await VirtualReaders.RunAsync(package);
            var paths = report.Paths.ToDictionary(p=>p.Id);
            var source = paths["source"];
            Check.That(source is { Status:"passed", Note:"Reached an ending." } &&
                report.Paths.All(p=>p.Failure==null && p.Steps.Count<=384) &&
                report.Pairs is { Count:>0 } && report.Pairs.All(p=>p.Failure==null && paths.ContainsKey(p.Left) && paths.ContainsKey(p.Right)),
                $"virtual readers complete the principal route and compare independent branches in {id}");
            Check.That(paths["custom"].Status is "passed" or "skipped" && paths["custom"].Steps.All(s=>s.Kind=="custom" ||
                s.Kind=="choice" && package.Book.FindScene(s.SceneId)?.Actions.Any(a=>a.Id==s.Input && ReadingControls.PassageLink(a))==true) &&
                paths["switch"].Status=="passed" && paths["live"] is { Mode:"live", Status:"skipped" },
                $"the {id} playtest separates custom-only, viewpoint and skipped online checks");
            if (id=="gold-rush")
            {
                Check.That(paths["events"].Steps.Any(s=>s.Kind=="custom" && s.Input.StartsWith("wait ")) &&
                    source.Steps.Any(s=>package.Book.Scenes.Single(scene=>scene.Id==s.SceneId).Chapter==74),
                    "virtual readers reach the delayed gate event and the final authored chapter");
            }
            else Check.That(paths["intervention"].Steps.Any(s=>s.Kind=="intervention"),
                "complete-book virtual readers exercise actual intervention offsets");

            var wire = JsonSerializer.SerializeToUtf8Bytes(report,JsonSerializerOptions.Web);
            var saved = JsonSerializer.Deserialize<VirtualReaderReport>(wire,JsonSerializerOptions.Web)!;
            foreach (var path in saved.Paths.Where(p=>p.Status=="passed" && (p.Id!="source" || id=="gold-rush")))
            {
                var replay = await VirtualReaders.ReplayAsync(package,saved,path.Id);
                Check.That(replay.Status=="passed" && path.Steps.SequenceEqual(replay.Steps),
                    $"stable {id}/{path.Id} replay of actual turn evidence");
            }
            if (id!="gold-rush") continue;
            await Check.ThrowsAsync<InvalidDataException>(()=>VirtualReaders.ReplayAsync(package,report with { Digest="different" },"source"),
                "a changed package cannot silently replay an obsolete route");
            var altered = source with { Steps=[source.Steps[0] with { Receipt="stale" }] };
            var changed = await VirtualReaders.ReplayAsync(package,report with { Paths=[altered] },altered.Id);
            Check.That(changed.Failure is { Code:"contradiction", Turn:1 },"an unexpected difference stops replay on the affected turn");
            var sample = await VirtualReaders.SampleAsync(package,16);
            Check.That(sample.Readers==16 && sample.Commands>16 && sample.Failures==0 && sample.VirtualReaders.Paths.Count<=16,
                "a deterministic offline sweep covers multiple starting points and bounds stored traces");
            var example = sample.VirtualReaders.Paths[0];
            Check.That((await VirtualReaders.ReplayAsync(package,sample.VirtualReaders,example.Id)).Steps.SequenceEqual(example.Steps),
                "a sampled reader also has a reproducible trace");
            await Check.ThrowsAsync<OperationCanceledException>(()=>VirtualReaders.RunAsync(package,new(true)),
                "playtests honour import cancellation");
        }
        Console.WriteLine("Passed virtual paths, bounded sampling and replay on the authored edition and imported classics.");
    }
}
