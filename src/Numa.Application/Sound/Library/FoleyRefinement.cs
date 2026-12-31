using System.Collections.Frozen;
using System.Data.Common;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Numa.Web.Services;

// Both hosts use the same bounded, immutable selection index. Opening a page
// never fetches a recording catalogue, trains a model or contacts a provider.
public sealed class FoleyRefinement(ISoundCatalogueStore catalogue,ILogger<FoleyRefinement> log,
    ReadingPredictions? predictions=null,BookCatalog? books=null) : BackgroundService
{
    private const int MaximumClips=4096;
    private volatile ListeningLibrary? current;
    private readonly FoleyPreferences preferences=new(predictions);
    internal ListeningLibrary? Current => current;

    internal async Task RefreshAsync(CancellationToken token)
    {
        var clips=await catalogue.ListClipsAsync("",true,0,MaximumClips,token);
        if (current?.SameInventory(clips)==true) return;
        var replacement=new ListeningLibrary(clips,preferences);
        token.ThrowIfCancellationRequested();
        current=replacement;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(3));
        var initialized=false;
        do
        {
            try
            {
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                limit.CancelAfter(TimeSpan.FromSeconds(15));
                await RefreshAsync(limit.Token);
                if (!initialized && current!=null && predictions!=null && books!=null &&
                    catalogue is IFoleyExampleStore store and IFoleyPreparationStore sheets)
                {
                    if (books.Latest.Count==0)
                        await Task.Delay(TimeSpan.FromSeconds(5),limit.Token);
                    if (books.Latest.Count>0)
                    {
                        await FoleyExamples.SeedAsync(books,sheets,store,current,limit.Token);
                        initialized=true;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is DbException or IOException or InvalidOperationException or InvalidDataException
                or OperationCanceledException or TimeoutException)
            {
                log.LogWarning("Sound catalogue refresh unavailable ({Reason}). Retaining current direction.",ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

internal sealed partial class ListeningLibrary
{
    private readonly FoleyLibraryIndex index;
    private readonly FrozenDictionary<string,SoundClip> clips;
    private readonly FoleyPreferences preferences;
    internal SoundscapeLibrary Soundscapes { get; }

    internal ListeningLibrary(IReadOnlyList<SoundClip> source,FoleyPreferences preferences)
    {
        clips=source.Where(c=>c.Approved && !c.CastSpecific).ToFrozenDictionary(c=>c.Id);
        index=new FoleyLibraryIndex(source);
        Soundscapes=new SoundscapeLibrary(clips.Values,LoopSetting);
        this.preferences=preferences;
        inventory=source;
    }

    private readonly IReadOnlyList<SoundClip> inventory;
    internal bool SameInventory(IReadOnlyList<SoundClip> source) => inventory.SequenceEqual(source);

    // A trusted editorial tag is the only permission to carry earlier audio
    // across a viewpoint boundary. A prompt alone cannot establish that the
    // recording is free of dialogue or private events.
    internal string? LoopSetting(string id)
    {
        if (!clips.TryGetValue(id,out var clip) || clip.Loop!=true) return null;
        const string prefix="public-bed:";
        var reviewed=clip.Keywords.Split(',',StringSplitOptions.TrimEntries)
            .Where(s=>s.StartsWith(prefix,StringComparison.Ordinal)).Take(2).ToArray();
        if (reviewed.Length!=1) return null;
        var kind=reviewed[0][prefix.Length..];
        return kind is "ship" or "waterfront" or "interior" or "garden" or "outdoor" or
            "library" or "clinic" or "inn" ? kind : null;
    }
}
