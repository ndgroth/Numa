using Microsoft.ML;
using Microsoft.ML.AutoML;
using Microsoft.ML.Data;
using Microsoft.ML.SearchSpace;
using Microsoft.ML.SearchSpace.Option;
using Microsoft.ML.Trainers;
using Numa.Intelligence;

namespace Numa.Learning;

// ML.NET is isolated from live scoring. Training and evaluation share the
// runtime's bounded coefficient format and its schema validation.
public static partial class PredictionTrainer
{
    private sealed record Row(float Label, float[] Features);
    private sealed class Output { public float Score { get; set; } }

    // The host supplies a bounded snapshot in collection order. Its owner
    // controls storage and promotion, including the parent version check.
    public static async Task<byte[]?> RefineAsync(IReadOnlyList<byte[]> batches, byte[]? active,
        Action<string> report, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (batches.Count == 0) return null;
        if (batches.Count > PredictionSchema.MaxBatches) throw new InvalidDataException("Too many training batches.");
        var parsed = new PredictionBatch[batches.Count];
        for (int i = 0; i < batches.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            parsed[i] = PredictionFiles.DecodeBatch(batches[i]);
        }
        var current = active == null ? null : PredictionFiles.DecodePackage(active);
        var candidate = await TrainAsync(parsed, current, null, 2, report, token);
        token.ThrowIfCancellationRequested();
        return candidate == null ? null : PredictionFiles.EncodePackage(candidate);
    }

    internal static async Task<PredictionPackage?> TrainAsync(PredictionBatch[] batches, PredictionPackage? current,
        PredictionBatch[]? independent, uint seconds, Action<string> report, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var models = current?.Models.ToDictionary(m => m.Task) ?? [];
        var improved = 0;
        foreach (var group in batches.GroupBy(batch => batch.Rows[0].Task))
        {
            var task = group.Key;
            var test = independent?.Where(b => b.Rows[0].Task == task).ToArray();
            token.ThrowIfCancellationRequested();
            var result = await BenchmarkAsync(task, group.ToArray(), test, models.GetValueOrDefault(task), seconds, report, token);
            if (result == null) continue;
            models[task] = result;
            improved++;
        }
        token.ThrowIfCancellationRequested();
        if (improved == 0)
        {
            report("No tasks qualified. The active predictions are unchanged.");
            return null;
        }

        return new PredictionPackage(PredictionSchema.Version, Guid.NewGuid(), current?.Id,
            models.Values.OrderBy(m => m.Task).ToArray());
    }

    private static async Task<PredictionModel?> BenchmarkAsync(PredictionTask task, PredictionBatch[] batches,
        PredictionBatch[]? independent, PredictionModel? incumbent, uint seconds, Action<string> report, CancellationToken token)
    {
        // Split before flattening so all alternatives from a decision stay together.
        // Only training and validation rows are exposed to ML.NET and AutoML.
        int size = batches.Length / 5;
        int end = independent == null ? batches.Length - size : batches.Length;
        // A single large menu contributes multiple training rows. Limit the
        // cost of repeated fitting without splitting a comparison in half.
        int trainEnd = end - size;
        int start = trainEnd;
        for (int rows = 0; start > 0 && rows + batches[start - 1].Rows.Length <= 16384; )
            rows += batches[--start].Rows.Length;
        var train = batches[start..trainEnd];
        var validation = batches[(end - size)..end];
        var test = independent ?? batches[end..];
        bool rank = PredictionSchema.Ranking(task);
        static bool Suitable(PredictionBatch[] split) => split.Length >= PredictionSchema.MinimumTest &&
            split.SelectMany(b => b.Rows).Select(r => r.Label).Distinct().Take(2).Count() == 2;
        if (!Suitable(train) || !Suitable(validation) || !Suitable(test))
        {
            report($"{task} skipped. Each split needs {PredictionSchema.MinimumTest} complete batches with varying outcomes.");
            return null;
        }

        var candidate = await FitAsync(task, train, validation, incumbent, seconds, report, token);
        token.ThrowIfCancellationRequested();
        var testRows = test.SelectMany(b => b.Rows).ToArray();
        double error = Error(testRows, candidate);
        double baseline = Error(testRows, null);
        double? prior = incumbent == null ? null : Error(testRows, incumbent);
        bool pass = error < baseline && (prior == null || error < prior);
        report(FormattableString.Invariant(
            $"{task} · {train.Length} training, {validation.Length} validation, {test.Length} evaluation batches"));
        Metric(report, "Mean squared error", "G5", baseline, prior, error);
        double? topOne = null;
        if (rank)
        {
            double hit = TopChoice(test, candidate);
            topOne = hit;
            double usual = TopChoice(test, null);
            double? active = incumbent == null ? null : TopChoice(test, incumbent);
            pass &= hit >= usual && (active == null || hit >= active);
            Metric(report, "First choice correct", "P1", usual, active, hit);
        }
        candidate = candidate with { Assessment = PredictionCalibration.Assess(candidate, test, topOne) };
        pass &= candidate.Confidence >= PredictionSchema.MinimumConfidence;
        report(FormattableString.Invariant(
            $"  {candidate.AlgorithmName} / MAE {candidate.Assessment.MeanAbsoluteError:G5} / p95 absolute error {candidate.Assessment.P95AbsoluteError:G5} / confidence {candidate.Confidence:P1}"));
        if (candidate.CalibrationError is double calibration)
            report(FormattableString.Invariant($"  Expected calibration error {calibration:G5}"));
        report(pass ? "  Qualified." : "  Retained existing predictions.");
        return pass ? candidate with { TestCount = testRows.Length, Error = error, BaselineError = baseline } : null;
    }

