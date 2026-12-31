using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PersonalReadingChecks
{
    private sealed class Store : MemoryStore, IPersonalPredictionStore
    {
        private readonly Dictionary<(string Owner,Guid Reading),(int Revision,byte[] Bytes)> models=[];
        internal bool RejectSave { get; set; }
        internal bool Unavailable { get; set; }
        internal int Writes { get; private set; }

        public override Task<StoredRun> WriteAsync(string owner,PublishedBook book,SavedRun save,int? expected,
            CancellationToken token=default) => RejectSave
            ? throw new InvalidOperationException("Simulated failure at the final write.")
            : base.WriteAsync(owner,book,save,expected,token);

        public async Task<StoredPersonalPredictions?> PersonalPredictionsAsync(string owner,Guid readingId,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Unavailable) throw new IOException("Personal store unavailable.");
            var owned=(await ListAsync(owner)).Select(r=>r.Id).ToHashSet();
            if (!owned.Remove(readingId)) return null;
            bool known=models.TryGetValue((owner,readingId),out var saved);
            return new(known?saved.Revision:-1,known?saved.Bytes:null,
                models.Where(m=>m.Key.Owner==owner && owned.Contains(m.Key.Reading)).Select(m=>m.Value.Bytes).ToArray());
        }

        public async Task<bool> SavePersonalPredictionsAsync(string owner,Guid readingId,int revision,
            int expectedRevision,byte[] model,CancellationToken token)
        {
            if ((await PersonalPredictionsAsync(owner,readingId,token))?.Revision!=expectedRevision ||
                revision<=expectedRevision || revision>(await GetAsync(owner,readingId)).Revision) return false;
            models[(owner,readingId)]=(revision,model.ToArray());
            Writes++;
            return true;
        }
    }

    internal static async Task RunAsync()
    {
        const string owner="adaptive-owner";
        var catalog=PrefetchPredictionChecks.CreateCatalog();
        var book=catalog.Latest.Single().Book;
        var store=new Store();
        var provider=new PrefetchPredictionChecks.Local();
        var predictions=new ReadingPredictions(store);
        async Task<ReaderLibrary> Library(BookCatalog source,string reader)
        {
            var identity=await store.BookOwnerAsync(reader,source.Latest.Single().Book.Id);
            var credits=new AiCreditAccess(new ReadingGenerationChecks.Meter(),predictions:predictions);
            return new(source,store,identity,new(provider),new(provider,credits),credits);
        }
        var library=await Library(catalog,owner);
        Task<ReadingView> Choose(ReadingView v) =>
            library.WithSnapshot(v).ChooseAsync(v.Id,v.Revision,"listen",v.SubmissionId);
        static Task<ReadingView> Adaptive(ReaderLibrary reader,ReadingView v) =>
            reader.WithSnapshot(v).SetReadingPreferenceAsync(v.Id,v.Revision,ReaderPreference.Adaptive);
        int Choices() => predictions.Drain().Select(PredictionFiles.DecodeBatch)
            .Count(b=>b.Rows[0].Task==PredictionTask.Choice);

        var standard=await library.StartAsync(book.Id);
        var active=await Adaptive(library,await Choose(standard));
        await predictions.FlushPersonalAsync(default);
        Check.That(store.Writes==0 && Choices()==1,"A Standard choice must train only the shared model.");
        var stale=active;
        active=await library.BookmarkAsync(active.Id,active.Revision);
        await Check.ThrowsAsync<InvalidOperationException>(()=>Choose(stale),"A stale page committed a turn.");
        store.RejectSave=true;
        await Check.ThrowsAsync<InvalidOperationException>(()=>Choose(active),"A failed write appeared successful.");
        store.RejectSave=false;
        await predictions.FlushPersonalAsync(default);
        Check.That(store.Writes==0 && Choices()==0,"An uncommitted turn contributed training evidence.");

        var first=active;
        active=await Choose(first);
        await Choose(first);
        store.Unavailable=true;
        await Check.ThrowsAsync<IOException>(()=>predictions.FlushPersonalAsync(default),
            "The failed private write was reported as successful.");
        store.Unavailable=false;
        await predictions.FlushPersonalAsync(default);
        var saved=await store.PersonalPredictionsAsync(owner,active.Id,default);
        Check.That(store.Writes==1 && Choices()==1 && saved is { Model.Length:>0 } && saved.Revision==active.Revision,
            "The committed choice and its replay must produce one model at the new storage revision.");

        // The global model has no fitted weights. Only the persisted, confirmed
        // Adaptive choices can produce a learned score after restarting the host.
        float[] listen=[0,.5f,0,.5f,0,0,0,1,0,0];
        async Task<bool> Learned(string reader,ReadingView view) =>
            (await predictions.ForReadingAsync(reader,view.Snapshot!.Save.State))
                .Ask(PredictionTask.Choice,listen,.5).Learned;
        for (int i=1;i<ReaderPattern.MinimumDecisions-1;i++) active=await Choose(active);
        await predictions.FlushPersonalAsync(default);
        Check.That(!await Learned(owner,active),"Standard choices or replays counted toward private qualification.");
        predictions=new ReadingPredictions(store);
        library=await Library(catalog,owner);
        active=await Choose(await library.GetAsync(active.Id));
        await predictions.FlushPersonalAsync(default);
        predictions=new ReadingPredictions(store);
        Check.That(await Learned(owner,active) && !await Learned(owner,standard) &&
            !await Learned("another-owner",active) && !predictions.Current.Ask(PredictionTask.Choice,listen,.5).Learned,
            "Personal evidence did not survive restart or crossed owner, mode or global boundaries.");

        var other=ProviderAccountingChecks.CreateCatalog();
        var second=await Library(other,owner);
        var otherBook=other.Latest.Single().Book.Id;
        var fresh=await Adaptive(second,await second.StartAsync(otherBook));
        var stranger=await Library(other,"another-owner");
        var unrelated=await Adaptive(stranger,await stranger.StartAsync(otherBook));
        Check.That(await Learned(owner,fresh) && !await Learned("another-owner",unrelated) && provider.Calls==0,
            "Reader preferences must transfer across books only within one owner, without provider calls.");
        var details=await predictions.InfluenceAsync(owner,active.Snapshot!.Save.State,default);
        var own=details.Single(d=>d.Task=="Choice");
        var transferred=(await predictions.InfluenceAsync(owner,fresh.Snapshot!.Save.State,default))
            .Single(d=>d.Task=="Choice");
        Check.That(own is {ReadingSamples:8,ReaderSamples:0,ReadingWeight:>0,ReaderWeight:0} &&
            transferred is {ReadingSamples:0,ReaderSamples:8,ReadingWeight:0,ReaderWeight:>0} &&
            details.Single(d=>d.Task=="CharacterMotivation").ReaderSamples==null &&
            (await predictions.InfluenceAsync("another-owner",active.Snapshot.Save.State,default)).Count==0,
            "The observatory disclosed another owner or double-counted the current reading.");
        var ranks=await predictions.ShelfInterestsAsync(owner,active.Id,default);
        Check.That(ranks is {Length:14} && ReadingInterests.Affinity(ranks,["Mystery"])>
            ReadingInterests.Affinity(ranks,["Adventure"]) &&
            await predictions.ShelfInterestsAsync("another-owner",active.Id,default)==null,
            "The shelf failed to distinguish observed exploration from moving on or leaked to a different owner.");
        library=await Library(catalog,owner);
        active=await Choose(active);
        await predictions.FlushPersonalAsync(default);
        var measured=(await predictions.InfluenceAsync(owner,active.Snapshot!.Save.State,default)).Single(x=>x.Task=="Choice");
        Check.That(measured is {Comparisons:1,GeneralError:>=0,ReadingError:>=0} &&
            measured.GeneralError==measured.ReaderError && measured.ReadingSamples==9,
            "The prospective test needs one comparison before learning from the ninth decision.");
        store.Unavailable=true;
        Check.That(!await Learned(owner,active),"A failed lookup leaked a cached personal prediction.");
        store.Unavailable=false;
        await library.DeleteAsync(active.Id);
        Check.That(!await Learned(owner,fresh) && !await Learned(owner,active) &&
            await predictions.ShelfInterestsAsync(owner,fresh.Id,default)==null,
            "A deleted reading still contributed private evidence after its stored model became unavailable.");
        Console.WriteLine("Passed Adaptive learning through saved choices, restart, cross-book transfer and owner isolation.");
    }
}
