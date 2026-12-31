using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

public sealed record StorageArea(string Name,string Owner,string Retention,long Bytes);
public sealed record ServiceInventory(long Readings,long Editions,long Pending,long Overdue,long MissingMedia,
    long Unreferenced,long CandidateBytes,long? Charges,long? Held,long? ExpiredHolds,IReadOnlyList<StorageArea> Areas);
public interface IOperationsStore
{
    Task<ServiceInventory> InventoryAsync(string administrator,int passwordVersion,CancellationToken token);
}
public sealed record OperationsReport(DateTimeOffset At,ServiceInventory Inventory,int? ExecutorJobs,
    int? ActiveWorkers,int? PendingReadings,ResourceSample? Resources,EnjoymentSummary? Feedback)
{
    public IReadOnlyList<string>? ReleaseBlockers { get; init; }
    public IEnumerable<string> Alerts()
    {
        if (Inventory.MissingMedia>0) yield return "Published files have missing payloads. Verify the source edition.";
        if (Inventory.Unreferenced>0) yield return "Unreferenced media needs a publication and asset review before reclamation.";
        if (Inventory.Overdue>0) yield return "Chapter work is more than five minutes overdue. Check worker availability.";
        if (Inventory.ExpiredHolds>0) yield return "Expired reservations need reconciliation with the provider.";
        if (Inventory.Charges==null) yield return "The billing ledger is unavailable.";
        if (ExecutorJobs==null) yield return "No in-process execution measurements are available.";
    }
}

public sealed class ServiceOperations(AuthenticationStateProvider identity,IReadingStore store,
    AiCreditAccess? credits=null,ChapterPlanning? planning=null,IConfiguration? configuration=null)
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage","BL0013",Justification="Revalidate the open circuit and session version for each aggregate report.")]
    public async Task<OperationsReport> InspectAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var user=(await identity.GetAuthenticationStateAsync()).User;
        if (user.Identity?.IsAuthenticated!=true || store is not IOperationsStore operations ||
            store is not IUploadAccess access || await ReaderSession.ActiveAccountIdAsync(user,store,token) is not { } account ||
            !await access.IsAdministratorAsync(account)) throw new UnauthorizedAccessException();
        var inventory=await operations.InventoryAsync(account,ReaderSession.PasswordVersion(user),token);
        var feedback=store is IReadingEnjoymentStore responses ? await responses.EnjoymentSummaryAsync(token) : null;
        token.ThrowIfCancellationRequested();
        if (await ReaderSession.ActiveAccountIdAsync(user,store,token)!=account || !await access.IsAdministratorAsync(account))
            throw new UnauthorizedAccessException();
        var load=planning?.Load();
        var now=DateTimeOffset.UtcNow;
        return new(now,inventory,credits?.Executor.ActiveCount,load?.Active,load?.Pending,
            credits?.Resources?.Current,feedback)
        {
            ReleaseBlockers=ServiceReadiness.Assess(configuration?["Numa:Operations:Build"],
                configuration?["Numa:Operations:EvidenceJson"],now)
        };
    }
}
