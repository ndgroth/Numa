using Microsoft.Extensions.Configuration;
using Npgsql;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

// Explicit opt-in only. Exercise the normal two-store transaction boundary
// without starting a service, sending a prompt or contacting a payment system.
internal static class ReviewFailoverChecks
{
    internal static async Task RunAsync(int port)
    {
        if (port is <1024 or >65535 or 5432)
            throw new ArgumentOutOfRangeException(nameof(port),"Choose a dedicated Numa test port.");
        var target=new NpgsqlConnectionStringBuilder
        {
            Host="127.0.0.1",Port=port,Database="numa_reader_test",Username="numa_reader_app",
            Timeout=5,CommandTimeout=15,MaxPoolSize=5
        };
        await using var control=new NpgsqlConnection(target.ConnectionString);
        await control.OpenAsync();
        await RequireFixtureDatabase(control,port);
        var tag=Guid.NewGuid().ToString("N");
        var owner="review-failover-"+tag;
        var email=owner+"@example.invalid";
        var model="fixture-"+tag;
        var config=new ConfigurationBuilder().AddInMemoryCollection().Build();
        config[ReviewWorkers.ModeKey]="Cooperative";
        var writerName="review-a-"+tag;
        target.ApplicationName=writerName;
        await using var first=new PostgresReadingStore(target.ConnectionString,config);
        target.ApplicationName="review-b-"+tag;
        await using var peer=new PostgresReadingStore(target.ConnectionString,config);
        await first.InitializeCatalogAsync();
        Check.That(await first.CatalogCountAsync()==0,"Use a disposable test database with an empty catalogue.");
        await peer.InitializeAccountsAsync();
        var book=ProviderAccountingChecks.CreateCatalog("""
            {"id":"quay-watch","edition":"1.0","title":"Quay watch","author":"Fixture","description":"An evening watch.",
             "cover":"cover.png","startScene":"deck","scenes":[
             {"id":"deck","title":"Deck","location":"Port","passage":"A blue lamp shone beside the rail.","viewpointName":"Sol",
              "actions":[{"id":"note","label":"Record the tide","passage":"I marked the tide in the log.","minutes":1},
                         {"id":"leave","label":"Go home","passage":"I went ashore.","to":"home"}]},
             {"id":"home","title":"Home","location":"House","passage":"I lit a fire.","ending":true}]}
            """u8.ToArray()).Latest.Single();
        SavedRun Open(string route)
        {
            var state=book.StartReading(null);
            return ReaderTurn.Open(book,state,MenuComposer.Local(book,state)) with
            {
                Generation=new(GenerationMode.FullyDynamic,20,50) {Model=route,CharacterJournal=true,ReviewMemories=true}
            };
        }
        var local=Open(ReadingModelOption.LocalId);
        var hosted=Open("fixture/hosted");
        try
        {
            await first.CreateAccountAsync(owner,"Review failover fixture",email,"FR","test-only",null,[book.Book.Id]);
            var opening=await first.WriteAsync(owner,book,local,null);
            await ReviewsAsync(first,peer,control,writerName,owner,book,opening,model);
            var billing=await peer.WriteAsync(owner,book,hosted,null);
            await BillingAsync(first,peer,control,owner,email,billing);
        }
        finally
        {
            // Even an ambiguous insert is cleaned by exact identity and the
            // two random reading IDs allocated before the first transaction.
            await CleanupAsync(control,owner,email,[local.State.Id,hosted.State.Id]);
        }
        Console.WriteLine("Passed PostgreSQL review rollback, competing claims, lease recovery, withdrawal, fenced writes, billing replay and cleanup.");
    }

