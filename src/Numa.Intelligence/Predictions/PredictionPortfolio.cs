using System.Text.Json.Serialization;

namespace Numa.Intelligence;

internal sealed record FeatureEffect(int Index,double Increase);
internal sealed record PredictionExperiment(string Strategy,int Candidates,FeatureEffect[] Effects)
{
    public int Version { get; init; } = 1;
    internal bool Valid(int dimensions) =>
        Version==1 && Strategy is "Cold fit" or "Refinement" or "Drift recovery" && Candidates is >0 and <=128 &&
        Effects is {Length:<=3} && Effects.All(e=>e!=null && e.Index>=0 && e.Index<dimensions &&
            e.Increase is >0 and <=1) && Effects.DistinctBy(e=>e.Index).Count()==Effects.Length;
}

internal sealed record FeatureProduct(int Left,int Right,float Weight);

// Scores are checked on complete held-out decisions, not on training rows.
internal sealed record PredictionAssessment(int Batches, int Correct, double MeanAbsoluteError,
    double P95AbsoluteError, double? CalibrationError, double? TopOne)
{
    internal bool Valid(PredictionTask task, int count) => Batches >= PredictionSchema.MinimumTest && Batches <= count &&
        Correct >= 0 && Correct <= Batches && MeanAbsoluteError is >= 0 and <= 1 &&
        P95AbsoluteError is >= 0 and <= 1 &&
        (PredictionSchema.Continuous(task) ? CalibrationError == null : CalibrationError is >= 0 and <= 1) &&
        (PredictionSchema.Ranking(task) ? TopOne == (double)Correct / Batches : TopOne == null);

    // One-sided Wilson lower bound at 95%. This is held-out reliability
    // for the whole model, never a confidence interval for a single action.
    internal double LowerBound
    {
        get
        {
            const double z = 1.6448536269514722;
            double p = (double)Correct / Batches;
            return Math.Clamp((p + z * z / (2 * Batches) -
                z * Math.Sqrt((p * (1 - p) + z * z / (4 * Batches)) / Batches)) /
                (1 + z * z / Batches), 0, 1);
        }
    }
}

internal sealed partial record PredictionModel
{
    internal static bool Accurate(PredictionTask task,double label,double score) =>
        PredictionSchema.Continuous(task) ? Math.Abs(label-score)<=Math.Max(.03,.2*label) :
        (score>=.5)==(label==1);

    internal double Winner(PredictionBatch batch) => batch.Rows.OrderByDescending(row=>Predict(row.Features))
        .ThenByDescending(row=>row.Baseline).First().Label;

    internal bool Correct(PredictionBatch batch) => PredictionSchema.Ranking(Task)
        ? Winner(batch)==1 : batch.Rows.All(r=>Accurate(Task,r.Label,Predict(r.Features)));

    // Default values preserve the original version 2 coefficients.
    public string Algorithm { get; init; } = "SDCA";
    public float[][]? Trees { get; init; }
    public bool Sigmoid { get; init; }
    public double Scale { get; init; } = 1;
    public double Offset { get; init; }
    public PredictionAssessment? Assessment { get; init; }

    // Omit absent extensions so a version 2 model retains its original size.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PredictionExperiment? Experiment { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public FeatureProduct? Product { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PredictionModel? Partner { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public double PartnerShare { get; init; }
    internal int Experiments => Experiment?.Candidates ?? 0;
    internal string Strategy => Experiment?.Strategy ?? "Previous release";
    internal IReadOnlyList<(string Name,double Increase)> TopFeatures =>
        Experiment?.Effects.Select(e=>(PredictionFeatures.Name(Task,e.Index),e.Increase)).ToArray() ?? [];
    internal string AlgorithmName => Partner==null ? Algorithm : $"Ensemble ({Algorithm} + {Partner.Algorithm})";
    internal double Confidence => Assessment?.LowerBound ?? 0;
    internal double? CalibrationError => Assessment?.CalibrationError;
    internal double? TopOne => Assessment?.TopOne;
    internal PredictionModel Snapshot() => this with
    {
        Weights = [.. Weights], Trees = Trees?.Select(tree => tree.ToArray()).ToArray(),
        Experiment=Experiment==null ? null : Experiment with {Effects=[..Experiment.Effects]},
        Partner=Partner?.Snapshot()
    };

