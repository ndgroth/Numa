using System.Threading.Channels;

namespace Numa.Web.Services;

// An operation sees one immutable global release. Identified private updates
// use a separate queue and never enter these global training batches.
public sealed partial class ReadingPredictions
{
    private readonly Channel<PredictionBatch> queue=Channel.CreateBounded<PredictionBatch>(
        new BoundedChannelOptions(512) { SingleReader=true });
    private volatile PredictionEngine current;
    internal PredictionEngine Current=>current;
    internal Guid? Version { get; private set; }
    private long dropped;
    private volatile LearningOverview? overview;
    internal LearningMonitor Monitor { get; }=new();
    public string WorkerStatus=>Monitor.Snapshot().State;
    internal LearningOverview? Overview=>overview is {} active
        ? active with { Health=Monitor.Snapshot(),Dropped=Interlocked.Read(ref dropped) } : null;
    internal void Update(StoredPredictions saved,PredictionEvaluation evaluation,string status)
    {
        var models=saved.Package==null ? [] : PredictionFiles.DecodePackage(saved.Package).Models;
        overview=evaluation.Describe(saved,models,status,Interlocked.Read(ref dropped));
    }

    internal void Status(string status)
    {
        if (overview is {} previous) overview=previous with {Status=status};
        else overview=new(null,status,0,0,[],[],Interlocked.Read(ref dropped));
    }

    public ReadingPredictions(IPersonalPredictionStore? personalStore=null)
    {
        this.personalStore=personalStore;
        current=new([],Collect);
    }
    internal ReadingPredictions(PredictionEngine engine)=>current=engine;

    private void Collect(PredictionBatch batch)
    {
        if (queue.Writer.TryWrite(batch)) { Monitor.Collected(); return; }
        Dropped();
    }

    private void Dropped()
    {
        Interlocked.Increment(ref dropped);
        StoryMetrics.DroppedSamples.Add(1);
    }

    internal IReadOnlyList<byte[]> Drain()
    {
        var batches=new List<byte[]>();
        while (batches.Count<IPredictionStore.MaxWriteBatches && queue.Reader.TryRead(out var batch))
            batches.Add(PredictionFiles.EncodeBatch(batch));
        return batches;
    }

    internal void Restore(StoredPredictions saved)
    {
        if (saved.Id==Version) return;
        if (saved.Id==null && saved.Package==null)
        {
            current=new([],Collect);
            Version=null;
            return;
        }
        if (saved.Package==null) throw new InvalidDataException("Missing active prediction package.");
        var release=PredictionFiles.DecodePackage(saved.Package);
        if (release.Id!=saved.Id) throw new InvalidDataException("Prediction release identity mismatch.");
        current=new(release.Models,Collect);
        Version=release.Id;
    }
}