    private static async Task RequireFixtureDatabase(NpgsqlConnection control,int port)
    {
        await using var check=new NpgsqlCommand("""
            SELECT current_database()='numa_reader_test' AND current_user='numa_reader_app'
                AND inet_server_addr()='127.0.0.1'::inet AND inet_server_port()=$1
                AND to_regnamespace('numa_reader') IS NOT NULL
            """,control);
        check.Parameters.AddWithValue(port);
        Check.That(await check.ExecuteScalarAsync() is true,"Use the dedicated loopback Numa test database and application role.");
        if (await HasLedger(control))
        {
            // Admission prunes expired markers. Never run this rehearsal
            // alongside another reader or recovery test.
            await using var empty=new NpgsqlCommand(
                "SELECT NOT EXISTS(SELECT 1 FROM numa_reader.reading_review_work)",control);
            Check.That(await empty.ExecuteScalarAsync() is true,"Use an empty, isolated review queue.");
        }
    }

    private static async Task<bool> HasLedger(NpgsqlConnection control)
    {
        await using var table=new NpgsqlCommand("SELECT to_regclass('numa_reader.reading_review_work') IS NOT NULL",control);
        return await table.ExecuteScalarAsync() is true;
    }

    private static async Task ReviewsAsync(PostgresReadingStore first,PostgresReadingStore peer,NpgsqlConnection control,
        string writerName,string owner,PublishedBook book,StoredRun opening,string model)
    {
        var engine=new ReaderTurn(()=>null,(b,s,_)=>Task.FromResult(MenuComposer.Local(b,s)),(_,_,_)=>null);
        var id=opening.Save.State.Id;
        async Task<(SavedRun Save,ReviewRequest Request)> Next(StoredRun row)
        {
            var submission=new TurnSubmission(Guid.NewGuid(),row.Revision,"note",false,null,null);
            var next=await engine.AdvanceAsync(book,row.Save,submission,null);
            var request=new ReviewRequest(new(owner,id,row.Revision+1,book.Digest,submission.Id),0,
                (int)(ArrivalWork.Journal|ArrivalWork.Memory),model);
            return (next with {LastSubmission=submission,ReviewedOperation=null},request);
        }
        var turn=await Next(opening);
        var (row,accepted)=await first.WriteWithReviewAsync(owner,book,turn.Save,opening.Revision,turn.Request);
        var key=turn.Request.Key;
        Check.That(accepted && row.Revision==key.Revision &&
            await peer.StatusAsync(owner,id,row.Revision,default)=="Queued" &&
            await peer.StatusAsync("another",id,row.Revision,default)==null &&
            await peer.ClaimAsync(model,key with {Owner="another"},default)==null &&
            await peer.ClaimAsync("another-model",key,default)==null,
            "The committed review was missing or visible outside its owner and model.");

        var interrupted=await Next(row);
        await CancelAdmissionAsync(control,writerName,key,ct=>
            first.WriteWithReviewAsync(owner,book,interrupted.Save,row.Revision,interrupted.Request,ct));
        var unchanged=await peer.GetAsync(owner,id);
        Check.That(unchanged.Revision==row.Revision && unchanged.Save.LastSubmission==row.Save.LastSubmission &&
            unchanged.Save.State.Revision==row.Save.State.Revision && unchanged.Updated==row.Updated &&
            await peer.StatusAsync(owner,id,row.Revision,default)=="Queued",
            "A cancelled admission partially published a new head or removed the original marker.");

        var claims=await Task.WhenAll(first.ClaimAsync(model,key,default),peer.ClaimAsync(model,key,default));
        var stale=claims.OfType<ReviewLease>().Single();
        var second=claims[0]!=null ? peer : first;
        Check.That(stale.Attempt==1 && await second.ActiveAsync(stale,default) &&
            await second.ClaimAsync(model,key,default)==null,"Two hosts acquired the same review.");
        var (journal,memory)=await BeginStagesAsync(first,peer,control,stale);
        await MakeDueAsync(control,stale,true);
        Check.That(!await first.ActiveAsync(stale,default) &&
            !await first.CompleteDeliveryAsync(stale,journal,[3],default),
            "A missed heartbeat revived its own lease or wrote an expired checkpoint.");
        var replacement=await second.ClaimAsync(model,key,default) ?? throw new InvalidOperationException("No reclaimed lease.");
        Check.That(replacement.Attempt==2 && replacement.LeaseId!=stale.LeaseId &&
            !await first.ActiveAsync(stale,default),"An expired lease remained authoritative.");
        await first.FinishAsync(stale,false,default);
        await Check.ThrowsAsync<InvalidOperationException>(()=>first.WriteAsync(owner,book,row.Save with {ReviewFence=stale},row.Revision),
            "A stalled worker published after another host reclaimed its job.");
        Check.That(await second.ActiveAsync(replacement,default),"A late acknowledgement closed the newer lease.");
        Check.That(await second.BeginDeliveryAsync(replacement,memory,default) is
                {Status:"Completed",Attempt:1,Checkpoint:[1,2],Completed:not null} &&
            await second.BeginDeliveryAsync(replacement,journal,default) is {Status:"Pending",Attempt:2} &&
            !await first.CompleteDeliveryAsync(stale,journal,[3],default) &&
            await second.CompleteDeliveryAsync(replacement,journal,[4],default),
            "Recovery lost the completed dependency, repeated it or admitted a stale reply.");
        await second.FinishAsync(replacement,true,default);
        await MakeDueAsync(control,replacement,false);
        var last=await first.ClaimAsync(model,key,default) ?? throw new InvalidOperationException("The retry was not recoverable.");
        Check.That(await first.BeginDeliveryAsync(last,journal,default) is {Status:"Completed",Attempt:2,Checkpoint:[4]} &&
            await first.BeginDeliveryAsync(last,memory,default) is {Status:"Completed",Attempt:1,Checkpoint:[1,2]} &&
            await first.BeginDeliveryAsync(last,memory with {ParentId=null},default)==null,
            "A retry discarded a checkpoint or changed the message identity.");
        var moment=row.Save.Moments[^1];
        var entry=new CharacterEntry(1,row.Save.State.Revision,moment.Chapter,moment.Minute,moment.ViewpointId,
            "Sol","I marked the tide in the log.");
        var revised=row.Save with {ReviewFence=last,Moments=[..row.Save.Moments.SkipLast(1),moment with {Reflection=entry}]};
        var written=await first.WriteAsync(owner,book,revised,row.Revision);
        var reopened=await peer.GetAsync(owner,id);
        Check.That(last.Attempt==3 && reopened.Revision==row.Revision+1 && written.Revision==reopened.Revision &&
            reopened.Save is {ReviewFence:null} && reopened.Save.ReviewedOperation==key.Operation &&
            reopened.Save.Moments[^1].Reflection==entry && reopened.Save.State.Revision==row.Save.State.Revision &&
            !await peer.ActiveAsync(last,default) && await peer.StatusAsync(owner,id,row.Revision,default)==null &&
            !await peer.OfferAsync(turn.Request with {Key=key with {Revision=reopened.Revision}},default),
            "The fenced publication changed the story or left a replayable request.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>peer.WriteAsync(owner,book,revised,row.Revision),
            "An accepted worker result committed twice.");
        await VerifyClearedAsync(peer,control,key);

        var next=await Next(reopened);
        var (later,enqueued)=await peer.WriteWithReviewAsync(owner,book,next.Save,reopened.Revision,next.Request);
        var revoked=await first.ClaimAsync(model,next.Request.Key,default) ?? throw new InvalidOperationException("No second review.");
        var interruptedStages=await BeginStagesAsync(first,peer,control,revoked);
        await peer.WithdrawAsync("another",id,later.Revision,default);
        Check.That(enqueued && await first.ActiveAsync(revoked,default),"Another owner withdrew private work.");
        await peer.WithdrawAsync(owner,id,later.Revision,default);
        Check.That(!await first.ActiveAsync(revoked,default) && await peer.ClaimAsync(model,next.Request.Key,default)==null &&
            !await first.CompleteDeliveryAsync(revoked,interruptedStages.Journal,[9],default),
            "A withdrawn request was still executable.");
        await VerifyClearedAsync(first,control,next.Request.Key,withdrawn:true);
        await Check.ThrowsAsync<InvalidOperationException>(()=>first.WriteAsync(owner,book,later.Save with {ReviewFence=revoked},
            later.Revision),"Withdrawal permitted an outstanding write.");
        var off=await peer.WriteAsync(owner,book,later.Save with {Generation=GenerationSettings.Authored},later.Revision);
        Check.That(!await first.OfferAsync(next.Request with {Key=next.Request.Key with {Revision=off.Revision}},default) &&
            await first.ReadingSpendAsync(owner,id)==0,"Opt-out allowed a new review or local work incurred a charge.");
    }

