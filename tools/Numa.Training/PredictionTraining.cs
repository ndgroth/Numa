using Numa.Intelligence;
using Numa.Learning;

namespace Numa.Training;

internal static class PredictionTraining
{
    private sealed record Settings(string Samples, string Models, string? Holdout, bool AutoMl, bool Deploy);

    private static Settings Parse(string samples, string directory, string[] options)
    {
        string? holdout = null;
        var autoMl = false;
        var deploy = false;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--holdout" when holdout == null && i + 1 < options.Length &&
                    !options[i + 1].StartsWith("--", StringComparison.Ordinal):
                    holdout = options[++i];
                    RequireSeparateSamples(samples, holdout);
                    break;
                case "--automl" when !autoMl: autoMl = true; break;
                case "--deploy" when !deploy: deploy = true; break;
                default: throw new ArgumentException("Expected --holdout <test samples>, --automl or --deploy.");
            }
        }
        return new(samples, directory, holdout, autoMl, deploy);
    }

    internal sealed class Watcher(string samples, string directory, string[] options)
    {
        private readonly Settings settings = Parse(samples, directory, options);
        private long bytes;
        private long held;

        internal async Task<bool> PollAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            long next = PredictionFiles.SampleBytes(settings.Samples);
            long test = settings.Holdout == null ? 0 : PredictionFiles.SampleBytes(settings.Holdout);
            if (next == 0 || (settings.Holdout != null && test == 0) || (next <= bytes && test <= held))
                return false;
            await CycleAsync(settings, token);
            bytes = next;
            held = test;
            return true;
        }
    }

    internal static async Task WatchAsync(string samples, string directory, int minutes, string[] options)
    {
        var watcher = new Watcher(samples, directory, options);
        using var stop = new CancellationTokenSource();
        void Cancel(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            stop.Cancel();
        }
        Console.CancelKeyPress += Cancel;
        try
        {
            Console.WriteLine($"Checking for new prediction samples every {minutes} minutes. Press Ctrl+C to stop.");
            while (!stop.IsCancellationRequested)
            {
                await watcher.PollAsync(stop.Token);
                await Task.Delay(TimeSpan.FromMinutes(minutes), stop.Token);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { Console.CancelKeyPress -= Cancel; }
    }

    internal static Task<string?> CycleAsync(string samples, string directory, string[] options) =>
        CycleAsync(Parse(samples, directory, options), CancellationToken.None);

    private static async Task<string?> CycleAsync(Settings settings, CancellationToken token)
    {
        var (samples, directory, holdout, autoMl, deploy) = settings;
        var current = PredictionFiles.Active(directory);
        var package = await PredictionTrainer.TrainAsync(PredictionFiles.Samples(samples), current,
            holdout == null ? null : PredictionFiles.Samples(holdout), autoMl ? 8u : 2u, Console.WriteLine, token);
        if (package == null) return null;
        token.ThrowIfCancellationRequested();
        if (deploy)
        {
            Deploy(directory, package);
            return null;
        }
        var file = Path.Combine(directory, $"prediction-{package.Id:N}.candidate.json");
        PredictionFiles.Save(file, package);
        Console.WriteLine($"Saved {file}. The active predictions are unchanged.");
        return file;
    }

    internal static void Deploy(string directory, PredictionPackage candidate)
    {
        PredictionFiles.Deploy(directory, candidate);
        Console.WriteLine($"Deployed prediction package {candidate.Id}.");
    }

    private static void RequireSeparateSamples(string samples, string test)
    {
        static bool Contains(string root, string other)
        {
            var relative = Path.GetRelativePath(root, other);
            return !Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        }
        static string Resolve(string input)
        {
            var directory = new DirectoryInfo(input);
            return directory.Exists && directory.ResolveLinkTarget(returnFinalTarget: true) is { } target
                ? target.FullName : directory.FullName;
        }
        samples = Resolve(samples);
        test = Resolve(test);
        if (Contains(samples, test) || Contains(test, samples))
            throw new ArgumentException("Use disjoint directories for training and held-out samples.");
    }
}
