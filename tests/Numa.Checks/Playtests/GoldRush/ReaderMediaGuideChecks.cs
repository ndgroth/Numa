using System.Security.Cryptography;
using Numa.Core;
using Numa.Web.Components;
using Numa.Web.Services;

namespace Numa.Checks;

// Project a real edition through the database reader and developer jump path
// without writing a save or changing a published package.
internal static class ReaderMediaGuideChecks
{
    internal static async Task RunAsync(string folder, string path)
    {
        var source = BookCatalog.LoadEditionFolder(folder).Edition;
        var bytes = await File.ReadAllBytesAsync(path);
        var guide = ReaderMediaGuide.Parse(bytes);
        var files = new Dictionary<string,string>(source.Assets, StringComparer.Ordinal);
        foreach (var portrait in guide.Portraits)
            files.TryAdd(portrait.File, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,portrait.File));
        var assets = files.Select(pair =>
        {
            using var input = File.OpenRead(pair.Value);
            return new StoredAssetHash(pair.Key,SHA256.HashData(input));
        }).ToArray();
        var modules = Directory.GetFiles(Path.Combine(folder,"world"),"*.json").Select(file =>
            new StoredFile(Path.GetFileName(file),File.ReadAllBytes(file))).ToArray();
        var record = new StoredEdition(source.Book.Id,source.Book.Edition,
            await File.ReadAllBytesAsync(Path.Combine(folder,"book.json")),
            await File.ReadAllBytesAsync(Path.Combine(folder,"world.json")),
            await File.ReadAllBytesAsync(Path.Combine(folder,"catalog.json")),source.Digest,modules,assets)
            { ReaderMedia=bytes };
        var catalog = new BookCatalog();
        catalog.Replace([record]);
        var edition = catalog.Current("gold-rush");
        var book = edition.Book;
        Check.That(ReaderName.Display("the cashier")=="The Cashier" &&
            ReaderName.Display("the woman at the checkout")=="The Woman at the Checkout" &&
            ReaderName.Display("Dr. Keane")=="Dr. Keane","role headings are capitalized without rewriting proper names");
        Check.That(edition.Digest == source.Digest && edition.PublicationFingerprint() == source.PublicationFingerprint(),
            "reviewed reader media leaves the edition and reading identities intact");

