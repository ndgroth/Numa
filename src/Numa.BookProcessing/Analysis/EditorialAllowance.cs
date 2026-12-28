using System.Text.Json;
using System.Text.Json.Serialization;

namespace Numa.BookStudio;

internal sealed record EditorialUsage(decimal ReservedUsd,int Calls,bool Available);

// Only supplementary editorial calls use this ledger. Commit the entire
// request ceiling before dispatch. A timeout or crash cannot refund a call
// that the provider may already have processed.
internal sealed class EditorialAllowance(string cache,string sourceHash,decimal maximumUsd,int maximumCalls)
{
    private sealed record Ledger(int Version,string Source,decimal ReservedUsd,int Calls);
    private static readonly JsonSerializerOptions Json=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,AllowDuplicateProperties=false,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters=true,RespectNullableAnnotations=true
    };

    internal async Task<bool> ReserveAsync(decimal ceilingUsd,CancellationToken token) =>
        await AccessAsync(ceilingUsd,token)!=null;

    internal async Task<EditorialUsage> UsageAsync(CancellationToken token) =>
        await AccessAsync(null,token) ?? new EditorialUsage(0,0,false);

    private async Task<EditorialUsage?> AccessAsync(decimal? request,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(cache) || string.IsNullOrWhiteSpace(sourceHash) ||
            request is <=0 || request>maximumUsd || request!=null && maximumCalls<=0) return null;
        try
        {
            // A stable lock survives atomic replacement of the totals file.
            // It also distinguishes a new source from a missing ledger.
            var directory=Directory.CreateDirectory(Path.Combine(cache,"editorial-allowance")).FullName;
            var key=ManuscriptCast.Hash(sourceHash.Length==64 && sourceHash.All(char.IsAsciiHexDigit)
                ? sourceHash.ToUpperInvariant() : sourceHash);
            var path=Path.Combine(directory,key+".json");
            var (handle,fresh)=await LockAsync(Path.Combine(directory,key+".lock"),token);
            using var lease=handle;
            Ledger totals;
            // Revision caches retain the totals file, but may recreate the
            // non-portable lock. In that case read the existing totals.
            if (fresh && !File.Exists(path))
            {
                totals=new(1,key,0,0);
                // Finish creating the initial pair even if the caller cancels.
                await SaveAsync(path,totals,false,CancellationToken.None);
            }
            else
            {
                await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,4096,true);
                if (stream.Length is <=0 or >1024 ||
                    await JsonSerializer.DeserializeAsync<Ledger>(stream,Json,token) is not
                        { Version:1,Calls:>=0,ReservedUsd:>=0 } current || current.Source!=key ||
                    (current.Calls==0)!=(current.ReservedUsd==0)) return null;
                totals=current;
            }
            token.ThrowIfCancellationRequested();
            if (request is decimal amount)
            {
                if (totals.Calls>=maximumCalls || totals.ReservedUsd>=maximumUsd ||
                    amount>maximumUsd-totals.ReservedUsd) return null;
                var sum=totals.ReservedUsd+amount;
                if (sum>maximumUsd || sum-totals.ReservedUsd!=amount) return null;
                totals=totals with { Calls=totals.Calls+1,ReservedUsd=sum };
                await SaveAsync(path,totals,true,token);
            }
            return new(totals.ReservedUsd,totals.Calls,totals.ReservedUsd<maximumUsd && totals.Calls<maximumCalls);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or OverflowException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static async Task<(FileStream Lease,bool Fresh)> LockAsync(string marker,CancellationToken token)
    {
        for (int attempt=0;;attempt++)
        {
            token.ThrowIfCancellationRequested();
            bool fresh=!File.Exists(marker);
            try
            {
                return (new FileStream(marker,fresh ? FileMode.CreateNew : FileMode.Open,
                    FileAccess.ReadWrite,FileShare.None),fresh);
            }
            // Retry sharing violations and simultaneous first creation only.
            catch (IOException error) when (attempt<50 && (error.HResult & 0xffff) is 11 or 17 or 32 or 33 or 80 or 183)
            {
                await Task.Delay(Random.Shared.Next(8,48),token);
            }
        }
    }

    private static async Task SaveAsync(string path,Ledger totals,bool replace,CancellationToken token)
    {
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await using (var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,
                4096,FileOptions.Asynchronous|FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream,totals,Json,token);
                await stream.FlushAsync(token);
            }
            token.ThrowIfCancellationRequested();
            // Hold the original lease throughout. Only the rename can be
            // retried. Never repeat a reservation or overwrite a new ledger.
            await AtomicRename.MoveFileAsync(temp,path,replace,token);
        }
        finally { File.Delete(temp); }
    }
}
