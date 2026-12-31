using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Numa.Web.Services;

public sealed record ChapterExecutionOptions(bool External=false,bool Worker=false)
{
    public const string ExternalKey="Numa:Ai:ChapterWorkers:External";
    internal TimeSpan SweepDelay { get; init; } = TimeSpan.FromSeconds(15);
}

// Recover only deterministic work, using the same planning entry point as a
// successful turn. The queue contains no model permissions or candidate prose.
public sealed class ChapterRecovery(IChapterWorkStore pending, IReadingStore readings, BookCatalog catalog,
    ChapterPlanning planning, ILogger<ChapterRecovery> log, TimeProvider clock,
    IProfileEditionSource? profiles = null,ChapterExecutionOptions? options=null) : BackgroundService
{
    private const int BatchSize = 16;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromSeconds(options?.Worker==true ? 2 : 15);
            try
            {
                if (await RecoverAsync(stoppingToken)==BatchSize) delay=TimeSpan.FromSeconds(1);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested && ex is not OutOfMemoryException)
            {
                log.LogWarning("Chapter work was unavailable ({ErrorType}).",ex.GetType().Name);
            }
            await Task.Delay(delay,clock,stoppingToken);
        }
    }

    internal async Task<int> RecoverAsync(CancellationToken token)
    {
        var batch = await pending.ClaimChapterWorkAsync(BatchSize,token);
        // A claimed batch is in due-date order. Give each owner one window
        // before loading the next window for an account with many readings.
        var ordered=batch.Take(BatchSize).GroupBy(item=>item.Owner,StringComparer.Ordinal)
            .SelectMany(group=>group.Select((item,index)=>(item,index))).OrderBy(x=>x.index);
        foreach (var (item,_) in ordered)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                // A foreground edit, consent change, account transfer or
                // deletion may have happened since the claim was granted.
                var (owner,id,revision)=item;
                var window=await readings.ReadWindowAsync(owner,id,null,JournalWindow.Limit,token);
                var row=window.Row;
                if (row.Revision!=revision || row.Save.State.Id!=id || window.LastTurn!=window.CurrentTurn)
                    continue;
                var book=catalog.For(row.Save);
                if (profiles!=null) book=await profiles.ForReadingAsync(book,token);
                if (!ChapterPlanning.Eligible(book.Book,row.Save) || planning.Completed(owner,id,book.Digest,revision))
                {
                    await pending.CompleteChapterWorkAsync(id,revision,token);
                    continue;
                }
                // Failed or saturated workers leave the marker for a later
                // bounded attempt. Publication acknowledges the same revision.
                planning.Schedule(owner,book,row);
            }
            catch (Exception ex) when (!token.IsCancellationRequested && ex is not OutOfMemoryException)
            {
                log.LogWarning("Chapter recovery deferred a reading ({ErrorType}).",ex.GetType().Name);
            }
        }
        return batch.Count;
    }
}
