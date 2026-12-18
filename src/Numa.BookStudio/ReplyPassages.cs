using Numa.Core;

namespace Numa.BookStudio;

internal sealed record ReplyOpportunity(string Id, string Fingerprint, int Chapter, string Speaker, string Respondent,
    string ParagraphId, string? AfterQuote, int OpeningStart, int Cut, int Start, int End, string Opening, string Original, string Following);
internal sealed record ReplyAssessment(ReplyOpportunity? Opportunity, string? Reason);
internal sealed record ReplyPosition(string Id, string ParagraphId, string? AfterQuote, int OpeningStart, int Cut,
    int Start, int End, string Opening, string Original, string Following);

// Dialogue attribution works on trimmed paragraphs. Interventions and saved positions
// use the complete chapter, including indentation and the original paragraph breaks.
internal sealed class ReplyPassages
{
    private readonly ImportedChapter chapter;
    private readonly string hash;
    private readonly string text;
    private readonly Dictionary<string, (int Index, int Offset)> positions = [];
    private readonly StudioDraft draft;

    internal ReplyPassages(ImportedChapter chapter, string hash, StudioDraft draft)
    {
        this.chapter = chapter;
        this.hash = hash;
        this.draft = draft;
        text = string.Join("\n\n", chapter.Paragraphs.Select(p => p.Text));
        var offset = 0;
        foreach (var (index, p) in chapter.Paragraphs.Index())
        {
            positions.Add(p.Id, (index, offset));
            offset += p.Text.Length + 2;
        }
    }

    internal ReplyAssessment Assess(DialoguePair pair)
    {
        if (!pair.Explicit && !(pair.Opening.Cue == SpeakerCue.Reviewed && pair.Reply.Cue == SpeakerCue.Reviewed))
            return new(null, "Confirm both speakers before a reader can take a role.");
        var (position, reason) = Locate(pair);
        if (position == null) return new(null, reason);
        var (id, paragraph, anchor, openingStart, cut, start, end, opening, original, following) = position;
        var fingerprint = ManuscriptCast.Hash(new { hash, pair, openingStart, cut, start, end, Names = draft.Cast
            .Where(c => c.Id == pair.Opening.Actor || c.Id == pair.Reply.Actor).Select(c => new { c.Id, c.Name }) });
        return new(new(id, fingerprint, pair.Chapter, pair.Opening.Actor!, pair.Reply.Actor!, paragraph, anchor,
            openingStart, cut, start, end, opening, original, following), null);
    }

    internal (ReplyPosition? Position, string? Reason) Locate(DialoguePair pair)
    {
        if (!draft.IncludesCompleteSource) return (null, "Reply scenes need a complete manuscript route.");
        var first = pair.Opening;
        var reply = pair.Reply;
        var opening = first.Evidence.Quote[first.Start..first.End];
        var original = reply.Evidence.Quote[reply.Start..reply.End];
        if (!SpeechAttribution.IsQuotedLine(opening) || !SpeechAttribution.IsQuotedLine(original) ||
            original.Length > 302 || opening.Length > 502)
            return (null, "Choose two uninterrupted quotations with a reply of up to 300 characters.");

        var (firstIndex, firstOffset) = positions[first.Evidence.ParagraphId];
        var firstText = chapter.Paragraphs[firstIndex].Text;
        var openingStart = firstOffset + firstText.Length - firstText.TrimStart().Length + first.Start;
        var (index, offset) = positions[reply.Evidence.ParagraphId];
        var p = chapter.Paragraphs[index];
        var start = offset + p.Text.Length - p.Text.TrimStart().Length + reply.Start;
        var end = start + original.Length;
        if (end >= text.Length || text.AsSpan(end).IsWhiteSpace())
            return (null, "There is no following passage to return to in this chapter.");

        var cut = start;
        while (cut > 0 && char.IsWhiteSpace(text[cut - 1])) cut--;
        if (cut < offset && index > 0)
        {
            p = chapter.Paragraphs[index - 1];
            offset = positions[p.Id].Offset;
        }
        if (cut <= offset || cut == start)
            return (null, "There is no clean reading break before the answer.");
        var from = Math.Max(offset, cut - 350);
        if (char.IsLowSurrogate(text[from])) from++;
        var anchor = cut == offset + p.Text.Length ? null : text[from..cut];
        if (SourceInterventions.Boundary(chapter, p.Id, anchor) != cut)
            return (null, "The words before this answer do not identify a unique reading position.");
        var id = "reply-" + ManuscriptCast.Hash(new { pair.Chapter, reply.Evidence.ParagraphId, reply.Start })[..20];
        var to = Math.Min(end + 110, text.Length);
        if (char.IsHighSurrogate(text[to - 1])) to--;
        return (new(id, p.Id, anchor, openingStart, cut, start, end, opening, original, text[end..to]), null);
    }

    internal (string Before, string Between) Context(ReplyPosition position)
    {
        var from = Math.Max(0, position.OpeningStart - 200);
        if (char.IsLowSurrogate(text[from])) from++;
        return (text[from..position.OpeningStart], text[(position.OpeningStart + position.Opening.Length)..position.Start]);
    }
}
