namespace Numa.Web.Services;

public sealed partial class ReaderLibrary
{
    // The browser receives opaque job IDs and display metadata. No endpoint
    // accepts a user name, edition, model, priority or prompt from the client.
    private async Task<(string Owner,string Digest)?> ActivityScopeAsync(ReadingView view,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (creditAccess==null || view.Snapshot is not { } row || row.Save.State.Id!=view.Id ||
            row.Revision!=view.Revision || view.ReadingEdition?.Digest!=row.Save.EditionDigest) return null;
        var owner=await OwnerAsync();
        var edition=await store.ReadEditionAsync(owner,view.Id,token);
        return edition==ReadingEdition.From(row.Save) ? (owner,edition.Digest) : null;
    }

    public async Task<ReadingAiActivity> AiActivityAsync(ReadingView view,CancellationToken token=default,MediaWindow? page=null)
    {
        if (await ActivityScopeAsync(view,token) is not { } scope) return new([],null);
        long? spent=null;
        if (view.Generation is { Mode:not GenerationMode.Authored, Model:not ReadingModelOption.LocalId })
        {
            try { spent=await creditAccess!.ReadingSpendAsync(scope.Owner,view.Id,token); }
            catch (Exception ex) when (ex is NotSupportedException or TimeoutException or System.Data.Common.DbException) { }
        }
        var executor=creditAccess!.Executor;
        var jobs=executor.Snapshot(scope.Owner,view.Id,scope.Digest);
        if (arrivals!=null && view.Generation.Model==ReadingModelOption.LocalId &&
            view.Snapshot?.Save.LastSubmission is { } submission && submission.Id!=Guid.Empty &&
            await arrivals.StatusAsync(scope.Owner,view.Id,view.Revision,token) is {} pending)
        {
            var status=pending=="Running" ? AiJobStatus.Running : AiJobStatus.Queued;
            jobs=[new(submission.Id,"Review coordinator","Confirmed local review · "+pending,
                "Local worker", "Background",status,view.Snapshot.Updated,null,null,true,null,null,0,null)
                { Distributed=true },..jobs];
        }
        return new(jobs,spent)
        {
            Exchanges=executor.Activity.Snapshot(scope.Owner,view.Id,scope.Digest),
            Health=executor.Activity.Health(scope.Owner,view.Id,scope.Digest),
            Forecast=executor.Scheduler.Last(scope.Owner,view.Id),
            Efficiency=executor.Efficiency(scope.Owner,view.Id,scope.Digest),
            Media=page is {Valid:true} ? executor.MediaFor(scope.Owner,view.Id,scope.Digest,view.Revision,page) : null,
            Models=executor.Performance(jobs)
        };
    }

    public async Task<bool> CancelAiJobAsync(ReadingView view,Guid jobId,CancellationToken token=default)
    {
        if (jobId==Guid.Empty || await ActivityScopeAsync(view,token) is not { } scope) return false;
        token.ThrowIfCancellationRequested();
        if (arrivals!=null && view.Generation.Model==ReadingModelOption.LocalId &&
            view.Snapshot?.Save.LastSubmission?.Id==jobId &&
            await arrivals.StatusAsync(scope.Owner,view.Id,view.Revision,token)!=null)
        {
            await arrivals.InterruptAsync(scope.Owner,view.Id,view.Revision);
            return true;
        }
        return await creditAccess!.Executor.CancelAsync(scope.Owner,view.Id,scope.Digest,jobId);
    }
}
