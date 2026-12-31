using System.Security.Cryptography;
using System.Text.Json;

namespace Numa.Web.Services;

public enum HostedReservationStatus { Reserved, AlreadyRecorded, Declined }
public sealed record HostedReconciliation(int Settled,int Reserved,int Expired,long SettledCents);
public interface IHostedRequestStore
{
    Task<HostedReservationStatus> ReserveHostedOnceAsync(AiCreditAccess.Authorization authorization,
        Guid reservationId,int reservationCents,CancellationToken token);
    Task<HostedReconciliation> ReconcileHostedAsync(string owner,Guid readingId,CancellationToken token);
}

public sealed partial class AiCreditAccess
{
    // One idempotency key per actual provider request, including the route
    // and output contract. Two calls within the same turn can differ.
    public Guid? HostedIdentity(Authorization auth,object contract)
    {
        if (Current!=auth || auth.UploadClaimToken!=null || auth.Model==ReadingModelOption.LocalId ||
            ReadingWork.Current?.Identity is not {} job || job.Owner!=auth.Owner ||
            job.Operation!=auth.Operation || auth.ReadingId is Guid reading && reading!=job.ReadingId)
            return null;
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new {version=1,job.Owner,job.ReadingId,job.EditionDigest,
            job.Revision,job.Operation,contract},JsonSerializerOptions.Web);
        return new Guid(SHA256.HashData(bytes).AsSpan(0,16));
    }

    private sealed record Result(string Owner,Guid Reading,Guid Operation,DateTimeOffset Until,JsonElement Data);
    private readonly Dictionary<Guid,Result> results=[];
    private readonly Lock resultLock=new();

    // Only successfully settled transport results are reusable. All story
    // validation still runs. No manuscript or answer enters the payment log.
    public void RememberHosted(Guid key,JsonElement data)
    {
        if (ReadingWork.Current?.Identity is not {} job || Current is not {} auth ||
            auth.Owner!=job.Owner || auth.Operation!=job.Operation || data.ValueKind!=JsonValueKind.Object ||
            data.GetRawText().Length>16384) return;
        lock (resultLock)
        {
            var now=DateTimeOffset.UtcNow;
            foreach (var old in results.Where(x=>x.Value.Until<=now).Select(x=>x.Key).ToArray()) results.Remove(old);
            if (results.Count>=128) results.Remove(results.MinBy(r=>r.Value.Until).Key);
            results[key]=new(job.Owner,job.ReadingId,job.Operation,now.AddMinutes(5),data.Clone());
        }
    }

    public JsonElement? ReplayHosted(Guid key)
    {
        if (ReadingWork.Current?.Identity is not {} job || Current is not {} auth || auth.Owner!=job.Owner ||
            auth.Operation!=job.Operation) return null;
        lock (resultLock)
        {
            if (!results.TryGetValue(key,out var r) || r.Owner!=job.Owner || r.Reading!=job.ReadingId ||
                r.Operation!=job.Operation) return null;
            if (r.Until>DateTimeOffset.UtcNow) return r.Data.Clone();
            results.Remove(key);
            return null;
        }
    }

    internal void ForgetReceipts(string owner,Guid reading)
    {
        lock (resultLock)
            foreach (var key in results.Where(x=>x.Value.Owner==owner && x.Value.Reading==reading)
                .Select(x=>x.Key).ToArray()) results.Remove(key);
    }

    internal int RemoveExpired(DateTimeOffset now)
    {
        var count=Executor.RemoveExpired();
        lock (resultLock)
            foreach (var key in results.Where(x=>x.Value.Until<=now).Select(x=>x.Key).ToArray())
                if (results.Remove(key)) count++;
        if (count>0) StoryMetrics.ExpiredRecords.Add(count);
        return count;
    }

    internal Task<HostedReconciliation?> HostedTotalsAsync(string owner,Guid id,CancellationToken token) =>
        store is IHostedRequestStore requests ? Totals(requests,owner,id,token) : Task.FromResult<HostedReconciliation?>(null);

    private static async Task<HostedReconciliation?> Totals(IHostedRequestStore requests,string owner,Guid id,CancellationToken token)
        => await requests.ReconcileHostedAsync(owner,id,token);
}
