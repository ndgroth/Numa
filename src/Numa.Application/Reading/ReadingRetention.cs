using Microsoft.Extensions.Hosting;

namespace Numa.Web.Services;

// No database access. A quiet host must release old model responses and
// diagnostic snapshots even if it never receives another request.
public sealed class ReadingRetention(AiCreditAccess credits,TimeProvider clock) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(1),clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
            credits.RemoveExpired(clock.GetUtcNow());
    }
}
