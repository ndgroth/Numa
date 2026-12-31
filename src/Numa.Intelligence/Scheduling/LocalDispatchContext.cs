namespace Numa.Intelligence;

// Forward scheduling metadata to an explicitly configured inference host.
// The context ends before the receiving agent is resumed.
internal sealed class LocalDispatchContext : IDisposable
{
    private static readonly AsyncLocal<LocalDispatchContext?> Flow=new();
    private readonly LocalDispatchContext? prior;
    internal static LocalDispatchContext? Current=>Flow.Value;
    internal ReadingJob Job {get;}
    internal ReadingPriority Priority {get;}
    internal DraftPriority? Selection {get;}

    internal LocalDispatchContext(ReadingJob job,ReadingPriority priority,DraftPriority? selection)
    {
        Job=job;
        Priority=priority;
        Selection=selection;
        prior=Flow.Value;
        Flow.Value=this;
    }

    public void Dispose()=>Flow.Value=prior;
}
