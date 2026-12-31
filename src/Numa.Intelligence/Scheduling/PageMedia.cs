namespace Numa.Intelligence;

// Numbers use the current moment's absolute word indices, just like narration.
// Start is inclusive. End is exclusive. A reflow or source cut gets a new key.
public sealed record MediaWindow(int Part,int Start,int End)
{
    internal bool Valid=>Part>=0 && Start>=0 && End>Start && End-Start<=8192;
}

public sealed record PageMediaEstimate(MediaWindow Page,SoundEstimate? Sound,PhotoEstimate? Photos,bool Mixed);

internal sealed partial class AiExecutor
{
    private readonly record struct MediaKey(Audience Scope,int Revision,MediaWindow Page);
    private sealed class MediaSlot(MediaWindow page,DateTimeOffset now)
    {
        internal DateTimeOffset Updated=now;
        internal PageMediaEstimate Report=new(page,null,null,false);
        internal long Mix,Preview;
    }
    private readonly Dictionary<MediaKey,MediaSlot> media=[];
    private const int PageLimit=6,ServiceLimit=512;
    private static readonly TimeSpan MediaLifetime=TimeSpan.FromMinutes(15);

    // All operations use the existing executor gate. A completion owns a specific
    // slot, so an evicted or deleted reading cannot be recreated by a late callback.
    private int PruneMedia()
    {
        int count=media.Count;
        var cutoff=clock.GetUtcNow()-MediaLifetime;
        foreach (var key in media.Where(p=>p.Value.Updated<cutoff).Select(p=>p.Key).ToArray()) media.Remove(key);
        return count-media.Count;
    }

    private MediaSlot OpenMedia(MediaKey key)
    {
        var now=clock.GetUtcNow();
        if (media.TryGetValue(key,out var existing) && now-existing.Updated<=MediaLifetime) return existing;
        var related=media.Where(p=>p.Key.Scope==key.Scope).ToArray();
        if (related.Length>=PageLimit) media.Remove(related.MinBy(p=>p.Value.Updated).Key);
        if (media.Count>=ServiceLimit) media.Remove(media.MinBy(p=>p.Value.Updated).Key);
        return media[key]=new(key.Page,now);
    }

    internal PageMediaEstimate? MediaFor(string owner,Guid reading,string digest,int revision,MediaWindow page)
    {
        lock (gate) return media.TryGetValue(new(new(owner,reading,digest),revision,page),out var slot) &&
            clock.GetUtcNow()-slot.Updated<=MediaLifetime ? slot.Report : null;
    }

    internal Action<SoundEstimate>? BeginMix(ReadingJob job,MediaWindow page,CancellationToken token)
    {
        if (!page.Valid || token.IsCancellationRequested) return null;
        var key=new MediaKey(new(job.Owner,job.ReadingId,job.EditionDigest),job.Revision,page);
        lock (gate)
        {
            var slot=OpenMedia(key);
            var sequence=++slot.Mix;
            return estimate=>
            {
                lock (gate)
                {
                    if (token.IsCancellationRequested || slot.Mix!=sequence || media.GetValueOrDefault(key)!=slot) return;
                    slot.Report=slot.Report with {Sound=estimate,Mixed=true};
                    slot.Updated=clock.GetUtcNow();
                }
            };
        }
    }

    internal Action<PhotoEstimate,SoundEstimate?>? BeginPage(ReadingJob job,MediaWindow page,CancellationToken token)
    {
        if (!page.Valid || token.IsCancellationRequested) return null;
        var key=new MediaKey(new(job.Owner,job.ReadingId,job.EditionDigest),job.Revision,page);
        lock (gate)
        {
            var slot=OpenMedia(key);
            if (slot.Report.Photos!=null && slot.Report.Sound!=null) return null;
            var sequence=++slot.Preview;
            return (photos,preview)=>
            {
                lock (gate)
                {
                    if (token.IsCancellationRequested || slot.Preview!=sequence || media.GetValueOrDefault(key)!=slot) return;
                    slot.Report=slot.Report with {Photos=photos,Sound=slot.Report.Sound ?? preview};
                    slot.Updated=clock.GetUtcNow();
                }
            };
        }
    }
}
