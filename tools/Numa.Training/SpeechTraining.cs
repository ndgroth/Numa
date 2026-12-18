using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Training;

internal static class SpeechTraining
{
    private sealed record LabelledFinding(string Book, string Edition, SpeechFinding Finding, bool? WorthReview);

    internal static void Export(string edition, string file)
    {
        var book = StoryPackage.Load(edition).Book;
        var rows = SpeechReview.Scan(book)
            .GroupBy(row => row.Chapter).SelectMany(group => group.Take(12)).Take(SpeechReview.Limit)
            .Select(row => new LabelledFinding(book.Id, book.Edition, row, null)).ToArray();
        LinearTraining.Write(file, rows);
        Console.WriteLine($"Exported {rows.Length} local review examples.");
    }

    internal static async Task FitAsync(string labels, string directory)
    {
        using var stream = File.OpenRead(labels);
        if (stream.Length is 0 or > 16 * 1024 * 1024) throw new InvalidDataException("Invalid speech review file size.");
        var rows = (JsonSerializer.Deserialize<LabelledFinding?[]>(stream, JsonSerializerOptions.Web) ?? [])
            .OfType<LabelledFinding>().Where(row => row.WorthReview.HasValue).ToArray();
        if (rows.Any(row => row.Finding?.Features is not { Length: SpeechReview.Dimensions } features ||
            features.Any(f => !float.IsFinite(f) || f < 0 || f > 1)) ||
            rows.DistinctBy(row => (row.Book, row.Edition, row.Finding.Scene, row.Finding.Offset)).Count() != rows.Length)
            throw new InvalidDataException("The speech review file contains invalid or repeated findings.");

        var groups = rows.GroupBy(row => (row.Book, row.Finding.Chapter))
            .OrderBy(group => group.Key.Book, StringComparer.Ordinal).ThenBy(group => group.Key.Chapter).ToArray();
        var train = groups.Where((_, i) => i % 3 != 0).SelectMany(group => group).ToArray();
        var held = groups.Where((_, i) => i % 3 == 0).SelectMany(group => group).ToArray();
        if (!held.Any(row => row.WorthReview == true) || !held.Any(row => row.WorthReview == false))
            throw new InvalidDataException("Label both outcomes across several chapters so the held-out chapters contain both.");

        var model = await LinearTraining.FitAsync(SpeechReview.ModelTask, SpeechReview.Dimensions,
            train.Select(row => new TrainingRow(row.WorthReview == true, row.Finding.Features)).ToArray(), []);
        var baseline = Evaluate(held, SpeechReview.Baseline);
        var candidate = Evaluate(held, features => model.Score(features));
        Directory.CreateDirectory(directory);
        LinearTraining.Write(Path.Combine(directory, "speech.candidate.json"), model);
        LinearTraining.Write(Path.Combine(directory, "speech-report.json"), new
        {
            Version = 1, Training = train.Length, HeldOut = held.Length, Baseline = baseline, Candidate = candidate
        });
        Console.WriteLine($"Held-out average precision was {baseline:P1} for speech cues and {candidate:P1} for ML.NET.");
    }

    private static double Evaluate(LabelledFinding[] held, Func<float[], float> score)
    {
        var hit = 0;
        double sum = 0;
        foreach (var (row, index) in held.OrderByDescending(row => score(row.Finding.Features))
                     .Select((value, i) => (value, i + 1)))
        {
            if (row.WorthReview == true) sum += (double)++hit / index;
        }
        return sum / hit;
    }
}
