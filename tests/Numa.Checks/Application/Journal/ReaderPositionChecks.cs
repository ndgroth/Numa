using Numa.Web.Services;

namespace Numa.Checks;

internal sealed partial class PrivateReadingFixture : IReadingPositionStore
{
    private readonly Dictionary<(string Owner,Guid Reading),SavedPlace> places=[];
    public Task<SavedPlace?> ReadPlaceAsync(string owner,Guid reading,CancellationToken token)=>
        Task.FromResult(places.GetValueOrDefault((owner,reading)));

    public async Task<SavedPlace> WritePlaceAsync(string owner,Guid reading,int revision,Guid expected,
        ReaderPoint point,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var row=await GetAsync(owner,reading);
        if (row.Revision!=revision || (places.GetValueOrDefault((owner,reading))?.Version ?? Guid.Empty)!=expected)
            throw new InvalidOperationException("Stale position.");
        return places[(owner,reading)]=new(Guid.NewGuid(),DateTimeOffset.UtcNow,point);
    }

    public Task ClearPlaceAsync(string owner,Guid reading,Guid expected,CancellationToken token)
    {
        if (places.GetValueOrDefault((owner,reading))?.Version!=expected) throw new InvalidOperationException("Stale position.");
        places.Remove((owner,reading));
        return Task.CompletedTask;
    }
}

internal static class ReaderPositionChecks
{
    internal static async Task RunAsync()
    {
        var store=new PrivateReadingFixture();
        var a=await store.LibraryAsync();
        var b=await store.LibraryAsync();
        var first=await a.StartAsync("cabins");
        var other=await a.StartAsync("cabins");
        Check.That(await a.PlaceAsync(first)==null,"A passive view opted in automatically.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>a.SavePlaceAsync(first,0,3,false,Guid.Empty),
            "An absent opt-in was inferred from a page gesture.");
        var saved=await a.SavePlaceAsync(first,0,3,false,Guid.Empty,true);
        var reloaded=await b.GetAsync(first.Id);
        Check.That(await b.PlaceAsync(reloaded)==saved && await a.PlaceAsync(other)==null &&
            ReaderLibrary.Reminder(reloaded,saved) is {Context:"A wooden chair",Word:3,Listening:false} &&
            ReaderLibrary.Reminder(other,saved)==null &&
            ReaderLibrary.Reminder(first with {ViewpointId="someone"},saved)==null,
            "The saved position lost its context or crossed readings/viewpoints.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>a.SavePlaceAsync(first,0,999,false,saved.Version),
            "An offset outside this passage was accepted.");
        var heard=await b.SavePlaceAsync(reloaded,0,4,true,saved.Version);
        await Check.ThrowsAsync<InvalidOperationException>(()=>a.SavePlaceAsync(first,0,2,false,saved.Version),
            "A stale tab overwrote the current listening position.");
        Check.That(ReaderLibrary.Reminder(first,heard) is {Word:4,Listening:true,Context:"A wooden chair stood"} &&
            (await a.GetAsync(first.Id)).Revision==first.Revision,"Listening changed a story decision or revision.");
        var end=await a.WithSnapshot(first).ChooseAsync(first.Id,first.Revision,"close",first.SubmissionId);
        Check.That((await b.PlaceAsync(end))?.Point==null && ReaderLibrary.Reminder(end,heard)==null,
            "A superseded page was offered as a current position.");
        await a.ClearPlaceAsync(end,heard.Version);
        await Check.ThrowsAsync<InvalidOperationException>(()=>b.SavePlaceAsync(end,0,1,false,heard.Version),
            "A revoked position was recreated by another tab.");
        Check.That(await b.PlaceAsync(end)==null,"A removed position remained visible.");
        store.PasswordVersion++;
        await Check.ThrowsAsync<InvalidOperationException>(()=>a.PlaceAsync(end),
            "An expired login could read synced positions.");
        Console.WriteLine("Passed explicit cross-device position consent, reading/listening, stale tabs, scope changes and withdrawal.");
    }
}
