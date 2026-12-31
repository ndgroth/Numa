using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.Web.Services;

namespace Numa.Checks;

// Offline adapter contract checks. The closed address must never be reached.
// SQL shape assertions do not claim to test PostgreSQL locking semantics.
internal static class ReviewLedgerContractChecks
{
    private const string Closed="Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app";

    internal static async Task RunAsync()
    {
        var book=ProviderAccountingChecks.CreateCatalog().Latest.Single();
        var state=book.StartReading(null);
        var key=new ReviewKey("ledger-reader",state.Id,2,book.Digest,Guid.NewGuid());
        var request=new ReviewRequest(key,1,8,"fixture-model");
        var lease=new ReviewLease(request,Guid.NewGuid(),1);
        var envelope=new AgentEnvelope(Guid.NewGuid(),key.Operation,null,"Orchestrator","Journal","Reflect");
        var saved=ReaderTurn.Open(book,state,MenuComposer.Local(book,state)) with
        {
            LastSubmission=new(key.Operation,1,null,false,null,null),
            Generation=new(GenerationMode.FullyDynamic,20,50) {Model=ReadingModelOption.LocalId,CharacterJournal=true},
            ReviewFence=lease
        };
        var payload=JsonSerializer.SerializeToElement(saved,JsonSerializerOptions.Web);
        Check.That(!payload.TryGetProperty("reviewFence",out _) && !payload.TryGetProperty("reviewedOperation",out _) &&
            !payload.GetRawText().Contains(key.Owner) &&
            payload.GetProperty("editionDigest").GetString()==key.Digest &&
            payload.GetProperty("lastSubmission").GetProperty("id").GetGuid()==key.Operation &&
            payload.GetProperty("generation").GetProperty("mode").GetInt32()==2 &&
            payload.GetProperty("generation").GetProperty("model").GetString()=="local" &&
            payload.GetProperty("generation").GetProperty("characterJournal").GetBoolean(),
            "The review fence leaked into save JSON or the local review predicates no longer match the journal.");
        await using var off=new PostgresReadingStore(Closed);
        Check.That(!await off.OfferAsync(request,default) &&
            await off.ClaimAsync(request.Model,null,default)==null &&
            !await off.ActiveAsync(lease,default) && await off.StatusAsync(key.Owner,key.ReadingId,2,default)==null,
            "A disabled review worker touched persistent work.");
        await off.WithdrawAsync(key.Owner,key.ReadingId,key.Revision,default);
        await off.FinishAsync(lease,true,default);
        Check.That(await off.BeginDeliveryAsync(lease,envelope,default)==null &&
            !await off.CompleteDeliveryAsync(lease,envelope,[1],default) &&
            (await off.DeliveriesAsync(key.Owner,key.ReadingId,key.Digest,default)).Count==0,
            "The disabled review queue opened a delivery store.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>off.WriteAsync(key.Owner,book,saved,key.Revision),
            "A disabled worker accepted a fenced write.");
        var ordinary=saved with {ReviewFence=null};
        await Check.ThrowsAsync<InvalidOperationException>(()=>
            off.WriteWithReviewAsync(key.Owner,book,ordinary,key.Revision-1,request),
            "An ordinary host accepted an atomic review submission.");

        var config=new ConfigurationBuilder().AddInMemoryCollection().Build();
        config[ReviewWorkers.ModeKey]="Submit";
        await using var store=new PostgresReadingStore(Closed,config);
        Check.That(await store.ClaimAsync(request.Model,key,default)==null && !await store.ActiveAsync(lease,default),
            "A submission-only host attempted to claim a lease.");
        Check.That(await store.BeginDeliveryAsync(lease,envelope,default)==null &&
            !await store.CompleteDeliveryAsync(lease,envelope,[1],default),
            "A submit-only host could execute a message.");
        config[ReviewWorkers.ModeKey]="Cooperative";
        await using var worker=new PostgresReadingStore(Closed,config);
        foreach (var invalid in new[]{envelope with {Id=Guid.Empty},envelope with {ParentId=envelope.Id},
                     envelope with {Sender="invalid\nlabel"},envelope with {ConversationId=Guid.NewGuid()}})
            Check.That(await worker.BeginDeliveryAsync(lease,invalid,default)==null &&
                !await worker.CompleteDeliveryAsync(lease,invalid,[1],default),
                "A malformed envelope reached the database.");
        Check.That(!await worker.CompleteDeliveryAsync(lease,envelope,[],default),
            "An empty checkpoint reached the database.");
        await Check.ThrowsAsync<OperationCanceledException>(()=>worker.BeginDeliveryAsync(lease,envelope,new(true)),
            "A cancelled delivery touched the database.");
        foreach (var invalid in new[]{saved,ordinary with {LastSubmission=null},
                     ordinary with {Generation=saved.Generation! with {Model="hosted"}},
                     ordinary with {ReviewedOperation=key.Operation},ordinary with {EditionDigest="other"}})
            await Check.ThrowsAsync<InvalidOperationException>(()=>
                store.WriteWithReviewAsync(key.Owner,book,invalid,key.Revision-1,request),
                "A fenced, hosted, repeated, incomplete or foreign submission reached durable admission.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>
            store.WriteWithReviewAsync(key.Owner,book,ordinary,key.Revision,request),
            "The review key was not pinned to the incoming storage revision.");
        foreach (var invalid in new[]{request with {Model="https://invalid.invalid/"},request with {Work=6},
                     request with {Work=0},request with {Work=16},request with {AccountVersion=-1},
                     request with {Key=key with { Operation=Guid.Empty }}})
            Check.That(!await store.OfferAsync(invalid,default),"An invalid request passed the local admission checks.");
        Check.That(!await store.ActiveAsync(lease with {Attempt=4},default) &&
            !await store.ActiveAsync(lease with {LeaseId=Guid.Empty},default),
            "An expired attempt or missing lease ID passed the worker fence.");
        foreach (var altered in new[]{saved with {Generation=saved.Generation! with {Model="hosted"}},
                     saved with {EditionDigest="other"},saved with {LastSubmission=null},
                     saved with {ReviewFence=lease with {Request=request with {Key=key with {Owner="another"}}}}})
            await Check.ThrowsAsync<InvalidOperationException>(()=>store.WriteAsync(key.Owner,book,altered,key.Revision),
                "A lease was transferable to a different owner, model, edition or operation.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>store.WriteAsync(key.Owner,book,saved,null),
            "A worker fence could insert a new reading.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>store.WriteAsync(key.Owner,book,saved,key.Revision+1),
            "A worker could write across revisions.");
        await Check.ThrowsAsync<OperationCanceledException>(()=>store.OfferAsync(request,new(true)),
            "A cancelled offer started persistence.");
        SqlContracts();
        Console.WriteLine("Passed offline review admission, fencing, non-serialization and SQL contract checks.");
    }

