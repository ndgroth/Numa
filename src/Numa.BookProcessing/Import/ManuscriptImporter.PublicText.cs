using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Numa.BookStudio;

internal static partial class ManuscriptImporter
{
    internal static ImportedBook ImportPublicText(byte[] bytes, string name, string title, string author,
        CancellationToken token, bool gutenberg = true)
    {
        token.ThrowIfCancellationRequested();
        if (bytes.Length is 0 or > MaximumTextBytes ||
            !StudioSource.Short(name, 200) || name.IndexOfAny(['/', '\\']) >= 0 || name.Any(char.IsControl) ||
            !Path.GetExtension(name).Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
            !StudioSource.Short(title, 200) || !StudioSource.Short(author, 160))
            throw new InvalidDataException("This catalogue text or its book details are invalid.");

        string text;
        try { text = Utf8.GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("The book is not UTF-8 text.", ex); }
        if (text.Contains('\0')) throw new InvalidDataException("This download is not plain text.");
        var scanned = !gutenberg && (text.Contains('\f') || name.EndsWith("_djvu.txt", StringComparison.OrdinalIgnoreCase));
        if (!gutenberg)
        {
            ValidateArchiveText(text);
            text = text.Replace("\f", "\n\n", StringComparison.Ordinal);
        }

        var blocks = new List<Block>();
        var paragraph = new StringBuilder();
        var started = !gutenberg;
        var ended = false;
        HashSet<string>? contents = null, outline = null;
        string? firstEntry = null;
        void Finish()
        {
            if (paragraph.Length == 0) return;
            blocks.Add(new(paragraph.ToString()));
            paragraph.Clear();
        }

        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } raw)
        {
            token.ThrowIfCancellationRequested();
            var line = raw.Trim();
            if (gutenberg && line.StartsWith("***", StringComparison.Ordinal) &&
                GutenbergBoundary().Match(line) is { Success: true } marker)
            {
                if (marker.Groups[1].Value.Equals("END", StringComparison.OrdinalIgnoreCase))
                {
                    ended = true;
                    break;
                }
                if (started) throw new InvalidDataException("The book contains multiple start markers.");
                started = true;
                continue;
            }
            if (!started) continue;
            if (line.Length == 0 || scanned && ArchivePageNumber().IsMatch(line))
            {
                Finish();
                continue;
            }
            // Some collections use unnumbered titles. Only discard a contents list
            // when its opening entry occurs again as a heading in the body.
            if (outline is null && blocks.Count < 50 && IsContents(line))
            {
                Finish();
                contents = new(StringComparer.OrdinalIgnoreCase);
                firstEntry = null;
                continue;
            }
            if (contents is not null)
            {
                firstEntry ??= line;
                if (contents.Count > 0 && paragraph.Length == 0 && line.Equals(firstEntry, StringComparison.OrdinalIgnoreCase))
                {
                    outline = contents;
                    contents = null;
                    blocks.Clear();
                }
                else if (line.Length > 200 || contents.Count >= 512) contents = null;
                else contents.Add(line);
            }
            if ((scanned || paragraph.Length == 0) && (PdfImporter.IsManuscriptHeading(line) || outline?.Contains(line) == true))
            {
                Finish();
                blocks.Add(new(line));
                continue;
            }
            if (paragraph.Length > 0 && !(scanned && paragraph[^1] == '-' && char.IsLower(line[0]))) paragraph.Append(' ');
            paragraph.Append(line);
        }
        if (gutenberg && (!started || !ended)) throw new InvalidDataException("The Project Gutenberg text is incomplete.");
        Finish();
        if (outline is null) MarkNumberedSections(blocks);
        var book = Build(name, Convert.ToHexString(SHA256.HashData(bytes)), title.Trim(), author.Trim(), blocks, outline);
        if (!gutenberg && !HasReadableProse(book)) throw new InvalidDataException("The archive text contains too little readable prose.");
        return book;
    }

    // Archive text has no standard wrapper. Reject HTML, error messages, and
    // binary controls before treating a successful HTTP response as a book.
    private static void ValidateArchiveText(string text)
    {
        var start = text.AsSpan().TrimStart();
        if (ArchiveError().IsMatch(start[..Math.Min(start.Length, 4096)]))
            throw new InvalidDataException("The archive returned a web page or error instead of a book.");
        foreach (var c in text)
            if (char.IsControl(c) && c is not ('\r' or '\n' or '\t' or '\f'))
                throw new InvalidDataException("The archive download is not plain text.");
    }

    private static bool HasReadableProse(ImportedBook book)
    {
        var words = 0;
        foreach (var paragraph in book.Chapters.SelectMany(c => c.Paragraphs))
            foreach (var _ in ArchiveWord().EnumerateMatches(paragraph.Text))
                if (++words >= 6) return true;
        return false;
    }

    private static void MarkNumberedSections(List<Block> blocks)
    {
        // A date or isolated page number is insufficient evidence to trim the opening.
        var first = blocks.FindIndex(b => b.Text is "I" or "I." or "1" or "1.");
        if (first < 0) return;
        var second = blocks[first].Text[0] == 'I' ? "II" : "2";
        if (blocks.FindIndex(first + 1, b => b.Text == second || b.Text == second + ".") < 0) return;
        for (var i = first; i < blocks.Count; i++)
            if (NumberedSection().IsMatch(blocks[i].Text)) blocks[i] = blocks[i] with { Heading = 1 };
    }

    [GeneratedRegex(@"^\*{3}\s*(START|END)\s+OF\s+(?:THE|THIS)\s+PROJECT\s+GUTENBERG\s+E(?:-?BOOK|TEXT)\b.*\*{3}$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex GutenbergBoundary();

    [GeneratedRegex(@"^(?:[IVXLCDM]{1,10}|[0-9]{1,4})\.?$", RegexOptions.NonBacktracking)]
    private static partial Regex NumberedSection();

    [GeneratedRegex(@"^(?:<|\{|\[\s*[\{""]|%PDF-|HTTP/|[45][0-9]{2}\s+[a-z]|access denied|permission denied|not found|" +
        @"bad gateway|service unavailable|too many requests|internal server error|error\b|the item you have requested|" +
        @"(?:this |the requested )?(?:item|file) (?:is )?(?:not |no longer )available)|<(?:!doctype|html|head|body|script)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ArchiveError();

    [GeneratedRegex(@"^(?:page\s+)?[\[\-–—]?\s*[0-9]{1,3}\s*[\]\-–—]?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ArchivePageNumber();

    [GeneratedRegex("[a-zA-Z]{2,}", RegexOptions.NonBacktracking)]
    private static partial Regex ArchiveWord();
}