    private static void Metric(Action<string> report, string name, string format, double baseline, double? incumbent, double score)
    {
        string Display(double value) => value.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
        var current = incumbent is double value ? $"incumbent {Display(value)} · " : "";
        report($"  {name} · baseline {Display(baseline)} · {current}candidate {Display(score)}");
    }

    private static double Error(PredictionSample[] rows, PredictionModel? model) => rows.Average(row =>
    {
        double delta = (model?.Predict(row.Features) ?? row.Baseline) - row.Label;
        return delta * delta;
    });

    private static double TopChoice(PredictionBatch[] test, PredictionModel? model) => test.Average(batch =>
        batch.Rows.OrderByDescending(row => model?.Predict(row.Features) ?? row.Baseline)
            .ThenByDescending(row => row.Baseline).First().Label);

    private static SdcaRegressionTrainer Trainer(MLContext ml, float regularization) =>
        ml.Regression.Trainers.Sdca(new SdcaRegressionTrainer.Options
        {
            NumberOfThreads = 1, MaximumNumberOfIterations = 100,
            L1Regularization = 0, L2Regularization = regularization, BiasLearningRate = 0
        });

    private static async Task<PredictionModel> FitAsync(PredictionTask task, PredictionBatch[] train,
        PredictionBatch[] validation, PredictionModel? incumbent, uint seconds, Action<string> report, CancellationToken token)
    {
        var ml = new MLContext(seed: 843);
        var schema = SchemaDefinition.Create(typeof(Row));
        schema[nameof(Row.Features)].ColumnType =
            new VectorDataViewType(NumberDataViewType.Single, PredictionSchema.Dimensions(task));
        IDataView Load(IEnumerable<PredictionSample> rows) =>
            ml.Data.LoadFromEnumerable(rows.Select(r =>
            {
                token.ThrowIfCancellationRequested();
                return new Row((float)r.Label, r.Features);
            }), schema);
        // Reserve a final slice of training history for calibration only.
        // Validation chooses the algorithm and the original or calibrated score.
        PredictionSample[] calibration = [];
        if (!PredictionSchema.Continuous(task))
        {
            int reserve = Math.Max(10, train.Length / 5);
            var prior = train[..^reserve];
            if (prior.SelectMany(b => b.Rows).Select(row => row.Label).Distinct().Take(2).Count() == 2)
            {
                calibration = train[^reserve..].SelectMany(b => b.Rows).ToArray();
                train = prior;
            }
        }
        var fitRows = train.SelectMany(b => b.Rows).ToArray();
        var strategy = Strategy(incumbent,fitRows);
        var trainingData = Load(fitRows);
        var validationRows = validation.SelectMany(b => b.Rows).ToArray();
        var validationData = Load(validationRows);

        var candidates = new List<PredictionModel>();
        void Add(Learner learner)
        {
            token.ThrowIfCancellationRequested();
            var model = learner.Model;
            if (!model.PortfolioValid || !(Math.Abs(model.Bias) <= 10000) ||
                model.Weights.Length != PredictionSchema.Dimensions(task) || model.Weights.Any(w => !(Math.Abs(w) <= 10000)))
                throw new InvalidDataException("Model exceeds the compact scoring contract.");
            var input = learner.ValidationProjection ?? validationData;
            var scores = ml.Data.CreateEnumerable<Output>(learner.Predictor.Transform(input), reuseRowObject: true);
            int i = 0;
            foreach (var output in scores)
            {
                token.ThrowIfCancellationRequested();
                double estimate = model.RawScore(validationRows[i++].Features);
                if (!double.IsFinite(estimate) || !float.IsFinite(output.Score) ||
                    Math.Abs(estimate - output.Score) > .0001 * Math.Max(1, Math.Abs(estimate)))
                    throw new InvalidDataException("Exported prediction scores differ from ML.NET.");
            }
            if (i != validationRows.Length) throw new InvalidDataException("Incomplete validation scores.");
            candidates.Add(model);
            if (PredictionCalibration.Calibrate(model, calibration) is { } calibrated) candidates.Add(calibrated);
            report($"{task} fitted {learner.Name} with verified scores.");
        }

        // Failure of an optional native trainer cannot remove the managed
        // linear baseline or cause an unevaluated model to be published.
        async Task Compare(string name, Func<Task<Learner>> fit)
        {
            token.ThrowIfCancellationRequested();
            try { Add(await fit()); }
            catch (Exception ex) when (!token.IsCancellationRequested && ex is
                DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or
                TypeInitializationException or NotSupportedException or InvalidOperationException or
                InvalidDataException or IOException or ArgumentException or TimeoutException or OperationCanceledException)
            {
                report($"{task} skipped {name} ({ex.GetType().Name}).");
            }
        }

        var anchor=Linear(task, "SDCA", Trainer(ml, .01f).Fit(trainingData));
        Add(anchor);
        foreach (var projection in Propose(fitRows,anchor.Model,token))
            await Compare(projection.Algorithm,()=>Task.FromResult(Projected(ml,task,fitRows,validationRows,projection,token)));
        if (strategy=="Drift recovery")
        {
            var recent=train[(train.Length/2)..].SelectMany(b=>b.Rows).ToArray();
            if (recent.Any(r=>r.Label!=recent[0].Label))
                await Compare("SDCA recent",()=>Task.FromResult(Linear(task,"SDCA recent",
                    Trainer(ml,.01f).Fit(Load(recent)))));
        }

        // Split the search budget between the linear and boosted families.
        // Challenge an incumbent FastTree or a stale model with LightGBM.
        await Compare("AutoML SDCA", async () => Linear(task, "AutoML SDCA",
            await SweepLinearAsync(ml,trainingData,validationData,seconds,token)));
        bool lightGbm=strategy=="Drift recovery" || incumbent?.Algorithm is "FastTree" or "AutoML FastTree";
        await Compare(lightGbm ? "AutoML LightGBM" : "AutoML FastTree",()=>
            SweepTreeAsync(task,ml,trainingData,validationData,lightGbm,seconds,token));
        if (!PredictionSchema.Continuous(task))
            await Compare("Logistic regression", () => Task.FromResult(Logistic(task, ml, trainingData)));
        await Compare("FastTree", () => Task.FromResult(Boosted(task, ml, trainingData, false)));
        await Compare("LightGBM", () => Task.FromResult(Boosted(task, ml, trainingData, true)));
        if (PredictionSchema.Ranking(task))
            await Compare("LambdaMART", () => Task.FromResult(Rank(task, ml, train, token)));

        return SelectCandidate(candidates,validation,validationRows,strategy,report,token);
    }

