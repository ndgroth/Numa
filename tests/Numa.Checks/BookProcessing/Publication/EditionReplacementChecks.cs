using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Two real packages of the same book, a disposable workspace and an empty test database.
internal static class EditionReplacementChecks
{
    internal static async Task RunAsync(int port, string previous, string current, string description)
    {
        var connection = $"Host=127.0.0.1;Port={port};Database=numa_reader_test;Username=numa_reader_app";
        var root = Directory.CreateTempSubdirectory("numa-editions-");
        try
        {
            using var config = new ConfigurationManager();
            config["Numa:Data:Path"] = root.FullName;
            config["Numa:Ai:Tasks:SoundEffects:Enabled"] = "true";
            config["Numa:Ai:Tasks:SoundEffects:ApiKey"] = "test";
            await using var db = new PostgresReadingStore(connection,config);
            await db.InitializeCatalogAsync();
            Check.That(await db.CatalogCountAsync()==0,"start with an empty disposable Numa database");
            await SoundBudgetChecks.RunAsync();
            await SoundBudgetChecks.CheckPostgresAsync(db,connection);
            var old = BookCatalog.LoadEditionFolder(previous).Edition;
            var book = BookCatalog.LoadEditionFolder(current).Edition;
            var id = book.Book.Id;
            Check.That(id==old.Book.Id && Version.Parse(old.Book.Edition)<Version.Parse(book.Book.Edition),
                "select successive editions of one book");
            await db.PublishEditionAsync(previous);
            const string owner = "edition-check";
            var save = PreviewNavigation.Open(old,old.StartReading(PovChoices.PickerScenario(old.Book)));
            var previousReading=await db.WriteAsync(owner,old,save,null);
            await ChapterPlanStorageChecks.RunAsync(db,connection,owner,previousReading);
            if (old.SharedStories.FirstOrDefault() is { } story)
                await db.StartSharedAsync(owner,old,story,0,false,default);
            await db.ImportCatalogAsync(current);
            await Check.ThrowsAsync<KeyNotFoundException>(() => db.GetAsync(owner,save.State.Id),"retire the previous reading");
            await ChapterPlanStorageChecks.CheckDeletedAsync(connection,save.State.Id);
            Check.That((await db.SharedShelfAsync(owner,default)).Count==0 && await db.CatalogCountAsync()==1 &&
                (await db.LoadTitleAsync(id)).Single().Digest==book.Digest,"retire shared sessions and the old package");
            var active = Directory.GetDirectories(Path.Combine(root.FullName,"books",id)).Single();
            Check.That(BookCatalog.LoadEditionFolder(active).Edition.Digest==book.Digest,"rebuild just the published edition");
            var latest = PreviewNavigation.Open(book,book.StartReading(PovChoices.PickerScenario(book.Book)));
            await db.WriteAsync(owner,book,latest,null);
            await Check.ThrowsAsync<InvalidOperationException>(() => db.PublishEditionAsync(previous),"reject a stale package");
            await db.PublishEditionAsync(current);
            Check.That((await db.GetAsync(owner,latest.State.Id)).Save.EditionDigest==book.Digest,
                "an identical publication preserves current readings");
            Console.WriteLine($"Passed {book.Book.Title} {old.Book.Edition} to {book.Book.Edition} replacement, " +
                "downgrade protection, current reading and package recovery.");
            await CheckEffectsAsync(db,config,book,description,current);
        }
        finally { root.Delete(recursive:true); }
    }

