namespace Numa.Intelligence;

internal sealed record PreparationResources(DateTimeOffset MeasuredAt,double? CpuPercent,long? RamAvailableBytes,
    int? VramFreeMiB)
{
    internal bool Fresh(DateTimeOffset now) => MeasuredAt<=now && now-MeasuredAt<=TimeSpan.FromSeconds(30);
    internal bool Hold => RamAvailableBytes is >=0 and <256_000_000L;
    internal bool LowMemory => RamAvailableBytes is >=0 and <1_500_000_000L;
    internal bool LowVram => VramFreeMiB is >=0 and <512;
    internal bool Limit(bool warm) => CpuPercent>=90 || LowMemory || !warm && LowVram;
    internal float[] PressureFeatures(bool warm,int pending,bool battery) =>
        [(float)CpuPercent!.Value/100,Math.Min(1,RamAvailableBytes!.Value/8_000_000_000f),
         Math.Clamp(VramFreeMiB??0,0,8192)/8192f,VramFreeMiB.HasValue?1:0,
         warm?1:0,Math.Clamp(pending,0,8)/8f,battery?1:0];
}

internal sealed partial class AiExecutor
{
    // A page is admitted before the debounce. Dispatch one choice at a time
    // through the same owner rotation as model calls. This lane bounds the
    // analysis and storage work without ever holding an inference slot.
    private readonly ReadingWorkQueue preparationQueue=new(Math.Clamp(localSlots,1,8),capacity);
    private readonly HashSet<Preparation> preparations=[];

    // A draft, its repair and its review all use the page's original admission.
    // During a model call the page is already counted in active.
    private int Occupied => active.Count+preparations.Count(p=>!p.Inference);

    internal int PreparationDepth
    {
        get
        {
            lock (gate)
            {
                var ahead=active.Values.Count(job=>job.UsesWriterLane)+preparations.Count(p=>!p.Inference);
                return ahead/writers.Limit;
            }
        }
    }

    private bool CanAdmit(Audience audience,ReadingPriority priority)
    {
        var occupied=Occupied;
        if (occupied>=capacity) return false;
        // Keep space for other readers, including when a single account
        // submits foreground turns from many open tabs.
        var ownerLimit=capacity<=1 ? 1 : Math.Min(capacity-1,Math.Clamp(capacity/2,8,32));
        var owned=active.Values.Count(j=>j.Audience.Owner==audience.Owner)+
            preparations.Count(p=>!p.Inference && p.Position.Owner==audience.Owner);
        if (owned>=ownerLimit) return false;
        if (priority==ReadingPriority.Foreground) return true;
        if (occupied>=capacity-(capacity>1 ? Math.Max(1,capacity/8) : 0) ||
            owned>=Math.Min(8,Math.Max(1,ownerLimit-1))) return false;
        var same=active.Values.Count(j=>j.Audience==audience && j.Snapshot.CanCancel && j.Priority==priority);
        if (priority==ReadingPriority.Speculative)
            same+=preparations.Count(p=>!p.Inference && p.Position.Owner==audience.Owner &&
                p.Position.Reading==audience.Reading && p.Position.Digest==audience.Digest);
        return same<4;
    }

    internal Preparation? Admit(ReadingPreparation.Position position,CancellationTokenSource stop,
        Func<PreparationResources?>? resources)
    {
        lock (gate)
        {
            if (stop.IsCancellationRequested || !position.Settings.PrepareChoices || !position.Settings.Valid() ||
                !CanAdmit(new(position.Owner,position.Reading,position.Digest),ReadingPriority.Speculative)) return null;
            var page=new Preparation(this,position,stop,resources);
            preparations.Add(page);
            return page;
        }
    }

    internal sealed class Preparation(AiExecutor host,ReadingPreparation.Position position,
        CancellationTokenSource stop,Func<PreparationResources?>? resources) : IDisposable
    {
        internal ReadingPreparation.Position Position => position;
        internal CancellationTokenSource Stop => stop;
        internal DraftPriority? Running { get; private set; }
        internal bool Inference { get; set; }

        internal bool Matches(ReadingJob job) => job.Owner==position.Owner && job.ReadingId==position.Reading &&
            job.EditionDigest==position.Digest && job.Revision==position.Revision;

        internal PreparationResources? Sample() =>
            resources?.Invoke() is {} sample && sample.Fresh(host.clock.GetUtcNow()) ? sample : null;

        internal Task<bool> DispatchAsync(DraftPriority selection,bool alreadyPrepared,Func<Task> run)
        {
            async Task<bool> Start()
            {
                var sample=Sample();
                if (sample?.Hold==true) return false;
                var limited=sample?.Limit(host.Scheduler.Last(position.Owner,position.Reading)?.RecentlyUsed==true)==true;
                lock (host.gate)
                {
                    if (limited && (alreadyPrepared || host.preparations.Any(p=>p.Running!=null))) return false;
                    Running=selection;
                }
                try
                {
                    stop.Token.ThrowIfCancellationRequested();
                    await run().ConfigureAwait(false);
                    return true;
                }
                finally { lock (host.gate) Running=null; }
            }
            return host.preparationQueue.RunAsync(ReadingPriority.Speculative,Start,stop.Token,position.Owner);
        }

        public void Dispose()
        {
            lock (host.gate) host.preparations.Remove(this);
        }
    }
}
