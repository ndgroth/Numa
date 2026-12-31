using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class HostedReplayChecks
{
    private sealed class Meter : IAiCreditStore,IHostedRequestStore
    {
        private readonly HashSet<Guid> issued=[];
        internal int Charges;
        internal bool LoseAcknowledgement;
        public Task<HostedReservationStatus> ReserveHostedOnceAsync(AiCreditAccess.Authorization auth,Guid id,int amount,
            CancellationToken token)=>Task.FromResult(issued.Add(id) ? HostedReservationStatus.Reserved :
                HostedReservationStatus.AlreadyRecorded);
        public Task<HostedReconciliation> ReconcileHostedAsync(string owner,Guid readingId,CancellationToken token)=>
            Task.FromResult(new HostedReconciliation(Charges,issued.Count-Charges,0,Charges));
        public Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner,Guid operation)=>throw new NotSupportedException();
        public Task<Guid?> ReserveAiCreditsAsync(string owner,Guid operation,int max,int amount,CancellationToken token)=>
            throw new InvalidOperationException("The legacy reservation path bypassed the receipt.");
        public Task SettleAiCreditsAsync(Guid reservation,int charged,string? generation,decimal? cost)
        {
            Check.That(issued.Contains(reservation) && charged>0,"A settlement escaped its reservation.");
            Charges++;
            if (LoseAcknowledgement) throw new IOException("Fixture lost the payment acknowledgment.");
            return Task.CompletedTask;
        }
    }

    internal static async Task RunAsync()
    {
        var meter=new Meter();
        using var stub=new ProviderStub { Usage=new {prompt_tokens=80,completion_tokens=17,cost=0.0012},
            FinishReason="stop",Reply=(_,_)=>"{\"approved\":true}" };
        using var http=new HttpClient(stub);
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Numa:Ai:Enabled"]="true",["Numa:Ai:ApiKey"]="fixture",["Numa:Ai:Endpoint"]="https://numa.invalid/test"
        }).Build();
        var job=new ReadingJob("reader",Guid.NewGuid(),13,"edition",Guid.NewGuid());
        var access=new AiCreditAccess(meter);
        async Task<JsonElement?> Send(AiCreditAccess ledger,ReadingJob key,string passage)
        {
            using var work=new ReadingWork(key);
            using var auth=ledger.AuthorizeReading(key.Owner,key.Operation,100,key.ReadingId,500);
            var models=new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>
                {[StoryTask.Reasoning]=new("test/reasoning","low",null)});
            var client=new OpenRouterClient(http,config,models,NullLogger<OpenRouterClient>.Instance,
                creditAccess:ledger,creditStore:meter);
            try { return await client.AskAsync(StoryTask.Reasoning,"Check",new {passage},60); }
            catch (AiCreditsException) { return null; }
        }
        Check.That(await Send(access,job,"one")!=null && await Send(access,job,"one")!=null &&
            meter.Charges==1 && stub.Calls==1,"An exact retry did not reuse the settled answer.");
        Check.That(await Send(new(meter),job,"one")==null && stub.Calls==1,
            "A restarted host billed a previously recorded request.");
        Check.That(await Send(access,job,"two")!=null && await Send(access,job with {Owner="other"},"one")!=null &&
            stub.Calls==3,"The reuse key crossed owner or evidence boundaries.");
        meter.LoseAcknowledgement=true;
        await Send(access,job,"interrupted");
        Check.That(await Send(access,job,"interrupted")==null && stub.Calls==4 &&
            await access.HostedTotalsAsync(job.Owner,job.ReadingId,default) is {Settled:4},
            "A lost settlement acknowledgment incurred another dispatch.");
        access.ForgetReceipts(job.Owner,job.ReadingId);
        Check.That(await Send(access,job,"one")==null && stub.Calls==4,"Deletion left a cached answer.");
        Check.That(access.RemoveExpired(DateTimeOffset.UtcNow.AddMinutes(6))>0 &&
            access.RemoveExpired(DateTimeOffset.UtcNow.AddMinutes(6))==0,"Idle retention left a private answer.");
        Console.WriteLine("Passed metered retry, model receipt isolation, acknowledgment loss and cross-host refusal.");
    }
}
