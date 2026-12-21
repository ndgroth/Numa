namespace Numa.Core;

// The offset follows a paragraph or an exact phrase within it. Store the complete original chapter.
public sealed record SourceIntervention(string ParagraphId, int Offset, string ActionId, string? AfterQuote = null)
{
    internal bool IsBoundary(string text)
    {
        if (Offset<1 || Offset>=text.Length || !char.IsWhiteSpace(text[Offset])) return false;
        if (AfterQuote is null) return text.AsSpan(Offset).StartsWith("\n\n",StringComparison.Ordinal);
        return !string.IsNullOrWhiteSpace(AfterQuote) && AfterQuote.Length<=350 &&
            text.AsSpan(0,Offset).EndsWith(AfterQuote,StringComparison.Ordinal);
    }
}
