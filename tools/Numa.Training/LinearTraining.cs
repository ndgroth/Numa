using System.Text.Json;
using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Trainers;
using Numa.BookStudio;
#if NUMA_AUTOML
using Microsoft.ML.AutoML;
using Microsoft.ML.SearchSpace;
using Microsoft.ML.SearchSpace.Option;
#endif

namespace Numa.Training;

internal sealed record TrainingRow(bool Label, float[] Features);

internal static class LinearTraining
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal static async Task<LinearModel> FitAsync(string task, int dimensions, TrainingRow[] train,
        TrainingRow[] validation, bool autoMl = false)
    {
        var context = new MLContext(seed: 843);
        var schema = SchemaDefinition.Create(typeof(TrainingRow));
        schema[nameof(TrainingRow.Features)].ColumnType =
            new VectorDataViewType(NumberDataViewType.Single, dimensions);
        if (train.Length < 4 || train.All(row => row.Label) || train.All(row => !row.Label))
            throw new InvalidDataException("Training needs examples of both outcomes.");
        var data = context.Data.LoadFromEnumerable(train, schema);
        var trainer = CreateTrainer(context, 0.1f);
        var predictor = autoMl
            ? await SweepAsync(context, data, context.Data.LoadFromEnumerable(validation, schema))
            : trainer.Fit(data);
        var linear = predictor.Model;
        var model = new LinearModel(1, task, linear.Weights.ToArray(), linear.Bias, 0, 0);
        var predictions = context.Data.CreateEnumerable<Prediction>(predictor.Transform(data), reuseRowObject: false).ToArray();
        if (!model.IsValid(task, dimensions) ||
            train.Where((row, i) => Math.Abs(model.Score(row.Features) - predictions[i].Score) > 0.0001f).Any())
            throw new InvalidDataException("Exported model scores differ from ML.NET.");
        return model;
    }

    private sealed class Prediction
    {
        public float Score { get; set; }
    }

    private static SdcaNonCalibratedBinaryTrainer CreateTrainer(MLContext context, float regularization) =>
        context.BinaryClassification.Trainers.SdcaNonCalibrated(new SdcaNonCalibratedBinaryTrainer.Options
        {
            L1Regularization = 0,
            L2Regularization = regularization,
            MaximumNumberOfIterations = 100,
            NumberOfThreads = 1
        });

    private static async Task<BinaryPredictionTransformer<LinearBinaryModelParameters>> SweepAsync(
        MLContext context, IDataView train, IDataView validation)
    {
#if NUMA_AUTOML
        var space = new SearchSpace<TrainerOptions>();
        var estimator = context.Auto().CreateSweepableEstimator<TrainerOptions>(
            (ml, options) => CreateTrainer(ml, options.Regularization), space);
        var experiment = context.Auto().CreateExperiment()
            .SetPipeline(context.Transforms.CopyColumns("Features", "Features").Append(estimator))
            .SetBinaryClassificationMetric(BinaryClassificationMetric.AreaUnderPrecisionRecallCurve, nameof(TrainingRow.Label))
            .SetDataset(train, validation)
            .SetTrainingTimeInSeconds(12);
        var trial = await experiment.RunAsync();
        var model = trial.Model is TransformerChain<ITransformer> chain ? chain.LastTransformer : trial.Model;
        return model as BinaryPredictionTransformer<LinearBinaryModelParameters> ??
            throw new InvalidDataException("AutoML did not return an exportable linear model.");
#else
        await Task.CompletedTask;
        throw new InvalidOperationException("Build with -p:EnableNumaAutoML=true to run AutoML.");
#endif
    }

#if NUMA_AUTOML
    public sealed class TrainerOptions
    {
        [Range(0.001f, 1f, 0.1f)]
        public float Regularization { get; set; } = 0.1f;
    }
#endif

    internal static void Write<T>(string path, T value)
    {
        using var stream = new FileStream(path, FileMode.CreateNew);
        JsonSerializer.Serialize(stream, value, Json);
    }
}
