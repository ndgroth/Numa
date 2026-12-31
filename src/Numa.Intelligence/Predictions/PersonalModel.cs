using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Intelligence;

internal sealed record PersonalTest(PredictionTask Task,int Cases,double General,double Reader,double Reading)
{
    internal bool Valid=>PersonalModel.Supports(Task) && Cases is >0 and <=128 &&
        General is >=0 and <=1 && Reader is >=0 and <=1 && Reading is >=0 and <=1;

    internal PersonalTest Include(PersonalTest next)
    {
        int n=Math.Min(Cases+1,128);
        return new(Task,n,General+(next.General-General)/n,Reader+(next.Reader-Reader)/n,
            Reading+(next.Reading-Reading)/n);
    }
}

// Each reading retains the sufficient statistics of a Bernoulli classifier.
// The reader model combines other readings without recounting the current one.
internal sealed class PersonalModel
{
    internal const int MaxBytes=32768;
    private const int Version=1;
    internal static readonly PersonalModel Empty=new([]);
    private readonly Dictionary<PredictionTask,Evidence> tasks;
    private readonly Dictionary<PredictionTask,PersonalTest> comparisons;
    internal ReaderTaste? Taste { get; }
    internal PersonalTest? Comparison(PredictionTask task)=>comparisons.GetValueOrDefault(task);
    private PersonalModel(Dictionary<PredictionTask,Evidence> tasks,
        Dictionary<PredictionTask,PersonalTest>? tests=null,ReaderTaste? taste=null)
    {
        this.tasks=tasks;
        comparisons=tests??[];
        Taste=taste;
    }

    internal static bool Transferable(PredictionTask task)=>task is PredictionTask.Choice or
        PredictionTask.ContextChoice or PredictionTask.DraftReuse or PredictionTask.ThreadInterest or
        PredictionTask.Pacing;
    internal static bool Supports(PredictionTask task)=>Transferable(task) || task is
        PredictionTask.CharacterMotivation or PredictionTask.EmotionalResponse or
        PredictionTask.RelationshipChange or PredictionTask.ThreadImportance;

    private sealed record Evidence(PredictionTask Task,long Batches,long Positive,long Negative,
        double[] Yes,double[] No)
    {
        internal bool Valid()
        {
            if (!Supports(Task) || Batches is <=0 or >1L<<40 || Positive<0 || Negative<0 ||
                Positive>Batches || Negative>Batches*StoryEngine.MaximumSuggestions) return false;
            int width=PredictionSchema.Dimensions(Task);
            if (Yes?.Length!=width || No?.Length!=width ||
                !Yes.All(v=>v>=0 && v<=Positive) || !No.All(v=>v>=0 && v<=Negative)) return false;
            long rows=Positive+Negative;
            if (rows<Batches || rows>Batches*StoryEngine.MaximumSuggestions) return false;
            if (PredictionSchema.Ranking(Task)) return Positive==Batches && Negative>=Batches;
            return Task==PredictionTask.DraftReuse || rows==Batches;
        }

        internal Evidence Add(Evidence other)
        {
            // Copy before changing any sums. In-flight predictions retain their old model.
            var combined=new Evidence(Task,Batches+other.Batches,Positive+other.Positive,Negative+other.Negative,
                [..Yes],[..No]);
            for (int i=0;i<Yes.Length;i++)
            {
                combined.Yes[i]+=other.Yes[i];
                combined.No[i]+=other.No[i];
            }
            if (!combined.Valid()) throw new InvalidDataException("Invalid combined prediction statistics.");
            return combined;
        }

        internal static Evidence From(PredictionBatch batch)
        {
            var first=batch.Rows[0];
            double[] yes=new double[first.Features.Length], no=new double[first.Features.Length];
            int positives=0;
            foreach (var row in batch.Rows)
            {
                if (row.Label==1) positives++;
                var totals=row.Label==1 ? yes : no;
                for (int i=0;i<totals.Length;i++) totals[i]+=row.Features[i];
            }
            return new(first.Task,1,positives,batch.Rows.Length-positives,yes,no);
        }

        internal double Estimate(float[] features)
        {
            // Normalised features are fractional observations. Shrink both class
            // means toward the pooled mean so constant context flags add no bias.
            double odds=Math.Log((Positive+1d)/(Negative+1d));
            for (int i=0;i<features.Length;i++)
            {
                double mean=(Yes[i]+No[i])/(Positive+Negative);
                if (mean is <=0 or >=1) continue;
                double yes=(Yes[i]+4*mean)/(Positive+4);
                double no=(No[i]+4*mean)/(Negative+4);
                double x=features[i];
                odds+=x*Math.Log(yes/no)+(1-x)*Math.Log((1-yes)/(1-no));
            }
            return 1/(1+Math.Exp(-Math.Clamp(odds,-30,30)));
        }
    }

