using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Numa.Author;

internal static partial class MarkdownDraft
{
    private sealed record Paragraph(int Chapter, int Start, int End, string Newline);

    [GeneratedRegex(@"^( {0,3})(#{1,6})(?:[ \t]+(.*)|$)")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^Chapter\s+(\d+)(?=\s|[:.\-–—#]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChapterTitle();

    [GeneratedRegex(@"^ {0,3}(`{3,}|~{3,})(.*)$")]
    private static partial Regex Fence();

    internal static string Apply(string source, IReadOnlyList<Proposal> changes)
    {
        var index = Paragraphs(source).ToLookup(
            paragraph => (paragraph.Chapter, Text: Lf(source[paragraph.Start..paragraph.End])));
        var insertions = new SortedDictionary<int, List<string>>();
        foreach (var change in changes)
        {
            var matches = index[(change.Chapter, Lf(change.Anchor))].ToList();
            if (matches.Count != 1)
                throw new FormatException($"Proposal '{change.Id}' matched {matches.Count} whole paragraphs in chapter {change.Chapter}; exactly one is required.");
            var match = matches[0];
            var lines = Lf(change.InsertAfter).Split('\n');
            if (lines.Any(line => string.IsNullOrWhiteSpace(line) || Heading().IsMatch(line) || Fence().IsMatch(line)))
                throw new FormatException($"Proposal '{change.Id}' must insert exactly one prose paragraph.");
            if (!insertions.TryGetValue(match.End, out var additions))
                insertions[match.End] = additions = [];
            additions.Add(match.Newline + match.Newline + string.Join(match.Newline, lines));
        }

        var output = new StringBuilder(source.Length);
        int copied = 0;
        foreach (var (position, additions) in insertions)
        {
            output.Append(source, copied, position - copied);
            foreach (var addition in additions) output.Append(addition);
            copied = position;
        }
        return output.Append(source, copied, source.Length - copied).ToString();
    }

    private static string Lf(string s) => s.ReplaceLineEndings("\n");

    private static List<Paragraph> Paragraphs(string source)
    {
        var result = new List<Paragraph>();
        var chapters = new HashSet<int>();
        int? chapter = null;
        int level = 0, start = -1, end = -1, cursor = 0;
        string lineBreak = "\n", paragraphBreak = "\n";
        string? fence = null;
        void Finish()
        {
            if (start >= 0)
                result.Add(new Paragraph(chapter!.Value, start, end, paragraphBreak));
            start = end = -1;
        }

        while (cursor < source.Length)
        {
            var index = source.AsSpan(cursor).IndexOfAny('\r', '\n');
            var next = index < 0 ? source.Length : cursor + index;
            var nextLine = next;
            if (nextLine < source.Length && source[nextLine] == '\r') nextLine++;
            if (nextLine < source.Length && source[nextLine] == '\n') nextLine++;
            var line = source[cursor..next];
            if (nextLine > next) lineBreak = source[next..nextLine];
            var lineStart = cursor;
            cursor = nextLine;

            var fenceLine = Fence().Match(line);
            if (fence is not null)
            {
                if (fenceLine.Success && fenceLine.Groups[1].Value[0] == fence[0] &&
                    fenceLine.Groups[1].Length >= fence.Length && string.IsNullOrWhiteSpace(fenceLine.Groups[2].Value))
                    fence = null;
                continue;
            }
            if (fenceLine.Success)
            {
                Finish();
                fence = fenceLine.Groups[1].Value;
                continue;
            }
            if (string.IsNullOrWhiteSpace(line))
            {
                Finish();
                continue;
            }
            var heading = Heading().Match(line);
            if (heading.Success)
            {
                Finish();
                var headingLevel = heading.Groups[2].Length;
                var numbered = ChapterTitle().Match(heading.Groups[3].Value);
                if (numbered.Success)
                {
                    if (!int.TryParse(numbered.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ||
                        !chapters.Add(parsed))
                        throw new FormatException($"Ambiguous or unsupported chapter heading '{line}'.");
                    chapter = parsed;
                    level = headingLevel;
                }
                else if (headingLevel <= level)
                {
                    chapter = null;
                }
                continue;
            }
            if (chapter is not null)
            {
                if (start < 0 && (line.StartsWith("    ", StringComparison.Ordinal) || line.StartsWith('\t')))
                    continue;
                if (start < 0) start = lineStart;
                end = next;
                paragraphBreak = lineBreak;
            }
        }
        Finish();
        return result;
    }
}
