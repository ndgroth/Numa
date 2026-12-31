using Numa.Intelligence;

namespace Numa.Training;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            switch (args)
            {
                case ["--actions", var books, var output, .. var options]
                    when options.All(option => option is "--llama" or "--automl"):
                    await ActionBenchmark.RunAsync(books, output, options.Contains("--automl"), options.Contains("--llama"));
                    return 0;
                case ["--speech-sample", var edition, var sample]:
                    SpeechTraining.Export(edition, sample);
                    return 0;
                case ["--speech-train", var labels, var output]:
                    await SpeechTraining.FitAsync(labels, output);
                    return 0;
                case ["--predict-cycle", var samples, var models, .. var options]:
                    await PredictionTraining.CycleAsync(samples, models, options);
                    return 0;
                case ["--predict-watch", var samples, var models, var interval, .. var options]
                    when int.TryParse(interval, out var minutes) && minutes is >= 1 and <= 1440:
                    await PredictionTraining.WatchAsync(samples, models, minutes, options);
                    return 0;
                case ["--predict-deploy", var models, var candidate]:
                    PredictionTraining.Deploy(models, PredictionFiles.Read(candidate));
                    return 0;
                case ["--predict-rollback", var models]:
                    Console.WriteLine(PredictionFiles.Rollback(models) is { } id
                        ? $"Restored prediction package {id}."
                        : "Restored built-in predictions.");
                    return 0;
                case ["--predict-check"]:
                case ["--predict-check", "--automl"]:
                    await PredictionTrainingChecks.RunAsync(args.Length == 2);
                    return 0;
                default:
                    Console.Error.WriteLine("""
                        --actions <books directory> <results directory> [--llama] [--automl]
                        --speech-sample <edition directory> <new labels file>
                        --speech-train <labelled file> <results directory>
                        --predict-cycle <sample directory> <model directory> [--holdout <test samples>] [--automl] [--deploy]
                        --predict-watch <sample directory> <model directory> <minutes 1..1440> [--holdout <test samples>] [--automl] [--deploy]
                        --predict-deploy <model directory> <candidate file>
                        --predict-rollback <model directory>
                        --predict-check [--automl]
                        """);
                    return 2;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or InvalidOperationException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