    private static async Task<(AgentEnvelope Journal,AgentEnvelope Memory)> BeginStagesAsync(
        PostgresReadingStore first,PostgresReadingStore peer,NpgsqlConnection control,ReviewLease lease)
    {
        var key=lease.Request.Key;
        var journal=new AgentEnvelope(Guid.NewGuid(),key.Operation,null,"Orchestrator","Journal","Reflect");
        var memory=new AgentEnvelope(Guid.NewGuid(),key.Operation,journal.Id,"Journal","Memory","Recall");
        Check.That(await first.ActiveAsync(lease,default),"Missing active worker.");
        await using var timing=new NpgsqlCommand("""
            SELECT due>statement_timestamp() AND due<=statement_timestamp()+interval '30 seconds'
            FROM numa_reader.reading_review_work WHERE reading_id=$1 AND lease=$2
            """,control);
        timing.Parameters.AddWithValue(key.ReadingId);
        timing.Parameters.AddWithValue(lease.LeaseId);
        Check.That(await timing.ExecuteScalarAsync() is true,"The worker never switched to a renewable lease.");
        var starts=await Task.WhenAll(first.BeginDeliveryAsync(lease,journal,default),
            peer.BeginDeliveryAsync(lease,journal,default));
        Check.That(starts.OfType<AgentDelivery>().Single() is {Status:"Pending",Attempt:1,Checkpoint:null} &&
            await peer.BeginDeliveryAsync(lease,journal with {Recipient="Another"},default)==null &&
            await peer.BeginDeliveryAsync(lease,memory with {ConversationId=Guid.NewGuid()},default)==null &&
            await peer.BeginDeliveryAsync(lease,memory,default) is {Status:"Pending"} &&
            !await first.CompleteDeliveryAsync(lease,memory with {Topic="Changed"},[0],default) &&
            !await first.CompleteDeliveryAsync(lease,memory,new byte[IAgentDeliveryStore.MaxCheckpointBytes+1],default) &&
            await first.CompleteDeliveryAsync(lease,memory,[1,2],default) &&
            !await peer.CompleteDeliveryAsync(lease,memory,[3],default),
            "The same attempt ran twice or an unverified result overwrote a checkpoint.");
        var history=await peer.DeliveriesAsync(key.Owner,key.ReadingId,key.Digest,default);
        Check.That(history.Any(d=>d.Message==memory && d.Status=="Completed") &&
            history.Any(d=>d.Message==journal && d.Status=="Pending") && history.All(d=>d.Checkpoint==null) &&
            (await peer.DeliveriesAsync(key.Owner,key.ReadingId,"other digest",default)).Count==0 &&
            (await peer.DeliveriesAsync("other owner",key.ReadingId,key.Digest,default)).Count==0,
            "A receipt disclosed recovery data, lost its parent or crossed an owner or edition boundary.");
        return (journal,memory);
    }

