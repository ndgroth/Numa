using System.Threading.Channels;
using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

public sealed record ReviewKey(string Owner,Guid ReadingId,int Revision,string Digest,Guid Operation);
public sealed record ReviewRequest(ReviewKey Key,int AccountVersion,int Work,string Model);
public sealed record ReviewLease(ReviewRequest Request,Guid LeaseId,int Attempt);
public interface IReviewLedger
{
    Task<bool> OfferAsync(ReviewRequest request,CancellationToken token);
    Task<ReviewLease?> ClaimAsync(string model,ReviewKey? key,CancellationToken token);
    Task<bool> ActiveAsync(ReviewLease lease,CancellationToken token);
    Task FinishAsync(ReviewLease lease,bool retry,CancellationToken token);
    Task WithdrawAsync(string owner,Guid readingId,int revision,CancellationToken token);
    Task<string?> StatusAsync(string owner,Guid readingId,int revision,CancellationToken token);
}

// Optional store capability. A successful turn can be durable even when
// optional review admission is full. Enqueued is true only after commit.
public interface IAtomicReviewStore : IReviewLedger
{
    Task<(StoredRun Row,bool Enqueued)> WriteWithReviewAsync(string owner,PublishedBook book,
        SavedRun save,int expected,ReviewRequest request,CancellationToken token=default);
}

public sealed record ReviewWorkers(bool SubmitOnly=false,int Parallelism=1)
{
    // Notification only. PostgreSQL owns the work and remains authoritative
    // after a process restart or a submission from a different host.
    private Channel<bool>? wake;
    private Channel<bool> Wake=>LazyInitializer.EnsureInitialized(ref wake,
        static ()=>Channel.CreateBounded<bool>(8));
    internal void Signal()=>Wake.Writer.TryWrite(true);
    internal async Task WaitAsync(CancellationToken token)
    {
        using var idle=CancellationTokenSource.CreateLinkedTokenSource(token);
        idle.CancelAfter(TimeSpan.FromSeconds(2));
        try { await Wake.Reader.ReadAsync(idle.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
    }

    public const string ModeKey="Numa:Ai:ReviewWorkers:Mode";
    // Choosing an existing local route enables durable recovery. This must
    // never select a model, opt a host into inference or override explicit Off.
    public static ReviewWorkers? ForReader(IConfiguration? config)
    {
        if (config==null) return null;
        var mode=config[ModeKey];
        if (string.IsNullOrEmpty(mode) && config.GetValue<bool>("Numa:Ai:LocalModels:Enabled") &&
            config.GetValue<bool?>("Numa:Ai:Enabled")!=false) mode="Cooperative";
        return From(mode,config.GetValue("Numa:Ai:ReviewWorkers:Parallelism",1));
    }

    public static ReviewWorkers? From(string? mode,int parallelism)=>mode switch
    {
        null or "" or "Off"=>null,
        "Submit"=>new(true),
        "Cooperative"=>new(false,Math.Clamp(parallelism,1,8)),
        _=>throw new InvalidOperationException("Review workers support Off, Submit or Cooperative mode.")
    };
}
