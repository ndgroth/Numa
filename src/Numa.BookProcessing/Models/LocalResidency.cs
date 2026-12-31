using Numa.Web.Services;

namespace Numa.BookStudio;

// Keep only the most recent measured load time in each class. A read-only
// observation is consumed by at most one real generation, on the current worker.
internal sealed class ModelStarts
{
    private readonly Lock gate = new();
    private string? identity;
    private bool? resident;
    private DateTimeOffset observed;
    private int? warm, cold;

    internal ModelResidency Observe(string key,ModelResidency sample)
    {
        lock (gate)
        {
            if (identity != key) { identity = key; warm = cold = null; }
            observed = sample.ObservedAt;
            resident = sample.Loaded;
            return sample with { WarmStartMs=warm,ColdStartMs=cold };
        }
    }

    internal bool? Before(string key)
    {
        lock (gate)
        {
            if (identity != key) return null;
            var value=resident;
            resident=null;
            return DateTimeOffset.UtcNow-observed <= TimeSpan.FromSeconds(10) ? value : null;
        }
    }

    internal void Record(string key,bool? loaded,double? elapsedMs)
    {
        if (loaded == null || elapsedMs is not (>=0 and <=180000)) return;
        lock (gate)
        {
            if (identity != key) return;
            int measured = (int)Math.Round(elapsedMs.Value,MidpointRounding.AwayFromZero);
            if (loaded.Value) warm=measured;
            else
            {
                cold=measured;
                if (warm is {} normal)
                    Numa.Intelligence.AiExecutionUsage.Measurement.RecordColdStart(Math.Max(0,measured-normal));
            }
        }
    }
}

internal static class LocalResidency
{
    internal static ModelResidency Unknown(string route,string model) =>
        new(route,model,null,null,null,null,null,DateTimeOffset.UtcNow,null,null);

}