    private static async Task VerifyClearedAsync(PostgresReadingStore store,NpgsqlConnection control,
        ReviewKey key,bool withdrawn=false)
    {
        var stages=(await store.DeliveriesAsync(key.Owner,key.ReadingId,key.Digest,default))
            .Where(d=>d.Operation==key.Operation).ToArray();
        Check.That(stages.Length==2 && stages.All(d=>d.Completed!=null && d.Checkpoint==null) &&
            stages.Count(d=>d.Status=="Completed")==(withdrawn?1:2) &&
            stages.Count(d=>d.Status=="Cancelled")==(withdrawn?1:0),
            "Delivery receipts did not reflect the final review outcome.");
        await using var verify=new NpgsqlCommand("""
            SELECT count(*)=2 AND count(checkpoint)=0 AND count(DISTINCT result_id)=$3
            FROM numa_reader.reading_agent_deliveries WHERE reading_id=$1 AND operation=$2
            """,control);
        verify.Parameters.AddWithValue(key.ReadingId);
        verify.Parameters.AddWithValue(key.Operation);
        verify.Parameters.AddWithValue(withdrawn?1:2);
        Check.That(await verify.ExecuteScalarAsync() is true,
            "Terminal delivery retained a private result or discarded its reference.");
    }

    private static async Task CancelAdmissionAsync(NpgsqlConnection control,string writerName,ReviewKey key,
        Func<CancellationToken,Task> write)
    {
        // The atomic writer updates the reading first, then prunes the old
        // marker. Lock that one marker so cancellation hits between the two.
        await using var tx=await control.BeginTransactionAsync();
        await using var hold=new NpgsqlCommand("""
            SELECT 1 FROM numa_reader.reading_review_work
            WHERE reading_id=$1 AND reading_revision=$2 AND operation=$3 FOR UPDATE
            """,control,tx);
        hold.Parameters.AddWithValue(key.ReadingId);
        hold.Parameters.AddWithValue(key.Revision);
        hold.Parameters.AddWithValue(key.Operation);
        Check.That(await hold.ExecuteScalarAsync() is 1,"Missing original marker for rollback check.");
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var task=write(limit.Token);
        try
        {
            await using var blocked=new NpgsqlCommand("""
                SELECT EXISTS(SELECT 1 FROM pg_catalog.pg_stat_activity
                    WHERE datname=current_database() AND usename=current_user AND application_name=$1
                      AND pg_backend_pid()=ANY(pg_catalog.pg_blocking_pids(pid)))
                """,control,tx);
            blocked.Parameters.AddWithValue(writerName);
            while (await blocked.ExecuteScalarAsync(limit.Token) is not true)
            {
                Check.That(!task.IsCompleted,"The writer did not reach the contested marker.");
                await Task.Delay(20,limit.Token);
            }
            await limit.CancelAsync();
            await Check.ThrowsAsync<OperationCanceledException>(()=>task,"An interrupted review admission committed.");
        }
        finally
        {
            await limit.CancelAsync();
            await tx.RollbackAsync();
            try { await task; }
            catch (OperationCanceledException) when (limit.IsCancellationRequested) { }
        }
    }

