using Microsoft.ML;
using Microsoft.ML.AutoML;
using Microsoft.ML.Data;
using Microsoft.ML.SearchSpace;
using Microsoft.ML.SearchSpace.Option;
using Microsoft.ML.Trainers;
using Microsoft.ML.Trainers.FastTree;
using Microsoft.ML.Trainers.LightGbm;
using Numa.Intelligence;

namespace Numa.Learning;

public static partial class PredictionTrainer
{
    private sealed record RankedRow(float Label, float[] Features, uint GroupId);
    private sealed record Learner(string Name, ITransformer Predictor, PredictionModel Model,
        IDataView? ValidationProjection=null);

    private static Learner Linear(PredictionTask task, string name, RegressionPredictionTransformer<LinearRegressionModelParameters> predictor)
        => new(name, predictor, new PredictionModel(task, predictor.Model.Weights.ToArray(), predictor.Model.Bias, 0, 0, 0)
            { Algorithm = name });

    private static Learner Logistic(PredictionTask task, MLContext ml, IDataView train)
    {
        var cast = ml.Transforms.Conversion.ConvertType("Label", outputKind: DataKind.Boolean);
        var estimator = ml.BinaryClassification.Trainers.LbfgsLogisticRegression(
            new LbfgsLogisticRegressionBinaryTrainer.Options
            {
                NumberOfThreads = 1, MaximumNumberOfIterations = 50, L1Regularization = 0, L2Regularization = 1
            });
        var predictor = estimator.Fit(cast.Fit(train).Transform(train));
        var p = predictor.Model.SubModel;
        const string name = "Logistic regression";
        return new(name, predictor, new PredictionModel(task, p.Weights.ToArray(), p.Bias, 0, 0, 0)
            { Algorithm = name, Sigmoid = true });
    }

    private sealed class TreeOptions
    {
        [Range(3,8,6)]
        public int Trees { get; set; } = 6;
        [Range(2,4,3)]
        public int Leaves { get; set; } = 3;
        [Range(.05f,.45f,.25f)]
        public float Rate { get; set; } = .25f;
    }

    private static IEstimator<ITransformer> TreeTrainer(MLContext ml, bool lightGbm, TreeOptions options) =>
        lightGbm ? ml.Regression.Trainers.LightGbm(new LightGbmRegressionTrainer.Options
        {
            NumberOfIterations = options.Trees, NumberOfLeaves = options.Leaves, NumberOfThreads = 1,
            MinimumExampleCountPerLeaf = 4, MaximumBinCountPerFeature = 32, LearningRate = options.Rate,
            Seed = 843, Silent = true, Verbose = false, UseCategoricalSplit = false, HandleMissingValue = false
        }) : ml.Regression.Trainers.FastTree(new FastTreeRegressionTrainer.Options
        {
            NumberOfTrees = options.Trees, NumberOfLeaves = options.Leaves, NumberOfThreads = 1,
            MinimumExampleCountPerLeaf = 4, MaximumBinCountPerFeature = 32, LearningRate = options.Rate, Seed = 843
        });

    private static Learner Boosted(PredictionTask task, MLContext ml, IDataView train, bool lightGbm) =>
        ExportTree(task, TreeTrainer(ml,lightGbm,new() {Trees=8,Leaves=4,Rate=.2f}).Fit(train), "");

    private static Learner ExportTree(PredictionTask task,ITransformer model,string prefix) => model switch
    {
        RegressionPredictionTransformer<FastTreeRegressionModelParameters> fast =>
            Forest(task,prefix+"FastTree",fast,fast.Model.TrainedTreeEnsemble),
        RegressionPredictionTransformer<LightGbmRegressionModelParameters> light =>
            Forest(task,prefix+"LightGBM",light,light.Model.TrainedTreeEnsemble),
        _=>throw new InvalidDataException("The selected tree cannot be exported.")
    };

    private static async Task<Learner> SweepTreeAsync(PredictionTask task,MLContext ml,IDataView train,
        IDataView validation,bool lightGbm,uint seconds,CancellationToken token)
    {
        var estimator=ml.Auto().CreateSweepableEstimator<TreeOptions>(
            (context,options)=>TreeTrainer(context,lightGbm,options),new SearchSpace<TreeOptions>());
        var selected=await SweepAsync(ml,estimator,train,validation,seconds,token);
        return ExportTree(task,selected,"AutoML ");
    }

    private static Learner Rank(PredictionTask task, MLContext ml, PredictionBatch[] train, CancellationToken token)
    {
        var schema = SchemaDefinition.Create(typeof(RankedRow));
        schema[nameof(RankedRow.Features)].ColumnType =
            new VectorDataViewType(NumberDataViewType.Single, PredictionSchema.Dimensions(task));
        schema[nameof(RankedRow.GroupId)].ColumnType = new KeyDataViewType(typeof(uint), (ulong)train.Length);
        // A nonzero key identifies exactly one decision. ML.NET requires
        // contiguous query rows. Never create pairs across separate menus.
        var data = ml.Data.LoadFromEnumerable(train.SelectMany((batch, i) =>
        {
            token.ThrowIfCancellationRequested();
            return batch.Rows.Select(row => new RankedRow((float)row.Label, row.Features, (uint)i + 1));
        }), schema);
        var rank = ml.Ranking.Trainers.FastTree(new FastTreeRankingTrainer.Options
        {
            RowGroupColumnName = nameof(RankedRow.GroupId), NumberOfTrees = 8, NumberOfLeaves = 4,
            NumberOfThreads = 1, MinimumExampleCountPerLeaf = 4, MaximumBinCountPerFeature = 32,
            LearningRate = .2, Seed = 843
        }).Fit(data);
        return Forest(task, "LambdaMART", rank, rank.Model.TrainedTreeEnsemble);
    }

    private static Learner Forest(PredictionTask task, string name, ITransformer predictor, RegressionTreeEnsemble trained)
    {
        var trees = trained.Trees.Select((tree, i) =>
        {
            if (tree.CategoricalSplitFlags.Any(flag => flag))
                throw new InvalidDataException("A categorical tree cannot use the numeric scoring contract.");
            var values = new List<float>();
            for (int j = 0; j < tree.NumberOfNodes; j++)
            {
                values.Add(tree.NumericalSplitFeatureIndexes[j]);
                values.Add(tree.NumericalSplitThresholds[j]);
                values.Add(tree.LeftChild[j]);
                values.Add(tree.RightChild[j]);
            }
            values.AddRange(tree.LeafValues.Select(v => (float)(v * trained.TreeWeights[i])));
            return values.ToArray();
        }).ToArray();
        var model = new PredictionModel(task, new float[PredictionSchema.Dimensions(task)], (float)trained.Bias, 0, 0, 0)
            { Algorithm = name, Trees = trees, Sigmoid = name == "LambdaMART" };
        return new(name, predictor, model);
    }
}
