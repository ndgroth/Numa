using System.Text.Json;

namespace Numa.Web.Services;

// Development-only snapshot. Never expose the monitor session, process ID,
// installation paths or a control endpoint to the browser.
internal sealed class WorkerHealthSource(IWebHostEnvironment environment,TimeProvider clock) : IWorkerHealthSource
{
    private static readonly string[] Hosts=["home","reader","chapter","review","inference","llama"];
    private sealed record Status(int Version,string Host,string State,DateTimeOffset HeartbeatUtc,
        int Restarts,HostRecoveryEvent[] Events);

    public async Task<IReadOnlyList<WorkerHealth>> SnapshotAsync(CancellationToken token)
    {
        if (!environment.IsDevelopment() ||
            NumaLocalConnection.FindSolutionRoot(environment.ContentRootPath) is not {} root) return [];
        return await ReadAsync(root,clock.GetUtcNow(),token);
    }

    internal static async Task<IReadOnlyList<WorkerHealth>> ReadAsync(string root,DateTimeOffset now,CancellationToken token)
    {
        var local=new DirectoryInfo(Path.Combine(root,"local"));
        var directory=new DirectoryInfo(Path.Combine(local.FullName,"supervision"));
        if (!local.Exists || !directory.Exists || local.LinkTarget!=null || directory.LinkTarget!=null) return [];
        var result=new List<WorkerHealth>();
        foreach (var host in Hosts)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var file=new FileInfo(Path.Combine(directory.FullName,host+".json"));
                if (!file.Exists || file.Length is <2 or >32768 || file.LinkTarget!=null) continue;
                await using var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,
                    FileShare.Read|FileShare.Delete,4096,true);
                if (stream.Length>32768) continue;
                var state=await JsonSerializer.DeserializeAsync<Status>(stream,cancellationToken:token);
                if (state is not {Version:1,Restarts:>=0,Events.Length:<=24} || state.Host!=host ||
                    state.State is not ("Healthy" or "Degraded" or "Unresponsive" or "Recovering" or "Unavailable" or "Stopped") ||
                    state.HeartbeatUtc==default || state.HeartbeatUtc>now.AddMinutes(1) ||
                    state.Events.Any(e=>e==null || e.Kind is not {Length:>0 and <=96} || e.Kind.Any(char.IsControl) ||
                        e.RecoveryMs<0)) continue;
                var label=state.State is not ("Stopped" or "Unavailable") &&
                    now-state.HeartbeatUtc>TimeSpan.FromSeconds(60) ? "Heartbeat overdue" : state.State;
                result.Add(new(host,label,state.HeartbeatUtc,state.Restarts,state.Events));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // A missing or unreadable local monitor cannot block reading inspection.
            }
        }
        return result;
    }
}