    private bool PartnerValid => Partner==null ? PartnerShare==0 :
        PartnerShare is .25 or .5 or .75 && Partner.Task==Task && Partner.Partner==null &&
        Partner.Experiment==null && Partner.Assessment==null && Partner.TestCount==0 &&
        Partner.Error==0 && Partner.BaselineError==0 && Partner.Weights?.Length==Weights.Length &&
        Partner.Weights.All(w=>Math.Abs(w)<=10000) && Math.Abs(Partner.Bias)<=10000 && Partner.PortfolioValid;

    internal bool PortfolioValid => Scale is > 0 and <= 1000 && Math.Abs(Offset) <= 1000 &&
        PartnerValid && (Experiment==null || Experiment.Valid(Weights.Length)) &&
        (Product==null || Algorithm=="SDCA interaction" && Product.Left>=0 && Product.Left<Product.Right &&
            Product.Right<Weights.Length && Math.Abs(Product.Weight)<=10000) &&
        (Assessment == null || Assessment.Valid(Task, TestCount)) &&
        (!Sigmoid || !PredictionSchema.Continuous(Task)) &&
        Algorithm switch
        {
            "SDCA" or "AutoML SDCA" or "SDCA selected" or "SDCA recent" => Trees == null,
            "SDCA interaction" => Trees==null && Product!=null,
            "Logistic regression" => Trees == null && Sigmoid,
            "FastTree" or "LightGBM" or "LambdaMART" or "AutoML FastTree" or "AutoML LightGBM" =>
                (Algorithm != "LambdaMART" || PredictionSchema.Ranking(Task) && Sigmoid) &&
                Trees is { Length: > 0 and <= 8 } && Trees.All(ValidTree) && Weights.All(w => w == 0),
            _ => false
        };

    // Each split contains feature index, threshold, left child and right child.
    // Children point forward to a split or to the complement of a leaf index.
    // The final N+1 values hold weighted leaves. Forward-only links bound the
    // evaluator even if a stored model has been damaged.
    private bool ValidTree(float[]? tree)
    {
        if (tree is not { Length: >= 6 and <= 16 } || tree.Length % 5 != 1 ||
            tree.Any(value => !float.IsFinite(value) || Math.Abs(value) > 10000)) return false;
        int splits = tree.Length / 5;
        int seen = 0;
        for (int i = 0; i < splits; i++)
        {
            float feature = tree[i * 4];
            if (feature != (int)feature || feature < 0 || feature >= Weights.Length) return false;
            for (int j = 2; j < 4; j++)
            {
                float index = tree[i * 4 + j];
                int child = (int)index;
                if (index != child || (child < 0 ? ~child > splits : child <= i || child >= splits)) return false;
                int key = 1 << (child + splits + 1);
                if ((seen & key) != 0) return false;
                seen |= key;
            }
        }
        return true;
    }

    internal double RawScore(float[] features)
    {
        double score = Bias;
        if (Trees == null)
        {
            for (int i = 0; i < features.Length; i++) score += (double)features[i] * Weights[i];
            if (Product is {} product)
                score += (features[product.Left]*features[product.Right]) * (double)product.Weight;
            return score;
        }
        foreach (var tree in Trees)
        {
            int node = 0;
            while (node >= 0)
            {
                int start = node * 4;
                node = (int)tree[start + (features[(int)tree[start]] <= tree[start + 1] ? 2 : 3)];
            }
            score += tree[tree.Length / 5 * 4 + ~node];
        }
        return score;
    }

    internal double Score(float[] features)
    {
        var value = RawScore(features) * Scale + Offset;
        var estimate=Sigmoid ? 1 / (1 + Math.Exp(-Math.Clamp(value, -60, 60))) : value;
        // The ensemble is a convex combination of two individually calibrated
        // forecasts in their common, normalized output space.
        return Partner==null ? estimate :
            (1-PartnerShare)*Math.Clamp(estimate,0,1)+PartnerShare*Partner.Predict(features);
    }
}
