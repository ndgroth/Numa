namespace Numa.Intelligence;

// Decisions only narrow the configured writer pool. No additional generation
// or load requests are made for measuring or exploring a different width.
internal sealed class LocalCapacity
{
    internal readonly record struct Budget(int Slots,int? KeepWarmSeconds);
    private sealed class Service
    {
        internal int Samples;
        internal double MsPerToken,Failures;
        internal void Add(double? rate,bool failed)
        {
            if (rate is {} measured)
            {
                MsPerToken+=(measured-MsPerToken)/Math.Min(16,++Samples);
            }
            Failures=.8*Failures+(failed ? .2 : 0);
        }
    }

    private readonly Service[] widths=Enumerable.Range(1,8).Select(_=>new Service()).ToArray();
    private double interval,load,declineMiB;
    private int intervals,stable;
    internal DateTimeOffset? LastStart { get; private set; }

    internal void Record(int width,DateTimeOffset start,int? startup,int? tokens,double elapsed,
        bool failed,int? decline)
    {
        // Overlapping completions can arrive in the reverse of their start order.
        if (LastStart==null || start>LastStart)
        {
            if (LastStart is {} previous)
            {
                double gap=Math.Min(600,(start-previous).TotalSeconds);
                interval+=(gap-interval)/Math.Min(++intervals,8);
            }
            LastStart=start;
        }
        if (startup is >0) load=load==0 ? startup.Value : .75*load+.25*startup.Value;
        if (decline is >=0) declineMiB=Math.Max(.8*declineMiB,decline.Value);
        double? rate=!failed && tokens is >0 && elapsed>startup.GetValueOrDefault()
            ? (elapsed-startup.GetValueOrDefault())/tokens.Value : null;
        stable=failed ? 0 : (stable+1)%25;
        widths[Math.Clamp(width,1,8)-1].Add(rate,failed);
    }

    internal Budget Plan(int configured,DateTimeOffset now,PreparationResources? sample,ExecutorForecast? forecast)
    {
        int slots=Math.Clamp(configured,1,8);
        if (sample!=null && !sample.Fresh(now)) sample=null;
        if (sample is {LowMemory:true} or {LowVram:true}) return new(1,0);
        bool recent=LastStart is {} last && now>=last && now-last<=TimeSpan.FromMinutes(30);
        if (sample?.CpuPercent>=90 || forecast?.VramPressure>=.65 || forecast?.FailureRisk>=.5)
            slots=1;
        // The observed fall in free memory is a headroom estimate, not peak
        // process allocation. Keep 512 MiB in reserve before adding workers.
        if (sample?.VramFreeMiB is >0 and {} free)
        {
            double perSlot=Math.Max(recent ? declineMiB : 0,(forecast?.VramPressure??0)*free);
            if (perSlot>0) slots=Math.Min(slots,Math.Clamp((int)Math.Min(8,(free-512)/perSlot),1,8));
        }
        // Occasionally re-check throughput with ordinary queued work if
        // the device still has room. No pressure limit can be raised here.
        if (recent && stable!=24)
        {
            // Compare observed throughput at adjacent widths. Throttle when
            // the next replica slows the pool or repeatedly fails under load.
            for (int i=1;i<slots;i++)
            {
                var old=widths[i-1];
                var next=widths[i];
                if (next.Failures>=.35 || old.Samples>=4 && next.Samples>=4 &&
                    next.MsPerToken/(i+1)>old.MsPerToken/i*1.10)
                {
                    slots=i;
                    break;
                }
            }
        }
        // Account for cold-start overhead when estimating useful residency.
        // Leave the provider default alone until four real requests arrive.
        int? retain=recent && intervals>=3
            ? interval>=300 ? 0 : (int)Math.Clamp(Math.Ceiling(2*interval+Math.Max(load,forecast?.StartupMs??0)/1000),30,300)
            : null;
        return new(slots,retain);
    }
}
