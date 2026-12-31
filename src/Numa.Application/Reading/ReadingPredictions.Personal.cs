using System.Data.Common;
using System.Threading.Channels;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class ReadingPredictions
{
    private readonly IPersonalPredictionStore? personalStore;
    private readonly Channel<PersonalUpdate> personalQueue=Channel.CreateBounded<PersonalUpdate>(
        new BoundedChannelOptions(256) { SingleReader=true });
    private PersonalUpdate? pendingPersonal;

    private sealed record PersonalUpdate(string Owner,Guid ReadingId,int Revision,int Expected,
        PersonalModel Prior,PredictionBatch[] Batches,PersonalTest[] Tests,ReaderSignal? Signal);

    private sealed record PersonalSnapshot(int Revision,PersonalModel Reader,PersonalModel Reading,ReaderTaste[] Tastes);

    // Rebuilding from other live readings prevents double counting and drops
    // a deleted reading from the reader estimate on the next lookup.
    private static PersonalModel Decode(byte[]? payload)
    {
        try { return PersonalModel.Decode(payload); }
        catch (InvalidDataException) { return PersonalModel.Empty; }
    }

    private async Task<PersonalSnapshot?> LoadAsync(string owner,Reading state,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (personalStore==null || state.Preference!=ReaderPreference.Adaptive ||
            state.Id==Guid.Empty || state.Branch!=null || string.IsNullOrWhiteSpace(owner)) return null;
        return await LoadOwnedAsync(owner,state.Id,token);
    }

    private async Task<PersonalSnapshot?> LoadOwnedAsync(string owner,Guid id,CancellationToken token)
    {
        if (personalStore==null) return null;
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMilliseconds(250));
        try
        {
            var stored=await personalStore.PersonalPredictionsAsync(owner,id,limit.Token);
            if (stored==null) return null;
            var others=stored.OtherReadings.Take(IPersonalPredictionStore.MaxOtherReadings).Select(Decode).ToArray();
            var current=Decode(stored.Model);
            return new(stored.Revision,PersonalModel.Merge(others),current,
                others.Prepend(current).Select(m=>m.Taste).OfType<ReaderTaste>().ToArray());
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is OperationCanceledException or TimeoutException or IOException or DbException or InvalidDataException)
        {
            // A private lookup is optional evidence. Continue with the global release.
            return null;
        }
    }

    // Report the effective weights after both blending steps. No coefficients,
    // account keys or identifiers from other readings leave the server.
    internal async Task<IReadOnlyList<PersonalInfluence>> InfluenceAsync(string owner,Reading state,CancellationToken token)
    {
        if (await LoadAsync(owner,state,token) is not {} snapshot) return [];
        return Influences(snapshot);
    }

    private static PersonalInfluence[] Influences(PersonalSnapshot snapshot) =>
        Enum.GetValues<PredictionTask>().Where(PersonalModel.Supports).Select(task=>
        {
            double reading=snapshot.Reading.Weight(task,true);
            double reader=snapshot.Reader.Weight(task,false)*(1-reading);
            var test=snapshot.Reading.Comparison(task);
            return new PersonalInfluence(task.ToString(),
                PersonalModel.Transferable(task) ? snapshot.Reader.Samples(task) : null,
                snapshot.Reading.Samples(task),reader,reading)
            {
                Comparisons=test?.Cases??0,GeneralError=test?.General,ReaderError=test?.Reader,ReadingError=test?.Reading
            };
        }).ToArray();

    // Speculation and inspection may ask the model, but cannot teach it.
    internal async Task<PredictionEngine> ForReadingAsync(string owner,Reading state,CancellationToken token=default)
    {
        var global=Current;
        var snapshot=await LoadAsync(owner,state,token);
        return snapshot==null ? global : global.WithPersonal(snapshot.Reader,snapshot.Reading,null);
    }

    // A turn holds its projections until the guarded save. A failed write,
    // interrupted attempt or replay never enqueues private evidence.
    internal sealed class PersonalTurn
    {
        private readonly Lock gate=new();
        private List<PredictionBatch>? observations=[];
        private readonly Action<PredictionBatch[],PersonalTest[],ReaderSignal?> publish;
        internal PredictionEngine Engine { get; }

        internal PersonalTurn(PredictionEngine global,PersonalModel reader,PersonalModel reading,
            Action<PredictionBatch[],PersonalTest[],ReaderSignal?> publish)
        {
            this.publish=publish;
            Engine=global.WithPersonal(reader,reading,Collect);
        }

        private void Collect(PredictionBatch batch)
        {
            lock (gate)
                if (observations is { Count:<24 }) observations.Add(batch);
        }

        internal ReaderSignal? Signal { private get; set; }

        internal void Committed()
        {
            PredictionBatch[] rows;
            lock (gate)
            {
                if (observations==null) return;
                rows=observations.ToArray();
                observations=null;
            }
            if (rows.Length==0) return;
            publish(rows,rows.Select(Engine.Compare).OfType<PersonalTest>().ToArray(),Signal);
        }
    }

    internal async Task<PersonalTurn?> BeginTurnAsync(ReadingJob job,Reading state,CancellationToken token=default)
    {
        if (job.ReadingId!=state.Id || job.Revision is <0 or int.MaxValue) return null;
        var global=Current;
        var snapshot=await LoadAsync(job.Owner,state,token);
        if (snapshot==null || snapshot.Revision>job.Revision) return null;
        return new(global,snapshot.Reader,snapshot.Reading,(rows,tests,signal)=>
        {
            if (!personalQueue.Writer.TryWrite(new(job.Owner,job.ReadingId,job.Revision+1,
                snapshot.Revision,snapshot.Reading,rows,tests,signal))) Dropped();
        });
    }

    internal async Task FlushPersonalAsync(CancellationToken token)
    {
        if (personalStore==null) return;
        for (int i=0;i<64;i++)
        {
            token.ThrowIfCancellationRequested();
            if (pendingPersonal==null && !personalQueue.Reader.TryRead(out pendingPersonal)) return;
            var update=pendingPersonal;
            for (int attempt=0;attempt<3;attempt++)
            {
                var trained=update.Prior.Learn(update.Batches,update.Tests,update.Signal);
                if (await personalStore.SavePersonalPredictionsAsync(update.Owner,update.ReadingId,update.Revision,
                    update.Expected,trained.Encode(),token)) break;
                // Another turn may have advanced the model since this snapshot
                // was taken. Never resurrect a removed reading or learn twice.
                var latest=await personalStore.PersonalPredictionsAsync(update.Owner,update.ReadingId,token);
                if (latest==null || latest.Revision>=update.Revision || latest.Revision==update.Expected) break;
                if (attempt==2) { Dropped(); break; }
                update=update with {Expected=latest.Revision,Prior=Decode(latest.Model)};
            }
            pendingPersonal=null;
        }
    }
}
