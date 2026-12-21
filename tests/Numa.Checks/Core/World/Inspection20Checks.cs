using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class Inspection20Checks
{
    internal static async Task RunAsync()
    {
        var root = Path.Combine(Program.FindBooks(),"the-last-beacon");
        var copy = Directory.CreateTempSubdirectory("numa-inspection-");
        try
        {
            var result = await EditionUpgrade.CreateAsync(Path.Combine(root,"1.2.1"),copy.FullName,"2.6.0",
                reanalyse:true,proposalsFile:Path.Combine(root,"adaptations","1.2.1-format20.json"));
            var package = StoryPackage.Load(result.Directory);
            var catalog = new BookCatalog(result.Directory);
            var beacon = catalog.Current("the-last-beacon");
            var book = beacon.Book;
            Check.That(book.FormatVersion==20,"A reviewed inspection has a format 20 package.");
            var counter = beacon.Scene("counter");
            const string inspect = "look-under-tin", trip = "go-back-for-tin";
            var start = PreviewNavigation.Open(beacon,package.StartReading());
            async Task<SavedRun> Play(SavedRun saved,params string[] steps)
            {
                foreach (var step in steps)
                    saved=await PreviewNavigation.AdvanceAsync(beacon,saved,null,step,()=>null);
                return saved;
            }

            var reply = await Play(start,"give-time","start-ferry-note","leave-ferry-note","follow-bea",
                "wait 1 minute","open-ferry-note","read-ferry-note","return-ferry-note");
            var yes = await Play(reply,"leave-letter","wait 1 minute");
            var no = await Play(reply,"keep-letter","wait 1 minute");
            Check.That(yes.Moments[^1].Menu!.SequenceEqual(no.Moments[^1].Menu!) &&
                StoryEngine.Available(book,yes.State).Select(a=>a.Label)
                    .SequenceEqual(StoryEngine.Available(book,no.State).Select(a=>a.Label)) &&
                StoryEngine.ResolveCustom(book,no.State,"Go back for the lunch tin")==trip,
                "The travel menu and typed request do not reveal a private envelope.");
            foreach (var route in new[] { yes,no })
            {
                var arrived=await Play(route,trip);
                Check.That(arrived.State.SceneId==counter.Id && !arrived.Moments[^1].Text.Contains("an envelope") &&
                    StoryEngine.ResolveCustom(book,arrived.State,"Look underneath the tin.")==inspect,
                    "The trip reaches the counter before a check.");
                var read=await Play(arrived,"inspect-tin","open-ferry-reply","read-ferry-reply");
                var check=await Play(JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(read))!,
                    "Look under the tin before you board.");
                Check.That(check.State.Turns[^1].ActionId==inspect &&
                    (route==yes ? check.State.SceneId=="letter-end" && check.Moments[^1].Text.Contains("envelope beneath") :
                        check.State.SceneId=="counter" && check.Moments[^1].Text.Contains("nothing underneath")) &&
                    check.State.Minute == read.State.Minute+1,
                    "The same inspection resolves the actual result after reload.");
            }

            var observed = await Play(start,"give-time","ask-about-tin","read-fare-time","check-fare-rule","read-quay-entry");
            var corrected = await Play(observed,"check-clock");
            var independent = await Play(corrected,"check-landing-print","check-camera-clock");
            bool Conflict(SavedRun branch) => CharacterReality.Supported(counter,branch.State,"protagonist","quay-conflict");
            Check.That(Conflict(observed) && !Conflict(corrected) && Conflict(independent) &&
                !CharacterReality.Supported(counter,independent.State,"protagonist","sailing-time") &&
                !corrected.Moments[^1].Text.Contains("cannot be right"),
                "Invalidating the clock weakens a dependent conclusion until independent support arrives.");
            await ForkAsync(catalog);
            var report = await VirtualReaders.DiscoverAsync(package);
            foreach (var kind in new[] { "elapsed-work","repeat-work","hidden-outcomes","instructions","inferences" })
            {
                var path=report.Paths.First(p=>p.Steps.LastOrDefault()?.Input==kind);
                var replay=await VirtualReaders.ReplayAsync(package,report,path.Id);
                Check.That(path.Failure==null && replay.Failure==null && path.Steps.SequenceEqual(replay.Steps),
                    $"Replayed {kind} against the rebuilt edition.");
            }
        }
        finally { copy.Delete(true); }
        Console.WriteLine("Passed independent attempts, hidden outcomes, carrier instructions, alternative evidence and reader forks.");
    }

    private static async Task ForkAsync(BookCatalog catalog)
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,menus) = ProviderStub.Services(http,false);
        var store = new MemoryStore();
        var book=catalog.Current("the-last-beacon");
        var opening=PreviewNavigation.Open(book,book.StartReading(null));
        await store.WriteAsync("reader-a",book,opening,null);
        ReaderLibrary Reader() => new(catalog,store,new TestIdentity("reader-a"),writer,menus);
        var reader = Reader();
        var run = await reader.StartAsync("the-last-beacon");
        async Task Follow(params string[] steps)
        {
            foreach (var step in steps)
                run=await reader.CustomAsync(run.Id,run.Revision,step,run.SubmissionId);
        }
        await Follow("give-time","Keep working until somebody arrives, up to 2 minutes.");
        int cut = run.History[^1].Index;
        var id = run.Id;
        var minute = run.Minute;
        await Follow("Resume what I was doing.");
        Check.That(run.Minute==minute+4,"The reader completes only the last four minutes.");
        reader=Reader();
        run=await reader.ForkAsync(id,cut);
        await Follow("Resume wiping the counter.");
        Check.That(run.Minute==minute+4 && (await reader.GetAsync(id)).Minute==run.Minute,
            "An earlier job can be resumed again only on a separate fork.");
        await Follow("follow-bea");
        cut=run.History[^1].Index;
        await Follow("leave-letter","go-back-for-tin","Look under the lunch tin.");
        var ending=run.Id;
        Check.That(run.Ended,"The discovered envelope keeps the original letter ending.");
        run=await reader.ForkAsync(ending,cut);
        await Follow("keep-letter","go-back-for-tin","Look under the lunch tin.");
        Check.That(!run.Ended && run.Paragraphs.Any(p=>p.Contains("nothing underneath")) &&
            (await reader.GetAsync(ending)).Ended && provider.Calls==0,
            "The same observation succeeds or fails on separate saved branches with generation disabled.");
    }
}
