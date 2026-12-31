using Microsoft.ML;
using Microsoft.ML.Data;
using Numa.Intelligence;

namespace Numa.Learning;

public static partial class PredictionTrainer
{
    // Proposals depend only on training history. Calibration, validation,
    // chronological holdout and prospective shadow decisions remain separate.
    private static string Strategy(PredictionModel? incumbent,PredictionSample[] training)
    {
        if (incumbent==null) return "Cold fit";
        var recent=training[(training.Length/2)..];
        double error=Error(recent,incumbent);
        return error>Math.Min(incumbent.Error*1.25,Error(recent,null))+.001 ? "Drift recovery" : "Refinement";
    }

    private sealed record Projection(int[] Columns,(int Left,int Right)? Product)
    {
        internal string Algorithm=>Product==null ? "SDCA selected" : "SDCA interaction";

        internal float[] Apply(float[] features)
        {
            var values=new float[Columns.Length+(Product==null ? 0 : 1)];
            for (int i=0;i<Columns.Length;i++) values[i]=features[Columns[i]];
            if (Product is {} pair) values[^1]=features[pair.Left]*features[pair.Right];
            return values;
        }
    }

    // Pearson association squared. A constant column provides no evidence.
    private static double Association(PredictionSample[] rows,double[] targets,int left,int right=-1)
    {
        double x=0,y=0,xx=0,yy=0,xy=0;
        for (int i=0;i<rows.Length;i++)
        {
            var f=rows[i].Features;
            double a=right<0 ? f[left] : f[left]*f[right];
            double b=targets[i];
            x+=a; y+=b; xx+=a*a; yy+=b*b; xy+=a*b;
        }
        double n=rows.Length,vx=xx-x*x/n,vy=yy-y*y/n,cov=xy-x*y/n;
        return vx>1e-10 && vy>1e-10 ? cov*cov/(vx*vy) : 0;
    }

    private static IEnumerable<Projection> Propose(PredictionSample[] fit,PredictionModel anchor,CancellationToken token)
    {
        var rows=fit.TakeLast(4096).ToArray();
        var targets=rows.Select(r=>r.Label).ToArray();
        int width=anchor.Weights.Length;
        var varying=Enumerable.Range(0,width).Where(i=>rows.Any(row=>row.Features[i]!=rows[0].Features[i])).ToArray();
        var selected=varying.Select(i=>(Index:i,Signal:Association(rows,targets,i)))
            .Where(s=>s.Signal>.001).OrderByDescending(s=>s.Signal).Take(width/2)
            .Select(s=>s.Index).Order().ToArray();
        if (selected.Length>0) yield return new(selected,null);

        // Automatically propose the feature pair most associated with the
        // linear baseline's remaining error. Only one extra fit per task.
        var residual=rows.Select(r=>r.Label-anchor.RawScore(r.Features)).ToArray();
        (int Left,int Right)? pair=null;
        double best=.01;
        foreach (var i in varying)
        {
            token.ThrowIfCancellationRequested();
            foreach (var j in varying)
            {
                if (j<=i) continue;
                double strength=Association(rows,residual,i,j);
                if (strength<=best) continue;
                best=strength;
                pair=(i,j);
            }
        }
        if (pair!=null) yield return new(Enumerable.Range(0,width).ToArray(),pair);
    }

    // Fit on the compact projection. Expand its coefficients back into the
    // stable input schema, then verify every exported raw validation score.
    private static Learner Projected(MLContext ml,PredictionTask task,PredictionSample[] train,
        PredictionSample[] validation,Projection projection,CancellationToken token)
    {
        var schema=SchemaDefinition.Create(typeof(Row));
        schema[nameof(Row.Features)].ColumnType=new VectorDataViewType(NumberDataViewType.Single,
            projection.Columns.Length+(projection.Product==null ? 0 : 1));
        IDataView Load(PredictionSample[] rows)=>ml.Data.LoadFromEnumerable(rows.Select(r=>
        {
            token.ThrowIfCancellationRequested();
            return new Row((float)r.Label,projection.Apply(r.Features));
        }),schema);
        var fit=Trainer(ml,.01f).Fit(Load(train));
        var weights=new float[PredictionSchema.Dimensions(task)];
        for (int i=0;i<projection.Columns.Length;i++) weights[projection.Columns[i]]=fit.Model.Weights[i];
        var name=projection.Algorithm;
        return new(name,fit,new PredictionModel(task,weights,fit.Model.Bias,0,0,0)
        {
            Algorithm=name,
            Product=projection.Product is {} pair ? new(pair.Left,pair.Right,fit.Model.Weights[^1]) : null
        },Load(validation));
    }

