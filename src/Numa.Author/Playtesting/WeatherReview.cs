using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Author;

internal static class WeatherReview
{
    public static async Task WriteAsync(string directory, string path)
    {
        if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a new JSON file for the weather review.");

        var (edition, _) = BookCatalog.LoadEditionFolder(directory);
        var book = edition.Book;
        var proposals = ManuscriptWeather.Analyze(book);
        // An author's partial outlook may intentionally withhold tomorrow's weather.
        var weather = new Dictionary<string, WeatherOutlook>(proposals, StringComparer.Ordinal);
        if (edition.Metadata.WeatherByScene is { } authored)
            foreach (var (id, outlook) in authored)
                weather[id] = outlook;

        var report = new
        {
            version = 1, bookId = book.Id, book.Edition, edition.Digest,
            fingerprint = edition.PublicationFingerprint(),
            weatherByScene = weather,
            differences = proposals.Where(pair => weather[pair.Key] != pair.Value)
                .Select(pair => new { scene = pair.Key, detected = pair.Value }),
            sound = book.Scenes.Where(scene => !PovChoices.IsPicker(book, scene))
                .Select(Sounds).Where(row => row.Ambience != null || row.Cues.Count > 0)
        };
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await JsonSerializer.SerializeAsync(stream, report, JsonSerializerOptions.Web);
        Console.WriteLine($"{weather.Count} scene outlooks for review, including {edition.Metadata.WeatherByScene?.Count ?? 0} authored entries.");
    }

    private sealed record Cue(string Sound, int Start, int Length, bool Authored);
    private sealed record SceneSounds(string Scene, int Chapter, string? Ambience, IReadOnlyList<Cue> Cues);

    private static SceneSounds Sounds(Scene scene)
    {
        var existing = scene.PassageSounds ?? [];
        var ambience = scene.Ambience is { } key && SoundDirector.IsWeatherCue(key) ? key : null;
        var cues = SoundDirector.MergeSourceSounds(scene.Passage, existing)
            .Where(c => SoundDirector.IsWeatherCue(c.Cue))
            .Select(c => new Cue(c.Cue, c.Start, c.Length, existing.Contains(c))).ToArray();
        return new SceneSounds(scene.Id, scene.Chapter, ambience, cues);
    }
}
