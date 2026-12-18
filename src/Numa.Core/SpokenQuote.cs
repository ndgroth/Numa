using System.Text.Json;

namespace Numa.Core;

public sealed record SpokenQuote(string CharacterId, string Quote)
{
    // A provider can suggest a speaker, never an asset or a replacement for the
    // manuscript. Ignore broken hints independently of the surrounding prose.
    public static List<SpokenQuote> Read(JsonElement? labels)
    {
        var quotes = new List<SpokenQuote>();
        if (labels is not { ValueKind: JsonValueKind.Array } array || array.GetArrayLength() > 32) return quotes;
        foreach (var label in array.EnumerateArray())
        {
            if (label.ValueKind == JsonValueKind.Object &&
                label.TryGetProperty("characterId", out var speaker) && speaker.ValueKind == JsonValueKind.String &&
                speaker.GetString() is { Length: > 0 and <= 120 } id &&
                label.TryGetProperty("quote", out var line) && line.ValueKind == JsonValueKind.String &&
                line.GetString() is { Length: > 0 and <= 2800 } quote && SpeechAttribution.IsQuotedLine(quote))
                quotes.Add(new(id, quote));
        }
        return quotes;
    }

    public static List<SpokenSpan> Bind(string text, IReadOnlyList<SpeakerCandidate> cast, IEnumerable<SpokenQuote> hints)
    {
        var matches = new List<SpokenSpan>();
        foreach (var hint in hints.Distinct())
        {
            if (hint is null || !cast.Any(c => c.Id == hint.CharacterId) ||
                !SpeechAttribution.IsQuotedLine(hint.Quote)) continue;
            var start = text.IndexOf(hint.Quote, StringComparison.Ordinal);
            if (start < 0 || text.LastIndexOf(hint.Quote, StringComparison.Ordinal) != start) continue;
            matches.Add(new(start, hint.Quote.Length, hint.CharacterId));
        }
        if (matches.Count == 0) return [];
        var inferred = SpeechAttribution.Find(text,cast);
        return matches.Where(m => !matches.Concat(inferred).Any(other => other != m &&
            m.Start < other.Start + other.Length && other.Start < m.Start + m.Length)).OrderBy(m => m.Start).ToList();
    }
}