    private static async Task CheckEffectsAsync(PostgresReadingStore db,IConfiguration config,PublishedBook book,string description,string current)
    {
        var frames = (from scene in book.Book.Scenes
                      from sound in scene.PassageSounds ?? []
                      where sound.Design?.Description==description
                      let text = scene.Passage.Substring(sound.Start,sound.Length)
                      select new SoundFrame(scene.Location,scene.Title,text,null,[],[],[],null,false)
                      {
                          Chapter=scene.Chapter, Anchors=[new("custom:0",sound.Cue,0,text,sound.Design)]
                      }).DistinctBy(f=>f.Chapter).Take(2).ToArray();
        Check.That(frames.Length==2,"select an authored once-only effect repeated across two chapters");
        using var remote = new EffectsHttp();
        using var effects = new ContextSoundEffects(remote,config,db,db,db);
        using var library = new OpenSoundLibrary(remote,enabled:false);
        using var director = new SoundDirector();
        var catalogue = new SoundCatalogue(effects,db);
        var cost = SoundBudget.Estimate(4);
        await db.SetBudgetAsync(cost,default);
        var clips = await Task.WhenAll(catalogue.GenerateAsync(description,4,false,default),
            catalogue.GenerateAsync(description.ToUpperInvariant(),4,false,default));
        var take = clips[0];
        Check.That(!take.Approved && clips[1].Id==take.Id && remote.Calls==1,"one render for concurrent Studio requests");
        await Check.ThrowsAsync<InvalidOperationException>(() => catalogue.ApprovedAudioAsync(take.Id,default),
            "candidates cannot be assigned");
        async Task<bool> Hears(SoundFrame frame) =>
            (await SoundPlayback.BaselineAsync(frame,director,library,default,generated:effects))
                .Layers.Any(layer=>layer.Files.Contains(take.Url));
        Check.That(!await Hears(frames[0]),"a candidate does not change reader playback");
        await catalogue.ApproveAsync(take.Id,default);
        Check.That(await Hears(frames[0]) && await Hears(frames[1]) &&
            (await catalogue.ListAsync(description,true,0,10,default)).Single().Id==take.Id &&
            (await catalogue.ApprovedAudioAsync(take.Id,default)).Length>12,"approved audio plays in both matching chapters");
        await Check.ThrowsAsync<InvalidOperationException>(() => catalogue.GenerateAsync(description,4,true,default),
            "a loop cannot silently reuse a one-shot");
        await Check.ThrowsAsync<InvalidOperationException>(() => catalogue.GenerateAsync(description,2,false,default),
            "a different duration needs a separate budget");
        Check.That(remote.Calls==1 && (await db.GetBudgetAsync(default)).Spent==cost,"replay and rejected requests incur no cost");
        await SoundPerformanceChecks.RunAsync(db,book,take);
        await SoundSearchChecks.RunAsync(catalogue,db,book,take);
        await FoleyImportChecks.RunAsync(db,book);
        FoleySelectionChecks.Run(book);
        await db.SetBudgetAsync(null,default);
        config["Numa:Ai:Tasks:SoundEffects:MaximumNewPerImport"]="2";
        var importer=new FoleyImporter(new(db,catalogue),db,config,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<FoleyImporter>.Instance);
        var dry=await importer.PlanAsync(book,false,default);
        var before=remote.Calls;
        Check.That(dry.Missing.Count>=2 && dry.Rendered==0 && before==1,"a dry run leaves every gap uncharged");
        await db.ImportCatalogAsync(current,prepare:importer.PublishedAsync);
        var filled=await importer.PlanAsync(book,false,default);
        Check.That(remote.Calls==before+2 && filled.Preserved.Count>dry.Preserved.Count &&
            filled.Missing.Count==dry.Missing.Count-2 && filled.Additions.Count==0,
            "a real catalogue import renders a bounded batch and reuses the placements on preview");
        await db.PublishEditionAsync(current,prepare:importer.LibraryOnlyAsync);
        var repeated=await db.InventoryAsync(book,default);
        Check.That(remote.Calls==before+2 && repeated.Existing.Count==filled.Preserved.Count &&
            repeated.Clips.Count(c=>c.Keywords.Contains("automatic",StringComparison.Ordinal))==2,
            "a library-only publication leaves the same approved takes attached");
        Console.WriteLine($"Passed {book.Book.Title} automatic import, bounded generation, and replay.");
        Console.WriteLine($"Passed Studio generation, review and reuse in {book.Book.Title} chapters {frames[0].Chapter} and {frames[1].Chapter}.");
    }

    private sealed class EffectsHttp : HttpMessageHandler, IHttpClientFactory
    {
        internal int Calls { get; private set; }
        public HttpClient CreateClient(string name) => new(this,disposeHandler:false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Check.That(request.RequestUri!.Host=="api.elevenlabs.io" && request.Headers.GetValues("xi-api-key").Single()=="test" &&
                json.RootElement.GetProperty("model_id").GetString()==ContextSoundEffects.DefaultModel,"Studio requests one ElevenLabs take");
            Calls++;
            var audio = new StreamContent(SoundPlayback.OpenBundled("hotair-1.mp3")!);
            audio.Headers.ContentType = new("audio/mpeg");
            return new(HttpStatusCode.OK) { Content=audio };
        }
    }
}