    // Measure the effect of disturbing each input on a reproducible bounded
    // validation sample. Never inspect final test labels for explanations.
    private static FeatureEffect[] Importance(PredictionModel model,PredictionSample[] validation,CancellationToken token)
    {
        int count=Math.Min(512,validation.Length);
        var rows=Enumerable.Range(0,count).Select(i=>validation[(int)((long)i*validation.Length/count)]).ToArray();
        double before=Error(rows,model);
        var effects=new List<FeatureEffect>();
        int[] order=Enumerable.Range(0,count).ToArray();
        var random=new Random(843);
        var inputs=new float[model.Weights.Length];
        for (int column=0;column<inputs.Length;column++)
        {
            token.ThrowIfCancellationRequested();
            double loss=0;
            random.Shuffle(order);
            for (int i=0;i<count;i++)
            {
                rows[i].Features.CopyTo(inputs,0);
                inputs[column]=rows[order[i]].Features[column];
                double delta=model.Predict(inputs)-rows[i].Label;
                loss+=delta*delta;
            }
            double increase=loss/count-before;
            if (increase>1e-8) effects.Add(new(column,Math.Round(increase,9)));
        }
        return effects.OrderByDescending(e=>e.Increase).Take(3).ToArray();
    }

    private sealed record Validated(PredictionModel Model,double Top,double Loss);

    // Check the actual wire budget before opening the holdout. Leave room for
    // worst-case metrics, the three explanations and the version envelope.
    private static bool Fits(PredictionModel model)
    {
        const double value=.12345678901234568;
        int share=(PredictionSchema.MaxPackageBytes-512)/Enum.GetValues<PredictionTask>().Length;
        var measured=model with
        {
            Assessment=new(100000,50000,value,value,value,value),
            TestCount=1000000,Error=value,BaselineError=value,
            Experiment=new("Drift recovery",100,[new(10,value),new(11,value),new(12,value)])
        };
        return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(measured).Length+64<=share;
    }

    private static PredictionModel SelectCandidate(List<PredictionModel> candidates,PredictionBatch[] validation,
        PredictionSample[] rows,string strategy,Action<string> report,CancellationToken token)
    {
        var scored=new List<Validated>();
        void Score(PredictionModel model)
        {
            token.ThrowIfCancellationRequested();
            if (!Fits(model)) return;
            scored.Add(new(model,PredictionSchema.Ranking(model.Task) ? TopChoice(validation,model) : 0,
                Error(rows,model)));
        }
        foreach (var model in candidates) Score(model);
        IOrderedEnumerable<Validated> Ordered()=>scored.OrderByDescending(c=>c.Top).ThenBy(c=>Math.Round(c.Loss,12));
        var best=Ordered().First().Model;
        int singles=scored.Count;
        // Limit combinatorics. Challenge the best model with up to four
        // alternative families, calibrated independently before blending.
        var alternatives=Ordered().Select(c=>c.Model).Where(m=>m.Algorithm!=best.Algorithm)
            .DistinctBy(m=>m.Algorithm).Take(4).ToArray();
        foreach (var alternative in alternatives)
            foreach (var share in new[]{.25,.5,.75})
                Score(best with {Partner=alternative,PartnerShare=share});
        var winner=Ordered().First().Model;
        report($"{winner.Task} {strategy} compared {singles} single candidates and {scored.Count-singles} ensembles.");
        return winner with {Experiment=new(strategy,scored.Count,Importance(winner,rows,token))};
    }
}