    private static async Task MakeDueAsync(NpgsqlConnection control,ReviewLease lease,bool stalled)
    {
        // Alter only our matching fixture's lease clock. No server clock
        // change, table-wide update or real 150-second wait is necessary.
        await using var command=new NpgsqlCommand("""
            UPDATE numa_reader.reading_review_work SET due=statement_timestamp()-interval '1 second'
            WHERE reading_id=$1 AND reading_revision=$2 AND operation=$3 AND attempt=$4 AND due IS NOT NULL
              AND (($5 AND lease=$6) OR (NOT $5 AND lease IS NULL))
            """,control);
        var key=lease.Request.Key;
        command.Parameters.AddWithValue(key.ReadingId);
        command.Parameters.AddWithValue(key.Revision);
        command.Parameters.AddWithValue(key.Operation);
        command.Parameters.AddWithValue(lease.Attempt);
        command.Parameters.AddWithValue(stalled);
        command.Parameters.AddWithValue(lease.LeaseId);
        Check.That(await command.ExecuteNonQueryAsync()==1,"The designated review marker was not found.");
    }

    private static async Task BillingAsync(PostgresReadingStore first,PostgresReadingStore peer,NpgsqlConnection control,
        string owner,string email,StoredRun row)
    {
        await using var fund=new NpgsqlCommand("""
            UPDATE numa_reader.accounts SET ai_credit_cents=20 WHERE id=$1 AND email=$2 AND ai_credit_cents=0
            """,control);
        fund.Parameters.AddWithValue(owner);
        fund.Parameters.AddWithValue(email);
        Check.That(await fund.ExecuteNonQueryAsync()==1,"Could not seed the dedicated fixture balance.");
        var job=new ReadingJob(owner,row.Save.State.Id,row.Revision,row.Save.EditionDigest,Guid.NewGuid());
        var access=new AiCreditAccess(first);
        using var scope=new ReadingWork(job,executor:access.Executor);
        using var permit=access.AuthorizeReading(owner,job.Operation,20,job.ReadingId,50,"fixture/hosted");
        var auth=access.Current!;
        var id=access.HostedIdentity(auth,new {task="review",version=1}) ??
            throw new InvalidOperationException("No hosted receipt identity.");
        var reservations=await Task.WhenAll(first.ReserveHostedOnceAsync(auth,id,10,default),
            peer.ReserveHostedOnceAsync(auth,id,10,default));
        Check.That(reservations.Count(s=>s==HostedReservationStatus.Reserved)==1 &&
            reservations.Count(s=>s==HostedReservationStatus.AlreadyRecorded)==1 &&
            await peer.ReconcileHostedAsync(owner,job.ReadingId,default)==new HostedReconciliation(0,1,0,0),
            "More than one host reserved the same operation.");
        var generation="synthetic-"+id.ToString("N");
        await Task.WhenAll(first.SettleAiCreditsAsync(id,3,generation,0.01m),peer.SettleAiCreditsAsync(id,3,generation,0.01m));
        Check.That(await peer.ReserveHostedOnceAsync(auth,id,10,default)==HostedReservationStatus.AlreadyRecorded &&
            await first.ReserveHostedOnceAsync(auth with {Operation=Guid.NewGuid()},id,10,default)==HostedReservationStatus.Declined &&
            await first.AvailableAiCreditsAsync(owner)==17 &&
            await first.ReconcileHostedAsync(owner,job.ReadingId,default)==new HostedReconciliation(1,0,0,3),
            "Retry after settlement lost the dispatch fence or debited a second charge.");
    }