    private static async Task<RegressionPredictionTransformer<LinearRegressionModelParameters>> SweepLinearAsync(
        MLContext ml, IDataView train, IDataView validation, uint seconds, CancellationToken token)
    {
        var estimator = ml.Auto().CreateSweepableEstimator<TrainerOptions>(
            (context, options) => Trainer(context, options.Regularization),
            new SearchSpace<TrainerOptions>());
        var model=await SweepAsync(ml,estimator,train,validation,seconds,token);
        return model as RegressionPredictionTransformer<LinearRegressionModelParameters> ??
            throw new InvalidDataException("AutoML did not return an exportable linear regression model.");
    }

    private static async Task<ITransformer> SweepAsync(MLContext ml,SweepableEstimator estimator,
        IDataView train,IDataView validation,uint seconds,CancellationToken token)
    {
        var experiment = ml.Auto().CreateExperiment()
            .SetPipeline(ml.Transforms.CopyColumns("Features", "Features").Append(estimator))
            .SetRegressionMetric(RegressionMetric.MeanSquaredError, nameof(Row.Label))
            .SetDataset(train, validation)
            .SetMaxModelToExplore(seconds <= 2 ? 3 : 12)
            .SetTrainingTimeInSeconds(Math.Max(1u,seconds/2));
        var trial = await experiment.RunAsync(token);
        token.ThrowIfCancellationRequested();
        return trial.Model is TransformerChain<ITransformer> chain ? chain.LastTransformer : trial.Model;
    }

    internal sealed class TrainerOptions
    {
        [Range(0.001f, 1f, 0.1f)]
        public float Regularization { get; set; } = 0.1f;
    }
}
