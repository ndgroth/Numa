using Numa.Intelligence;
using Numa.Learning;

namespace Numa.Training;

// Exercise the real collector format, ML.NET, held-out gates and deployment
// without consulting any book, reader, provider or configured model directory.
internal static class PredictionTrainingChecks
{
    internal static async Task RunAsync(bool autoMl)
    {
        var root = Directory.CreateTempSubdirectory("numa-prediction-check-");
        try
        {
            string PathFor(string name) => Path.Combine(root.FullName, name);
            var samples = PathFor("training");
            var models = PathFor("models");
            var holdout = PathFor("independent");
            const int minimum = PredictionSchema.MinimumTest;
            PredictionTask[] tasks = [PredictionTask.RequestDuration, PredictionTask.Choice,
                PredictionTask.MemoryRelevance, PredictionTask.ContextChoice, PredictionTask.CharacterResponse];
            const PredictionTask last = PredictionTask.CharacterResponse;
            foreach (var task in tasks.Where(task => task != last))
            {
                Record(samples, task, minimum * 5);
                Record(holdout, task, minimum, independent: true);
            }
            Record(samples, last, minimum - 1);
            var file = await PredictionTraining.CycleAsync(samples, models, ["--holdout", holdout]);
            Require(file != null && PredictionFiles.Active(models) == null, "A dry run changed the live model.");
            var first = PredictionFiles.Read(file!);
            Require(first.Models.Length == tasks.Length - 1 && first.ParentId == null &&
                first.Models.All(m => m.Task != last && m.Valid && m.Confidence is > 0 and <= 1 &&
                    (PredictionSchema.Continuous(m.Task) ? m.CalibrationError == null : m.CalibrationError is >= 0 and <= 1) &&
                    m.TestCount == minimum * (PredictionSchema.Ranking(m.Task) ? 2 : 1)),
                "A task was fitted without independent evidence or a qualified task was omitted.");
            Require(first.Models.All(m=>m.Strategy=="Cold fit" && m.Experiments>=4 &&
                    m.Experiment!.Effects is [{Index:0,Increase:>0}] && m.TopFeatures.Count==1),
                "Validation importance failed to identify the only varying input.");
            PredictionTraining.Deploy(models, first);

            var extra = PathFor("additional");
            var watcher = new PredictionTraining.Watcher(extra, models, autoMl ? ["--automl", "--deploy"] : ["--deploy"]);
            Require(!await watcher.PollAsync(default), "An empty watch ran a training cycle.");
            Record(extra, last, minimum * 5);
            var report = new List<string>();
            var wire = PredictionFiles.Samples(extra).Select(PredictionFiles.EncodeBatch).ToArray();
            var winner = await PredictionTrainer.RefineAsync(wire, PredictionFiles.EncodePackage(first), report.Add, default);
            Require(winner != null && PredictionFiles.DecodePackage(winner) is { } updated &&
                updated.ParentId == first.Id && updated.Models.Length == tasks.Length &&
                report.Any(line => line.Contains(nameof(PredictionTask.CharacterResponse), StringComparison.Ordinal)) &&
                PredictionFiles.Active(models)?.Id == first.Id, "In-memory refinement failed or wrote an offline release.");
            Require(await watcher.PollAsync(default) && !await watcher.PollAsync(default),
                "The watch failed to train exactly once for a new log.");
            using (var stop = new CancellationTokenSource())
            {
                stop.Cancel();
                try
                {
                    await watcher.PollAsync(stop.Token);
                    throw new InvalidDataException("A cancelled watch checked for samples.");
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
            var active = PredictionFiles.Active(models);
            Require(active?.ParentId == first.Id && active.Models.Length == tasks.Length &&
                active.Models.Where(m => m.Task != last).All(m =>
                    m.Weights.SequenceEqual(first.Models.Single(previous => m.Task == previous.Task).Weights)),
                "Incremental deployment did not preserve the other tasks.");
            var bad = PathFor("bad");
            Record(bad, PredictionTask.DraftDuration, minimum * 5, perfectBaseline: true);
            Record(bad, PredictionTask.ResourcePressure, minimum * 5, constant: true);
            Record(bad, last, minimum * 5, perfectBaseline: true);
            await PredictionTraining.CycleAsync(bad, models, ["--deploy"]);
            Require(PredictionFiles.Active(models)?.Id == active!.Id,
                "A weak, flat or unchanged candidate replaced the current package.");

            var ranking = PathFor("ranking");
            Record(ranking, PredictionTask.Choice, 4 * minimum);
            // A well-fitted scorer puts the second alternative first throughout
            // this evaluation. It improves squared error but loses on first hits.
            for (var i = 0; i < minimum; i++)
            {
                var leftWins = i < 3 * minimum / 5;
                var left = leftWins ? .48f : .1f;
                PredictionFiles.Append(ranking, new([
                    new(PredictionTask.Choice, Features(PredictionTask.Choice, left), leftWins ? 1 : 0, 1),
                    new(PredictionTask.Choice, Features(PredictionTask.Choice, 1 - left), leftWins ? 0 : 1, 0)
                ]));
            }
            Require(await PredictionTraining.CycleAsync(ranking, PathFor("empty-models"), []) == null,
                "A lower error score hid a regression in the preferred alternative.");

            Require(PredictionFiles.Rollback(models) == first.Id && PredictionFiles.Active(models)?.Id == first.Id,
                "Rollback failed to restore the previous package.");
            try
            {
                await PredictionTraining.CycleAsync(samples, models, ["--holdout", Path.Combine(samples, ".")]);
                throw new InvalidDataException("A duplicate holdout directory was accepted.");
            }
            catch (ArgumentException) { }
            await PortfolioAsync();
            await ExperimentsAsync();
            Console.WriteLine("Passed training, calibration, compact scoring, held-out evaluation, deployment and rollback.");
        }
        finally { root.Delete(recursive: true); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    private static async Task PortfolioAsync()
    {
        const PredictionTask task = PredictionTask.CharacterResponse;
        var messages = new List<string>();
        // A middle band has two boundaries that one linear score cannot learn.
        // The worker must be able to fit, serialize and replay the actual tree.
        var wire = Enumerable.Range(0, 120).Select(i =>
        {
            float signal = i % 5 / 5f + .1f;
            double label = signal is > .2f and < .8f ? 1 : 0;
            return PredictionFiles.EncodeBatch(new([new(task, Features(task, signal), label, .5)]));
        }).ToArray();
        var winner = await PredictionTrainer.RefineAsync(wire, null, messages.Add, default);
        Require(messages.Any(m => m.Contains("fitted Logistic regression", StringComparison.Ordinal)) &&
                messages.Any(m => m.Contains("fitted AutoML SDCA", StringComparison.Ordinal)),
            "The binary model comparison omitted a managed candidate.");
        bool native = messages.Any(m => m.Contains("fitted FastTree", StringComparison.Ordinal) ||
            m.Contains("fitted LightGBM", StringComparison.Ordinal));
        if (native)
        {
            var model = PredictionFiles.DecodePackage(winner ?? throw new InvalidDataException("No tree winner.")).Models.Single();
            Require(model.Algorithm is "FastTree" or "LightGBM" or "AutoML FastTree" && model.Trees?.Length is > 0 and <= 8 &&
                model.Predict(Features(task, .1f)) < .5 && model.Predict(Features(task, .5f)) > .5 &&
                model.Predict(Features(task, .9f)) < .5 && model.CalibrationError is >= 0 and < .2,
                "The nonlinear candidate did not survive the compact export.");
            Require(messages.Any(m=>m.Contains("fitted AutoML FastTree",StringComparison.Ordinal)),
                "The boosted sweep failed on a machine with tree support. "+string.Join(" | ",messages));
            Console.WriteLine($"Passed {model.AlgorithmName} nonlinear export and scoring.");
        }

        var probe = new PredictionModel(task, new float[PredictionSchema.Dimensions(task)], 0, 20, .1, .2)
            { Algorithm = "FastTree", Trees = [[0, .5f, -1, -2, .2f, .8f]] };
        var snapshot = probe.Snapshot();
        probe.Trees![0][2] = 0;
        Require(!probe.Valid && snapshot.Valid && snapshot.Predict(Features(task, .1f)) < .5 &&
            !(snapshot with { Scale = double.NaN }).Valid &&
            !(snapshot with { Trees = [[999, .5f, -1, -2, 0, 1]] }).Valid &&
            !(snapshot with { Algorithm = "unknown" }).Valid,
            "A malformed split, calibration or algorithm escaped validation.");

        var all = Enum.GetValues<PredictionTask>().Select(t => new PredictionModel(t,
            new float[PredictionSchema.Dimensions(t)], 0, 100, .1, .2)
        {
            Algorithm = "FastTree",
            Trees = Enumerable.Range(0, 8).Select(_ => new float[]
            {
                0, .49328476f, 1, 2, 1, .29837659f, -1, -2, 2, .62345678f, -3, -4,
                .00154321f, -.08451234f, -.00361789f, .04093742f
            }).ToArray(),
            Assessment = new(100, 80, .12345678, .24680246, PredictionSchema.Continuous(t) ? null : .03,
                PredictionSchema.Ranking(t) ? .8 : null)
        }).ToArray();
        var bytes = PredictionFiles.EncodePackage(new(PredictionSchema.Version, Guid.NewGuid(), null, all));
        Require(bytes.Length <= PredictionSchema.MaxPackageBytes &&
                PredictionFiles.DecodePackage(bytes).Models.Length == all.Length,
            "Full model portfolio exceeded the deployment budget.");
        Console.WriteLine($"Verified {all.Length} compact ensembles in {bytes.Length} bytes.");
    }

    private static async Task ExperimentsAsync()
    {
        Require(ColdStartPressure.Predict([.3f,.6f,.2f,1,0,0,0])<.1 &&
            ColdStartPressure.Predict([.88f,.6f,.2f,1,0,0,0])>.65 &&
            ColdStartPressure.Predict([.3f,.6f,0,0,0,0,0])<.1 &&
            ColdStartPressure.Predict([.3f,.6f,.07f,1,0,0,0])>.65 &&
            ColdStartPressure.Predict([.3f,.6f,.07f,1,1,0,0])<.1 &&
            ColdStartPressure.Predict([float.NaN])==0,
            "The cold-start pressure prior failed an independent device case.");
        var observed=new List<PredictionBatch>();
        var scheduler=new PredictiveScheduler(TimeProvider.System);
        var learned=new PredictionEngine([new(PredictionTask.ResourcePressure,new float[7],.05f,20,.02,.1)],observed.Add);
        int Slots(PredictionEngine engine,int cpu)=>scheduler.Forecast("fixture",Guid.NewGuid(),"fixture",
            90000,4,false,0,cpu,8_000_000_000,4096,false,predictions:engine).Choices;
        Require(Slots(new([],observed.Add),88)==1 && Slots(learned,88)>1 && Slots(learned,94)==1 && observed.Count==0,
            "The cold-start prior leaked into observations, displaced a fitted model or weakened hard limits.");

        const PredictionTask task=PredictionTask.CharacterResponse;
        var old=new PredictionModel(task,new float[6],.9f,40,.01,.25);
        var prior=PredictionFiles.EncodePackage(new(PredictionSchema.Version,Guid.NewGuid(),null,[old]));
        var samples=Enumerable.Range(0,160).Select(i=>
        {
            float a=i%2,b=i/2%2;
            return PredictionFiles.EncodeBatch(new([new(task,[a,b,0,0,0,0],a!=b?1:0,.5)]));
        }).ToArray();
        var events=new List<string>();
        var next=await PredictionTrainer.RefineAsync(samples,prior,events.Add,default);
        var model=PredictionFiles.DecodePackage(next ??
            throw new InvalidDataException("A recovery fit failed. "+string.Join(" | ",events))).Models.Single();
        Require(model.Strategy=="Drift recovery" && model.Experiments>4 &&
            events.Any(m=>m.Contains("fitted SDCA interaction",StringComparison.Ordinal)) &&
            events.Any(m=>m.Contains("fitted SDCA recent",StringComparison.Ordinal)) &&
            events.Any(m=>m.Contains(" ensembles.",StringComparison.Ordinal) && !m.Contains("and 0 ensembles",StringComparison.Ordinal)) &&
            model.TopFeatures.Count==2 && model.Predict([0,1,0,0,0,0])>.5 && model.Predict([1,1,0,0,0,0])<.5,
            "The recovery search missed the nonlinear interaction. "+string.Join(" | ",events));
        if (events.Any(m=>m.Contains("fitted LightGBM",StringComparison.Ordinal)))
            Require(events.Any(m=>m.Contains("fitted AutoML LightGBM",StringComparison.Ordinal)),
                "The LightGBM sweep failed. "+string.Join(" | ",events));

        var member=new PredictionModel(task,new float[6],0,0,0,0)
            { Algorithm="SDCA interaction",Product=new(0,1,1) };
        var mixed=old with {Bias=.25f,Partner=member,PartnerShare=.5,Experiment=model.Experiment};
        var saved=PredictionFiles.DecodePackage(PredictionFiles.EncodePackage(
            new(PredictionSchema.Version,Guid.NewGuid(),null,[mixed]))).Models.Single();
        Require(saved.Predict([1,1,0,0,0,0])==.625 && saved.Predict([0,0,0,0,0,0])==.125 &&
            !(mixed with {Partner=mixed}).Valid && !(mixed with {PartnerShare=1}).Valid &&
            !(mixed with {Partner=member with {Product=new(1,8,1)}}).Valid &&
            !(mixed with {Experiment=mixed.Experiment! with {Version=2}}).Valid &&
            !(mixed with {Experiment=new("Cold fit",1,[new(8,.2)])}).Valid,
            "An invalid blend, interaction or feature report escaped the package guard.");
        var snapshot=mixed.Snapshot();
        member.Weights[0]=1;
        mixed.Experiment!.Effects[0]=new(0,.01);
        Require(snapshot.Predict([1,0,0,0,0,0])==.125 &&
            snapshot.Experiment!.Effects[0]==saved.Experiment!.Effects[0],
            "A caller changed a deployed component or its explanation.");
        Console.WriteLine($"Passed synthetic pressure fallback, drift recovery, boosted AutoML, feature effects and ensemble replay ({model.AlgorithmName}).");
    }

    private static float[] Features(PredictionTask task, float signal, bool independent = false)
    {
        var features = new float[PredictionSchema.Dimensions(task)];
        features[0] = signal;
        features[1] = independent ? .7f : .3f;
        return features;
    }

    private static void Record(string directory, PredictionTask task, int count,
        bool independent = false, bool perfectBaseline = false, bool constant = false)
    {
        Directory.CreateDirectory(directory);
        for (var i = 0; i < count; i++)
        {
            float signal = (i + (independent ? 1 : 0)) % 2 == 0 ? .1f : .9f;
            PredictionSample Sample(float input, double baseline)
            {
                var features = Features(task, input, independent);
                double label = PredictionSchema.Continuous(task)
                    ? input * .7 + .1 : !constant && input >= .5 ? 1 : 0;
                return new(task, features, label, perfectBaseline ? label : baseline);
            }
            PredictionFiles.Append(directory, new(PredictionSchema.Ranking(task)
                ? [Sample(signal, 1), Sample(1 - signal, 0)]
                : [Sample(signal, .5)]));
        }
    }
}