    private static async Task CleanupAsync(NpgsqlConnection control,string owner,string email,Guid[] readings)
    {
        await using var tx=await control.BeginTransactionAsync();
        await using var cleanup=new NpgsqlCommand("""
            WITH removed AS (DELETE FROM numa_reader.readings WHERE owner=$1 AND id=ANY($3))
            DELETE FROM numa_reader.accounts WHERE id=$1 AND email=$2
            """,control,tx);
        cleanup.Parameters.AddWithValue(owner);
        cleanup.Parameters.AddWithValue(email);
        cleanup.Parameters.AddWithValue(readings);
        await cleanup.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        await using var remaining=new NpgsqlCommand("""
            SELECT NOT EXISTS(SELECT 1 FROM numa_reader.accounts WHERE id=$1)
               AND NOT EXISTS(SELECT 1 FROM numa_reader.readings WHERE owner=$1 OR id=ANY($2))
               AND NOT EXISTS(SELECT 1 FROM numa_reader.ai_credit_calls WHERE owner=$1)
               AND NOT EXISTS(SELECT 1 FROM numa_reader.account_books WHERE owner=$1)
            """,control);
        remaining.Parameters.AddWithValue(owner);
        remaining.Parameters.AddWithValue(readings);
        Check.That(await remaining.ExecuteScalarAsync() is true,"The failover fixture retained an account, charge or reading.");
        if (!await HasLedger(control)) return;
        await using var marker=new NpgsqlCommand("""
            SELECT NOT EXISTS(SELECT 1 FROM numa_reader.reading_review_work WHERE reading_id=ANY($1))
               AND NOT EXISTS(SELECT 1 FROM numa_reader.reading_agent_deliveries WHERE reading_id=ANY($1))
            """,control);
        marker.Parameters.AddWithValue(readings);
        Check.That(await marker.ExecuteScalarAsync() is true,"A fixture review or checkpoint remained after deletion.");
    }
}
