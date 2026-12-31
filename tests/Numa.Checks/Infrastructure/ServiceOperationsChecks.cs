using Numa.Web.Services;

namespace Numa.Checks;

internal static class ServiceOperationsChecks
{
    private sealed class Inventory : MemoryStore,IOperationsStore
    {
        public int Reads { get; private set; }
        public Task<ServiceInventory> InventoryAsync(string administrator,int version,CancellationToken token)
        {
            Reads++;
            Check.That(administrator=="reviewer" && version==PasswordVersion,"Operations used a stale principal.");
            return Task.FromResult(new ServiceInventory(7,2,1,1,0,1,103,10,5,0,[]));
        }
    }

    internal static async Task RunAsync()
    {
        var store=new Inventory();
        ServiceOperations Service(string owner,bool signed=true)=>new(new TestIdentity(owner,registered:signed),store);
        await Check.ThrowsAsync<UnauthorizedAccessException>(()=>Service("reviewer",false).InspectAsync(default),"Guest report");
        await Check.ThrowsAsync<UnauthorizedAccessException>(()=>Service("reader").InspectAsync(default),"Ordinary account report");
        var service=Service("reviewer");
        var report=await service.InspectAsync(default);
        Check.That(store.Reads==1 && report.Inventory.CandidateBytes==103 && report.Feedback==null &&
            report.Alerts().Count()==3,"Unverified services, backlog and storage need distinct evidence.");
        store.PasswordVersion++;
        await Check.ThrowsAsync<UnauthorizedAccessException>(()=>service.InspectAsync(default),"Revoked administrator circuit");
        await Check.ThrowsAsync<OperationCanceledException>(()=>service.InspectAsync(new(true)),"Cancelled inventory");
        Check.That(store.Reads==1,"A denied or aborted request queried the service.");

        VoiceExcerpt a=new(1,"English","Elin","I'll wait until the rain has stopped.",false);
        VoiceExcerpt b=new(3,"English","Gil","I never leave the workshop before dusk.",true);
        var voices=BlindVoiceReview.Prepare([a,b,a with {Passage="Elin was here before this began."}]);
        Check.That(voices.Count==2 && voices.Contains(a) && voices.Contains(b) &&
            BlindVoiceReview.Prepare([a,b,b]).Count==0 && BlindVoiceReview.Prepare([a]).Count==0,
            "Blind responses require distinct voices, hidden attribution and unambiguous excerpts.");
        Console.WriteLine("Passed administrator authorization, password revocation, storage alerts and blind voice controls.");
    }
}