    private static void SqlContracts()
    {
        static string Sql(string field)=>(string)typeof(PostgresReadingStore)
            .GetField(field,BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
        static bool Includes(string sql,params string[] fragments)=>
            fragments.All(s=>sql.Contains(s,StringComparison.Ordinal));
        var schema=Sql("ReviewSchema");
        Check.That(Includes(schema,"REFERENCES numa_reader.readings(id) ON DELETE CASCADE",
                "PRIMARY KEY","interval '30 minutes'","attempt BETWEEN 0 AND 3") &&
            !schema.Contains("owner",StringComparison.Ordinal) && !schema.Contains("save_json",StringComparison.Ordinal),
            "The bounded recovery marker must follow its reading without copying owner or prose.");
        Check.That(Includes(Sql("ReviewAuthority"),"r.revision=q.reading_revision","a.password_version=q.account_version",
                "can_read_upload","r.save_json->1","'editionDigest'=q.digest","'id'=q.operation::text",
                "'model'='local'","'characterJournal'","'reviewProfiles'","'reviewMemories'","'reviewedOperation' IS NULL") &&
            Includes(Sql("ReviewOfferSql"),"WHERE q.due IS NOT NULL","HAVING count(*)<","r.owner=$1","ON CONFLICT (reading_id) DO NOTHING") &&
            Includes(Sql("ClaimReviewSql"),"q.attempt<3","q.model=$1","q.due<=statement_timestamp()") &&
            Includes(Sql("LeaseReviewSql"),"FOR UPDATE OF q SKIP LOCKED","attempt=q.attempt+1","interval '150 seconds'") &&
            Includes(Sql("ActiveReviewSql"),"q.lease=$9","q.attempt=$10","q.due>clock_timestamp()","q.expires>clock_timestamp()"),
            "The review ledger lost an ownership, retry, authority, concurrency or expiry predicate.");
    }
}
