using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Web.Services;

// Authoring-only. Review one physical recording once and preserve all route
// locations so an editor can see the reach of a proposed replacement.
internal sealed class SpeechAudit(string folder, BookEdition book, SpeechListening? listening = null)
{
    internal sealed record Placement(int Chapter, string Scene, int Block, int Chunk, string Speaker);
    private sealed record Take(string Key, string Text, string Delivery, string? Locale, int? Register)
    {
        public List<Placement> Uses { get; } = [];
        public HashSet<string> Issues { get; } = [];
        public string? File { get; set; }
        public string? Sha256 { get; set; }
        public SpeechLevels? Levels { get; set; }
        public string? Phones { get; set; }
        public double? PhonesPerSecond { get; set; }
        public double? PeerDb { get; set; }
        public double? PeerPace { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? DirectedTake { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ListeningCheck? Listening { get; set; }
        [JsonIgnore] public string? Cast { get; init; }
    }

    private readonly Dictionary<string, Take> takes = [];
    private readonly SpeechPronunciationAudit pronunciation = new(folder, book);

    internal async Task<bool> InspectAsync(string path, ReadingSpeechRequest request,
        IReadOnlyDictionary<string,string>? words, Placement place, CancellationToken token)
    {
        var key = Path.GetFileNameWithoutExtension(path);
        if (takes.TryGetValue(key, out var previous))
        {
            previous.Uses.Add(place);
            return previous.File != null;
        }
        var take = new Take(key, request.Text, request.Delivery, request.Locale, request.Register)
            { Cast = request.Key, DirectedTake = request.Take };
        take.Uses.Add(place);
        takes.Add(key, take);
        byte[]? recording = null;
        try
        {
            if (!System.IO.File.Exists(path)) take.Issues.Add("Missing recording");
            else
            {
                var wave = recording = await PreparedSpeech.ReadWaveAsync(path, token);
                take.File = Path.GetRelativePath(folder, path).Replace('\\', '/');
                take.Sha256 = Convert.ToHexStringLower(SHA256.HashData(wave));
                take.Levels = SpeechLevels.Measure(MemoryMarshal.Cast<byte, short>(wave.AsSpan(44)));
                take.Issues.UnionWith(take.Levels.Concerns(request.Delivery,
                    request.Text.Contains('…') || request.Text.Contains("...", StringComparison.Ordinal)));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            take.Issues.Add("Invalid or unreadable WAV");
        }

        if (listening != null && recording != null)
            take.Listening = await listening.InspectAsync(request, key, take.Sha256!, recording, take.Issues, token);
        take.Phones = pronunciation.Inspect(request, words, take.File == null ? null : key, take.Issues);
        // Stress marks are letters in Unicode but not spoken segments.
        if (take.Phones != null && take.Levels is { ActiveMs: >= 40 } levels)
        {
            int phones = take.Phones.Count(c => char.IsLetter(c) && c is not ('ˈ' or 'ˌ'));
            if (phones >= 12)
            {
                take.PhonesPerSecond = Math.Round(1000d * phones / levels.ActiveMs, 2);
                if (take.PhonesPerSecond is < 4 or > 32) take.Issues.Add("Unusual pronunciation timing");
            }
        }
        return take.File != null;
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return (sorted[sorted.Length / 2] + sorted[(sorted.Length - 1) / 2]) / 2;
    }

    private void CompareVoices()
    {
        // Compare like performances. A whisper, change of register or short
        // interjection must not set the normal level for narrative speech.
        foreach (var group in takes.Values.Where(t => t.Levels is { ActiveMs: >= 550 })
                     .GroupBy(t => (t.Cast, t.Locale, t.Delivery, t.Register, t.DirectedTake)))
        {
            if (group.Count() < 8) continue;
            var db = Median(group.Select(t => t.Levels!.ActiveDb));
            var limit = Math.Max(6, 5 * Median(group.Select(t => Math.Abs(t.Levels!.ActiveDb - db))));
            foreach (var take in group)
            {
                take.PeerDb = Math.Round(db, 2);
                if (Math.Abs(take.Levels!.ActiveDb - db) > limit) take.Issues.Add("Inconsistent level");
            }

            var timed = group.Where(t => t.PhonesPerSecond != null).ToArray();
            if (timed.Length < 8) continue;
            var rate = Median(timed.Select(t => t.PhonesPerSecond!.Value));
            var tolerance = Math.Max(Math.Log(1.65), 5 * Median(timed.Select(t =>
                Math.Abs(Math.Log(t.PhonesPerSecond!.Value / rate)))));
            foreach (var take in timed)
            {
                take.PeerPace = Math.Round(rate, 2);
                if (Math.Abs(Math.Log(take.PhonesPerSecond!.Value / rate)) > tolerance)
                    take.Issues.Add("Unusual pronunciation timing");
            }
        }
    }

    internal async Task WriteAsync(int? chapter, string? scene, bool partial, CancellationToken token)
    {
        CompareVoices();
        foreach (var entry in pronunciation.Terms)
            if (entry.Example != null) takes[entry.Example].Issues.Add(entry.Reason);
        var name = $"{AuditionSheet.Safe(book.Id)}-{AuditionSheet.Safe(book.Edition)}-speech-audit";
        if (listening != null) name += "-listen-back";
        if (chapter != null) name += "-chapter-" + chapter;
        if (scene != null) name += "-scene-" + AuditionSheet.Safe(scene);
        if (partial) name += "-partial";
        int ready = takes.Values.Count(t => t.File != null);
        int review = takes.Values.Count(t => t.File != null && t.Issues.Count > 0);
        int bad = takes.Values.Count(t => t.Issues.Contains("Invalid or unreadable WAV"));
        int missing = takes.Count - ready - bad;
        var report = new
        {
            Version = 1, Book = book.Id, book.Edition, book.Title, chapter, scene, partial,
            Generated = DateTimeOffset.UtcNow, Name = name,
            Recognizer = listening == null ? null : LocalSpeechRecognition.Revision,
            Summary = new { Unique = takes.Count, Occurrences = takes.Values.Sum(t => t.Uses.Count),
                Ready = ready, Review = review, Invalid = bad, Missing = missing,
                Recognized = takes.Values.Count(t => t.Listening != null),
                Exact = takes.Values.Count(t => t.Listening?.Comparison.Differences.Count == 0),
                Retakes = takes.Values.Sum(t => t.Listening?.Candidates.Count ?? 0),
                Improved = takes.Values.Count(t => t.Listening?.Candidates.Any(c => c.Improved) == true),
                Issues = takes.Values.SelectMany(t => t.Issues).GroupBy(s => s).ToDictionary(g => g.Key, g => g.Count()) },
            pronunciation.Terms, pronunciation.Unused, pronunciation.AlphabetChecked, Takes = takes.Values
        };
        var json = JsonSerializer.Serialize(report, JsonSerializerOptions.Web);
        using var template = new StreamReader(typeof(SpeechAudit).Assembly.GetManifestResourceStream("Numa.SpeechAuditTemplate")!);
        var html = (await template.ReadToEndAsync(token)).Replace("/*numa*/", ReviewStyles.Css, StringComparison.Ordinal)
            .Replace("<!--payload-->", json, StringComparison.Ordinal);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, name);
        await PublishAsync(file + ".json", json, token);
        await PublishAsync(file + ".html", html, token);
        Console.WriteLine($"Speech audit found {ready} ready, {review} to review, {bad} invalid and {missing} missing recordings.");
        if (listening != null)
            Console.WriteLine($"Unique originals transcribed {report.Summary.Recognized}, normalized matches {report.Summary.Exact}, retakes {report.Summary.Retakes}, closer results {report.Summary.Improved}.");
        Console.WriteLine($"Private editorial report and listening queue written to {file}.json and {file}.html");
    }

    private static async Task PublishAsync(string path, string body, CancellationToken token)
    {
        var temporary = path + "." + Path.GetRandomFileName();
        try
        {
            await System.IO.File.WriteAllTextAsync(temporary, body, token);
            token.ThrowIfCancellationRequested();
            System.IO.File.Move(temporary, path, overwrite: true);
        }
        finally { System.IO.File.Delete(temporary); }
    }
}