    internal long Samples(PredictionTask task)=>tasks.GetValueOrDefault(task)?.Batches??0;
    internal bool Ready(PredictionTask task)=>Samples(task)>=ReaderPattern.MinimumDecisions;

    internal double Weight(PredictionTask task,bool reading)
    {
        if (!Ready(task) || !reading && !Transferable(task)) return 0;
        // Count complete decisions, not the number of options on each menu.
        // Preserve some general evidence even in an unusually long reading.
        long batches=Samples(task);
        return (reading ? .8 : .5)*batches/(batches+16d);
    }

    internal PredictionAnswer Blend(PredictionTask task,float[] features,PredictionAnswer prior,bool reading)
    {
        double weight=Weight(task,reading);
        if (weight==0) return prior;
        var estimate=tasks[task].Estimate(features);
        if (!double.IsFinite(estimate)) return prior;
        // A held-out confidence bound for the global model does not describe this blend.
        return new(prior.Score+weight*(estimate-prior.Score),0,true);
    }

    private static void Accumulate(Dictionary<PredictionTask,Evidence> result,Evidence next) =>
        result[next.Task]=result.TryGetValue(next.Task,out var prior) ? prior.Add(next) : next;

    internal PersonalModel Learn(IReadOnlyList<PredictionBatch> batches,PersonalTest[]? tests=null,ReaderSignal? choice=null)
    {
        Dictionary<PredictionTask,Evidence>? updated=null;
        foreach (var batch in batches)
        {
            if (batch.Rows is not {Length:>0 and <=StoryEngine.MaximumSuggestions} ||
                !Supports(batch.Rows[0].Task) || !PredictionSchema.Valid(batch)) continue;
            Accumulate(updated??=new(tasks),Evidence.From(batch));
        }
        if (updated==null) return this;
        var scores=new Dictionary<PredictionTask,PersonalTest>(comparisons);
        foreach (var t in tests??[])
            if (t.Valid && updated.ContainsKey(t.Task))
                scores[t.Task]=scores.TryGetValue(t.Task,out var prior) ? prior.Include(t) : t;
        var taste=choice is {Valid:true} && batches.Any(b=>b.Rows[0].Task==PredictionTask.Choice)
            ? ReaderTaste.Add(Taste,choice) : Taste;
        return new(updated,scores,taste);
    }

    internal static PersonalModel Merge(IEnumerable<PersonalModel> others)
    {
        Dictionary<PredictionTask,Evidence> result=[];
        foreach (var model in others)
            foreach (var data in model.tasks.Values)
                if (Transferable(data.Task)) Accumulate(result,data);
        return result.Count==0 ? Empty : new(result);
    }

    private sealed record Package(int Version,int Schema,Evidence[] Tasks)
    {
        public PersonalTest[] Scores { get; init; }=[];
        public ReaderTaste? Taste { get; init; }
    }
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Strict)
    {
        MaxDepth=6,PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        Converters={new JsonStringEnumConverter<PredictionTask>(allowIntegerValues:false)}
    };

    internal byte[] Encode()
    {
        var payload=JsonSerializer.SerializeToUtf8Bytes(
            new Package(Version,PredictionSchema.Version,[..tasks.Values.OrderBy(e=>e.Task)])
            {Scores=[..comparisons.Values.OrderBy(t=>t.Task)],Taste=Taste},Json);
        return payload.Length<=MaxBytes ? payload : throw new InvalidDataException("Oversized personal model.");
    }

    internal static PersonalModel Decode(byte[]? payload)
    {
        if (payload==null) return Empty;
        if (payload.Length is 0 or >MaxBytes) throw new InvalidDataException("Invalid personal model size.");
        Package? package;
        try { package=JsonSerializer.Deserialize<Package>(payload,Json); }
        catch (JsonException ex) { throw new InvalidDataException("Malformed personal model.",ex); }
        if (package is not {Version:Version,Schema:PredictionSchema.Version,Tasks:not null})
            throw new InvalidDataException("Incompatible personal model.");
        Dictionary<PredictionTask,Evidence> result=[];
        foreach (var item in package.Tasks)
            if (item==null || !item.Valid() || !result.TryAdd(item.Task,item))
                throw new InvalidDataException("Invalid personal prediction statistics.");
        if (package.Scores==null || package.Taste is { Valid:false }) throw new InvalidDataException("Invalid reader profile.");
        Dictionary<PredictionTask,PersonalTest> tests=[];
        foreach (var test in package.Scores)
            if (test==null || !test.Valid || !result.ContainsKey(test.Task) || !tests.TryAdd(test.Task,test))
                throw new InvalidDataException("Invalid personal comparison.");
        return result.Count==0 ? Empty : new(result,tests,package.Taste);
    }
}
