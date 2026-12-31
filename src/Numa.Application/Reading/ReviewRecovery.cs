using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Numa.Web.Services;

// A lease contains no passage, prompt, credentials or provider authorization.
// Only local work explicitly dispatched on a committed, presentable turn
// may be recovered. Every attempt re-reads the exact authorized head.
public sealed class ReviewRecovery(IReviewLedger ledger,IServiceScopeFactory scopes,ReviewWorkers options,
    ILogger<ReviewRecovery> logger) : BackgroundService
{
    internal static ReviewRequest? Request(ReadingJob job,ArrivalReview ticket,GenerationSettings settings,string? model)
    {
        if (settings.Model!=ReadingModelOption.LocalId || !settings.Valid() || string.IsNullOrWhiteSpace(model) ||
            job.Operation==Guid.Empty || job.ReadingId==Guid.Empty || ticket.AccountVersion<0 ||
            ticket.Work==ArrivalWork.None || ReadingOrchestrator.Plan(settings,ticket.Work)!=ticket.Work) return null;
        return new(new(job.Owner,job.ReadingId,job.Revision,job.EditionDigest,job.Operation),
            ticket.AccountVersion,(int)ticket.Work,model);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => options.SubmitOnly ? Task.CompletedTask :
        Task.WhenAll(Enumerable.Range(0,Math.Clamp(options.Parallelism,1,8)).Select(_=>LoopAsync(stoppingToken)));

    private async Task LoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (await RecoverOneAsync(token)) continue;
            }
            catch (Exception ex) when (!token.IsCancellationRequested && ex is not OutOfMemoryException)
            {
                logger.LogWarning("A local review could not be recovered ({Type}).",ex.GetType().Name);
            }
            await options.WaitAsync(token);
        }
    }

    internal async Task<bool> RecoverOneAsync(CancellationToken token)
    {
        await using var scope=scopes.CreateAsyncScope();
        var services=scope.ServiceProvider;
        var writer=services.GetRequiredService<StoryWriter>();
        if (writer.LocalWritingModel is not {Length:>0} model || !writer.UsesLocalWriting) return false;
        var lease=await ledger.ClaimAsync(model,null,token);
        if (lease==null) return false;
        StoryMetrics.ReviewEvents.Add(1,new KeyValuePair<string,object?>("outcome","claimed"));
        await ExecuteLeaseAsync(services,ledger,lease,null,token);
        return true;
    }

    internal static async Task<StoredRun?> ExecuteLeaseAsync(IServiceProvider services,IReviewLedger ledger,
        ReviewLease lease,StoredRun? known,CancellationToken shutdown)
    {
        var request=lease.Request;
        var key=request.Key;
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        bool retry=false;
        try
        {
            var token=limit.Token;
            var store=services.GetRequiredService<IReadingStore>();
            var writer=services.GetRequiredService<StoryWriter>();
            if (lease.Attempt is <1 or >3 || key.Operation==Guid.Empty || lease.LeaseId==Guid.Empty ||
                !writer.UsesLocalWriting || writer.LocalWritingModel!=request.Model ||
                !await ledger.ActiveAsync(lease,token) ||
                !await store.IsAccountActiveAsync(key.Owner,request.AccountVersion,token)) return null;
            var row=await store.GetAsync(key.Owner,key.ReadingId,known,token);
            var save=row.Save;
            var work=(ArrivalWork)request.Work;
            if (row.Revision!=key.Revision || save.EditionDigest!=key.Digest || save.State.Id!=key.ReadingId ||
                save.LastSubmission is not {} receipt || receipt.Id!=key.Operation ||
                save.Generation is not {Model:ReadingModelOption.LocalId} settings ||
                save.State.Revision<1 || save.State.Revision!=save.State.Turns.Count ||
                save.Moments.Count!=save.State.Revision+1 || work==ArrivalWork.None ||
                ReadingOrchestrator.Plan(settings,work)!=work) return null;
            var previous=(work & (ArrivalWork.Exchange|ArrivalWork.Conduct))==0 ? save.State :
                ReaderLibrary.ForkSnapshot(save,save.State.Revision-1).State with {Id=key.ReadingId};
            var ticket=new ArrivalReview(key.Owner,receipt,work,previous,request.AccountVersion);
            var job=new ReadingJob(key.Owner,key.ReadingId,key.Revision,key.Digest,key.Operation);
            var reviewer=new ArrivalReviewer(services.GetRequiredService<BookCatalog>(),store,writer,
                services.GetRequiredService<AiCreditAccess>(),services.GetService<IProfileEditionSource>(),
                services.GetService<ChapterPlanning>());
            var monitor=ObserveLeaseAsync(ledger,lease,limit);
            try
            {
                var accepted=await reviewer.RunAsync(job,ticket,settings,row,token,lease,ledger as IAgentDeliveryStore);
                retry=ticket.ProviderFailure;
                return accepted;
            }
            finally
            {
                await limit.CancelAsync();
                await monitor;
            }
        }
        catch (KeyNotFoundException) { return null; }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            // This process may be stopping, the local deadline was reached,
            // or monitoring lost its connection. A withdrawn or replaced
            // lease cannot be rescheduled by the fenced FinishAsync.
            retry=true;
            return null;
        }
        catch (Exception error) when (error is IOException or TimeoutException or System.Data.Common.DbException)
        {
            retry=true;
            return null;
        }
        finally
        {
            using var finish=new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var reschedule=(retry || shutdown.IsCancellationRequested) && lease.Attempt<3;
            await ledger.FinishAsync(lease,reschedule,finish.Token);
            StoryMetrics.ReviewEvents.Add(1,new KeyValuePair<string,object?>("outcome",
                reschedule ? "retry" : retry ? "exhausted" : "finished"));
        }
    }

    private static async Task ObserveLeaseAsync(IReviewLedger ledger,ReviewLease lease,CancellationTokenSource stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(1),stop.Token);
                if (await ledger.ActiveAsync(lease,stop.Token)) continue;
                await stop.CancelAsync();
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or TimeoutException or System.Data.Common.DbException)
        {
            await stop.CancelAsync();
        }
    }
}
