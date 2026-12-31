using System.Reflection;
using Numa.Web.Services;

namespace Numa.Checks;

// Keep this contract check offline. It verifies preflight admission and SQL
// scope, not the behavior of competing PostgreSQL transactions.
internal static class HostedReceiptContractChecks
{
    private const string Closed="Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app";

    internal static async Task RunAsync()
    {
        await using var store=new PostgresReadingStore(Closed);
        IHostedRequestStore requests=store;
        var id=Guid.NewGuid();
        var reading=Guid.NewGuid();
        var auth=new AiCreditAccess.Authorization("reader",Guid.NewGuid(),11)
            {ReadingId=reading,ReadingLimitCents=100,Model="fixture/writer"};
        foreach (var invalid in new[]{auth with {Owner=" "}, auth with {Operation=Guid.Empty},
                    auth with {ReadingId=Guid.Empty},auth with {Model=ReadingModelOption.LocalId},
                    auth with {ReadingId=null},auth with {ReadingLimitCents=null},
                    auth with {ReadingLimitCents=0},auth with {MaximumCents=0},
                    auth with {UploadClaimToken=Guid.NewGuid(),ReadingId=null,ReadingLimitCents=null}})
            Check.That(await requests.ReserveHostedOnceAsync(invalid,id,1,default)==HostedReservationStatus.Declined,
                "A malformed authority tried to open a hosted credit transaction.");
        Check.That(await requests.ReserveHostedOnceAsync(auth,Guid.Empty,1,default)==HostedReservationStatus.Declined &&
            await requests.ReserveHostedOnceAsync(auth,id,0,default)==HostedReservationStatus.Declined &&
            await requests.ReserveHostedOnceAsync(auth,id,-1,default)==HostedReservationStatus.Declined &&
            await requests.ReserveHostedOnceAsync(auth,id,12,default)==HostedReservationStatus.Declined,
            "An absent identity or invalid ceiling reached the hosted credit adapter.");
        var none=new HostedReconciliation(0,0,0,0);
        Check.That(await requests.ReconcileHostedAsync("",reading,default)==none &&
            await requests.ReconcileHostedAsync(auth.Owner,Guid.Empty,default)==none,
            "Missing owner or reading must yield no account information.");
        await Check.ThrowsAsync<OperationCanceledException>(()=>requests.ReserveHostedOnceAsync(auth,id,1,new(true)),
            "A cancelled reservation attempted persistence.");
        await Check.ThrowsAsync<OperationCanceledException>(()=>requests.ReserveHostedOnceAsync(
            auth with {ReadingId=null,ReadingLimitCents=null},id,1,new(true)),
            "A cancelled one-shot reservation attempted persistence.");
        await Check.ThrowsAsync<OperationCanceledException>(()=>requests.ReconcileHostedAsync(auth.Owner,reading,new(true)),
            "A cancelled reconciliation attempted persistence.");
        Contract();
        Console.WriteLine("Passed offline hosted reservation identity, scope, credit ceiling and reconciliation contracts.");
    }

    private static void Contract()
    {
        static string Sql(string field)=>(string)typeof(PostgresReadingStore)
            .GetField(field,BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
        static bool Includes(string sql,params string[] fragments)=>
            fragments.All(s=>sql.Contains(s,StringComparison.Ordinal));
        var standard=Sql("ReserveCreditCallSql");
        var hosted=Sql("ReserveHostedCallSql");
        var duplicate=Sql("ExistingHostedCallSql");
        var totals=Sql("ReconcileHostedSql");
        Check.That(new[]{standard,hosted}.All(s=>Includes(s,
                "INSERT INTO numa_reader.ai_credit_calls(id,owner,operation,reserved_cents,reading_id)",
                "NOT a.ai_credit_blocked","a.ai_credit_cents >= $5","c.operation=$3",Sql("ReadingSpendSql"),
                "c.owner=a.id","RETURNING id")) &&
            Includes(hosted,"ON CONFLICT (id) DO NOTHING","$2 IS NULL",Sql("OwnedReading")) &&
            !standard.Contains("ON CONFLICT",StringComparison.Ordinal),
            "The single-dispatch path must keep all credit limits and existing upload behavior.");
        Check.That(Includes(duplicate,"c.owner=$1","c.reading_id IS NOT DISTINCT FROM $2::uuid",
                "c.operation=$3","c.id=$4",Sql("OwnedReading")) &&
            !duplicate.Contains("expires",StringComparison.Ordinal) && !duplicate.Contains("charged_cents",StringComparison.Ordinal),
            "A lost, zero-cost or expired receipt must still prevent a duplicate dispatch.");
        Check.That(Includes(totals,"c.owner=$1 AND c.reading_id=$2",Sql("OwnedReading"),
                "c.charged_cents IS NOT NULL","c.charged_cents IS NULL AND c.expires>statement_timestamp()",
                "c.charged_cents IS NULL AND c.expires<=statement_timestamp()","coalesce(sum(c.charged_cents),0)") &&
            !totals.Contains("generation_id",StringComparison.Ordinal) && !totals.Contains("save_json",StringComparison.Ordinal),
            "Reading reconciliation must return aggregate settled, pending and uncertain amounts only.");
    }
}
