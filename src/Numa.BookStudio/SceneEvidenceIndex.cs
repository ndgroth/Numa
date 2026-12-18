using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

internal sealed record SourcePosition(int Chapter, int Index, string Text);
internal sealed record ParticipationPassage(string ParagraphId, string Text, string Narrative, int FocusStart);

// Keep source offsets and quoted words intact. Each excerpt ends at or before the scene's
// focal evidence. An adaptation can contain later material that is still private at entry.
internal sealed partial class SceneEvidenceIndex(ImportedBook source)
{
    private readonly Dictionary<string, SourcePosition> paragraphs = source.Chapters.SelectMany(c =>
        c.Paragraphs.Select((p, i) => (p.Id, Value: new SourcePosition(c.Number, i, p.Text))))
        .ToDictionary(p => p.Id, p => p.Value);
    private readonly Dictionary<int, ImportedChapter> chapters = source.Chapters.ToDictionary(c => c.Number);

    internal bool Locate(StudioEvidence citation, int chapter, out SourcePosition paragraph, out int end)
    {
        end = 0;
        if (!paragraphs.TryGetValue(citation.ParagraphId, out paragraph!) || paragraph.Chapter != chapter ||
            string.IsNullOrWhiteSpace(citation.Quote)) return false;
        var start = paragraph.Text.IndexOf(citation.Quote, StringComparison.Ordinal);
        if (start < 0) return false;
        end = start + citation.Quote.Length;
        return true;
    }

    internal IReadOnlyList<StudioEvidence> Context(SourcePosition focus, int end, int preceding = 2)
    {
        var context = new List<StudioEvidence>();
        for (var i = Math.Max(0, focus.Index - preceding); i <= focus.Index; i++)
        {
            var p = chapters[focus.Chapter].Paragraphs[i];
            var until = i == focus.Index ? end : p.Text.Length;
            var start = Math.Max(0, until - 1200);
            if (start > 0 && char.IsLowSurrogate(p.Text[start])) start++;
            context.Add(new(p.Id, p.Text[start..until]));
        }
        return context;
    }

    internal IReadOnlyList<ParticipationPassage> Through(AdaptedScene scene, int preceding = 2)
    {
        if (scene.Viewpoint == FullBookCompiler.BaselineId || scene.Evidence.FirstOrDefault() is not { } cue ||
            !Locate(cue, scene.Chapter, out var focus, out var end) || cue.Quote.Length is < 3 or > 1200 ||
            focus.Text.IndexOf(cue.Quote, end - cue.Quote.Length + 1, StringComparison.Ordinal) >= 0) return [];
        var parts = new List<ParticipationPassage>();
        var remaining = 1200;
        foreach (var excerpt in Context(focus, end, preceding).Reverse())
        {
            var text = excerpt.Quote;
            var original = paragraphs[excerpt.ParagraphId].Text;
            var focal = excerpt.ParagraphId == cue.ParagraphId;
            var until = focal ? end : original.Length;
            if (text.Length > remaining || string.IsNullOrWhiteSpace(text)) break;
            var narrative = Narration(original, until - text.Length, until);
            var boundary = SceneChange().Matches(narrative).LastOrDefault();
            var skip = boundary?.Index ?? 0;
            parts.Add(new(excerpt.ParagraphId, text[skip..], narrative[skip..],
                focal ? Math.Max(0, text.Length - cue.Quote.Length - skip) : -1));
            if (boundary != null) break;
            remaining -= text.Length + 1;
        }
        parts.Reverse();
        return parts;
    }

    internal static string Narration(string paragraph, int start, int end)
    {
        var chars = paragraph[start..end].ToCharArray();
        // A window can open or close in the middle of a quotation.
        var quoted = false;
        for (var i = 0; i < end; i++)
        {
            var c = paragraph[i];
            if (i >= start && (quoted || c is '"' or '“' or '”' or '«' or '»')) chars[i - start] = ' ';
            quoted = c switch { '“' or '«' => true, '”' or '»' => false, '"' => !quoted, _ => quoted };
        }
        foreach (var range in SpeechAttribution.QuotationRanges(paragraph[start..end]))
            chars.AsSpan(range).Fill(' ');
        return new string(chars);
    }

    internal static bool BreaksScene(string narrative) => SceneChange().IsMatch(narrative);

    [GeneratedRegex(@"(?:^|(?<=[.!?])\s+)(?:\*{3,}|#{2,}|meanwhile\b|elsewhere\b|the (?:next|following) (?:day|morning|night|evening)\b|later that\b|(?:(?:a|one|two|three|several|many|\d+) )?(?:minutes?|hours?|days?|weeks?|months?|years?) (?:later|earlier)\b|back (?:at|in) (?:the|his|her|their)\b)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 100)]
    private static partial Regex SceneChange();
}