        const string max = "cast-9baf3a40312f";
        const string narrator = "source-narrator";
        const string house = "the-house-system";
        var chapters = book.Scenes.Where(s=>s.ViewpointId==narrator && !s.Ending).ToDictionary(s=>s.Chapter);
        Check.That(chapters.Count == 102 && chapters.Values.All(s=>s.Image!=null && edition.Assets.ContainsKey(s.Image)),
            "all Gold Rush chapters retain their published plates");
        var entries = ChapterReplay.Targets(book).ToArray();
        foreach (var scene in entries)
        {
            var actor = DialogueCast.Viewpoint(book,scene);
            if (actor?.Portrait is { } image) Check.That(edition.Assets.ContainsKey(image),"a chapter portrait resolves");
            if (scene.ViewpointId is max or house)
                Check.That(actor?.Portrait!=null,$"chapter {scene.Chapter} includes the reviewed portrait for {scene.ViewpointId}");
        }

        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,menus) = ProviderStub.Services(http,false);
        const string owner = "reader-media";
        var identity = new ChapterJumpChecks.Developer(owner);
        var store = new MemoryStore();
        var reader = new ReaderLibrary(catalog,store,identity,writer,menus);
        var jump = new ChapterJumpService(reader,store,catalog,identity);
        var start = await reader.StartAsync(book.Id,PovChoices.PickerScenario(book));
        async Task<(ReadingView View,SavedRun Save)> Jump(int chapter,string role)
        {
            var id = await jump.StartAsync(start.Id,chapter,role,default);
            var view = await reader.GetAsync(id);
            Check.That(view.Chapter==chapter && view.ViewpointId==role && view.DebugSourceId==start.Id,
                "the developer jump lands on the requested chapter and role");
            return (view,(await store.GetAsync(owner,id)).Save);
        }

        var service = guide.Portraits.Single(p=>p.Roles.Contains(max) && p.FromChapter<=24 && p.ToChapter>=24).File;
        var (maxView,maxSave) = await Jump(24,max);
        Check.That(Path.GetFileName(maxView.Viewpoint?.PortraitUrl)==service &&
            PassageLayout.AllowsArt(edition,maxSave,service,null,0), "Max has an authorized service portrait on chapter entry");
        var (text,reading) = await Jump(24,narrator);
        var lines = text.Passage.Where(b=>b.Speaker=="Max").ToArray();
        Check.That(lines.Length>0 && lines.All(b=>b.Portrait==service) &&
            PassageLayout.AllowsArt(edition,reading,service,reading.Moments.Count-1,0),
            "Max's spoken dialogue and chapter entry use the same reviewed look");
        var grille = guide.Portraits.Single(p=>p.Roles.Contains(house)).File;
        var (_,system) = await Jump(3,narrator);
        Check.That(PassageLayout.Current(book,system).Any(b=>b.Portrait==grille) &&
            PassageLayout.AllowsArt(edition,system,grille,system.Moments.Count-1,0),
            "the first house voice uses its approved portrait at the first audible line");
        Check.That(await edition.AssetBytesAsync(grille,(_,_,_,_)=>Task.FromResult<byte[]?>([1,2,3]),default) is null,
            "a substituted supplemental portrait cannot be displayed");
        foreach (var placement in guide.Plates)
        {
            var scene = edition.Scene(placement.SceneId);
            if (scene.Image != null) continue;
            var (entry,save) = await Jump(scene.Chapter,scene.ViewpointId);
            var opening=save.Moments[^1];
            Check.That(Path.GetFileName(entry.ImageUrl)==placement.File &&
                PassageLayout.AllowsArt(edition,save,placement.File,save.Moments.Count-1,0,plate:true),
                $"chapter {scene.Chapter} shows its reviewed viewpoint picture ({opening.Source} " +
                $"{opening.Text.Length} chars, link {opening.Narration}, offset {opening.SourceOffset}, file {opening.Image})");
            Check.That(PassageLayout.InsetsForPart(edition,save,0).All(i => i.File != placement.File),
                "the viewpoint picture is not repeated as an inline illustration");
            var changed = save with { Moments = [..save.Moments.Take(save.Moments.Count-1),
                save.Moments[^1] with { Text = "A different arrival." }] };
            Check.That(PassageLayout.CurrentIllustration(edition,changed)==null,
                "a changed account cannot inherit an opening picture");
        }
        foreach (var role in new[] {narrator,max})
        {
            var (view,save) = await Jump(26,role);
            var plate = chapters[26].Image!;
            var rail = new ReadingIllustration();
            rail.Show(view);
            Check.That(rail.Url?.Contains(plate,StringComparison.Ordinal)==true &&
                PassageLayout.AllowsArt(edition,save,plate,save.Moments.Count-1,0,plate:true),
                $"chapter 26 shows its reviewed desk plate on entry as {role}");
            Check.That(!PassageLayout.AllowsArt(edition,save,chapters[27].Image!,save.Moments.Count-1,0,plate:true),
                "the next chapter's plate remains private");
            if (role != max) continue;
            var walk = view.Geography!.Value!.Journeys.Single(j=>j.PlaceId=="granite-posts");
            var visit = await reader.ChooseAsync(view.Id,view.Revision,walk.ActionId,view.SubmissionId);
            var away = (await store.GetAsync(owner,visit.Id)).Save;
            Check.That(away.Moments[^1].Detour?.Visiting==true &&
                Path.GetFileName(visit.Viewpoint?.PortraitUrl)==service && visit.Portraits.Count==1 &&
                PassageLayout.AllowsArt(edition,away,service,null,0) &&
                !PassageLayout.AllowsArt(edition,away,grille,null,0),
                "a map walk carries only the current traveller's reviewed portrait");
            var stop=guide.Stops.Single(s=>s.PlaceId==walk.PlaceId);
            Check.That(Path.GetFileName(visit.ImageUrl)==stop.File &&
                PassageLayout.AllowsArt(edition,away,stop.File,away.Moments.Count-1,0,plate:true) &&
                !PassageLayout.AllowsArt(edition,away,plate,away.Moments.Count-1,0,plate:true),
                "a map walk replaces the start image with the approved landmark");
            var look=visit.Choices.Single(c=>c.Label==stop.Inspect);
            var closer=await reader.ChooseAsync(visit.Id,visit.Revision,look.Id,visit.SubmissionId);
            Check.That(closer.Minute==visit.Minute+stop.Minutes && closer.Location==visit.Location &&
                closer.Paragraphs.Contains(stop.Observation) && closer.Choices.All(c=>c.Id!=look.Id),
                "inspecting a landmark takes time, adds an observation and preserves a route home");
            var back = closer.Geography!.Value!.Journeys.Single();
            await reader.ChooseAsync(closer.Id,closer.Revision,back.ActionId,closer.SubmissionId);
            var home = (await store.GetAsync(owner,visit.Id)).Save;
            Check.That(PassageLayout.AllowsArt(edition,home,service,away.Moments.Count-1,0),
                "the traveller portrait remains available for the completed visit");
        }
        Check.That(provider.Calls==0,"chapter art and portrait navigation require no provider");
        Console.WriteLine($"Passed {chapters.Count} chapter plates and {entries.Length} chapter entries, including the house, Max and chapter 26.");
    }
}
