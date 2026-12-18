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
                    when options.All(option => option is "--ollama" or "--automl"):
                    await ActionBenchmark.RunAsync(books, output, options.Contains("--automl"), options.Contains("--ollama"));
                    return 0;
                case ["--speech-sample", var edition, var sample]:
                    SpeechTraining.Export(edition, sample);
                    return 0;
                case ["--speech-train", var labels, var output]:
                    await SpeechTraining.FitAsync(labels, output);
                    return 0;
                default:
                    Console.Error.WriteLine("""
                        --actions <books directory> <results directory> [--ollama] [--automl]
                        --speech-sample <edition directory> <new labels file>
                        --speech-train <labelled file> <results directory>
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
