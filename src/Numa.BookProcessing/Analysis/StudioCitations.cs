using System.Text.RegularExpressions;

namespace Numa.BookStudio;

// Model replies may refer to a numbered source span. Always put its original wording in the draft.
internal sealed class StudioCitations
{
    internal sealed record Span(string Ref, string Text);
    internal sealed record Paragraph(string Id, List<Span> Spans);
    private readonly Dictionary<string, List<SourceSlice>> source;
    public List<Paragraph> Paragraphs { get; } = [];
    private readonly Dictionary<string, StudioEvidence> references = new(StringComparer.OrdinalIgnoreCase);

    internal static StudioCitations ThroughFocus(AdaptedScene scene, SourceParagraph paragraph)
    {
        var anchor = scene.Evidence.FirstOrDefault(e => e.ParagraphId == paragraph.Id)
            ?? throw new InvalidDataException($"Missing evidence for {scene.Title}.");
        var text = paragraph.Text;
        var quote = anchor.Quote;
        var start = text.IndexOf(quote, StringComparison.Ordinal);
        if (start < 0)
        {
            text = EditionCompiler.NormalizeSourceText(text);
            quote = EditionCompiler.NormalizeSourceText(quote);
            start = text.IndexOf(quote, StringComparison.Ordinal);
        }
        if (start < 0 || string.IsNullOrWhiteSpace(quote))
            throw new InvalidDataException($"The evidence for {scene.Title} has changed.");
        var end = start + quote.Length;
        var from = Math.Max(0, end - 1200);
        if (char.IsLowSurrogate(text[from])) from++;
        return new StudioCitations([new SourceSlice(paragraph.Id, text[from..end])]);
    }

    public StudioCitations(IEnumerable<SourceSlice> slices)
    {
        source = slices.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        foreach (var (id, parts) in source)
        {
            var spans = new List<Span>();
            foreach (var part in parts)
            {
                var rest = part.Text.Trim();
                while (rest.Length > 0)
                {
                    var end = Math.Min(150, rest.Length);
                    if (end < rest.Length)
                    {
                        var space = rest.LastIndexOf(' ', end - 1, end);
                        if (space > 25) end = space;
                        if (char.IsHighSurrogate(rest[end - 1])) end--;
                    }
                    var text = rest[..end].Trim();
                    var code = $"q{references.Count + 1}";
                    spans.Add(new(code, text));
                    references.Add(code, new(id, text));
                    rest = rest[end..].TrimStart();
                }
            }
            Paragraphs.Add(new(id, spans));
        }
    }

    public StudioEvidence Resolve(StudioEvidence? evidence)
    {
        if (evidence is null || string.IsNullOrWhiteSpace(evidence.ParagraphId) || string.IsNullOrWhiteSpace(evidence.Quote))
            throw new InvalidDataException("A citation is missing its paragraphId or quote. Copy a paragraph id and its q-reference.");
        var id = evidence.ParagraphId.Trim();
        var quote = evidence.Quote.Trim();
        if (!source.TryGetValue(id, out var parts))
            throw new InvalidDataException($"Unknown evidence paragraph '{id}'. Copy a paragraph id from the supplied source.");
        if (references.TryGetValue(quote.TrimStart('@'), out var span))
        {
            if (span.ParagraphId != id) throw new InvalidDataException($"Citation {quote} belongs to {span.ParagraphId}, not {id}. Copy the matching paragraph ID.");
            return span;
        }
        if (quote.Length <= 240)
        {
            foreach (var part in parts)
            {
                if (part.Text.Contains(quote, StringComparison.Ordinal)) return new(id, quote);
                var match = MatchOriginal(part.Text, quote);
                if (match is not null) return new(id, match);
            }
        }
        throw new InvalidDataException($"Quotation '{quote[..Math.Min(55, quote.Length)]}' is not consecutive text in {id}. Use a q-reference from that paragraph.");
    }

    public void ResolveList(List<StudioEvidence> citations, int maximum = 8)
    {
        StudioSource.Require(citations is { Count: > 0 } && citations.Count <= maximum, $"Supply between one and {maximum} evidence citations.");
        for (var i = 0; i < citations.Count; i++) citations[i] = Resolve(citations[i]);
    }

    private static string? MatchOriginal(string text, string quote)
    {
        const string words = @"[\p{L}\p{M}\p{Nd}]+";
        var expected = Regex.Matches(quote, words).Select(m => StudioSource.Key(m.Value)).ToArray();
        if (expected.Length < 2) return null;
        var actual = Regex.Matches(text, words).ToArray();
        for (var i = 0; i <= actual.Length - expected.Length; i++)
        {
            if (!actual.Skip(i).Take(expected.Length).Select(m => StudioSource.Key(m.Value)).SequenceEqual(expected)) continue;
            var last = actual[i + expected.Length - 1];
            var length = last.Index + last.Length - actual[i].Index;
            if (length <= 240) return text.Substring(actual[i].Index, length);
        }
        return null;
    }
}
