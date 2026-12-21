using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Numa.BookStudio;

internal static partial class ManuscriptImporter
{
    internal const long MaximumUploadBytes = 512L * 1024 * 1024;
    internal const int MaximumTextBytes = 16 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private sealed record Block(string Text, int Heading = 0);

    internal static async Task<ImportedBook> ImportAsync(string path, CancellationToken token, bool useOcr)
    {
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".pdf" => await Task.Run(() => PdfImporter.Import(path, token, useOcr), token),
            ".docx" => await ImportWordAsync(path, token),
            ".md" => ImportMarkdown(await File.ReadAllBytesAsync(path, token), Path.GetFileName(path), token),
            _ => throw new InvalidDataException("Choose a supported manuscript file.")
        };
    }

    internal static ImportedBook ImportMarkdown(byte[] bytes, string name, CancellationToken token)
    {
        if (bytes.Length is 0 or > MaximumTextBytes) throw new InvalidDataException("Use a Markdown manuscript up to 16 MiB.");
        string markdown;
        try { markdown = Utf8.GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("Save the Markdown manuscript as UTF-8.", ex); }
        var blocks = new List<Block>();
        var paragraph = new List<string>();
        string? title = null;
        bool contents = false;
        bool comment = false;
        void Finish()
        {
            if (paragraph.Count == 0) return;
            if (IsPipeTable(paragraph))
            {
                // The reader paginates plain text. Keep each row together and
                // omit the alignment markers from dialogue and sound analysis.
                for (var i = 0; i < paragraph.Count; i++)
                {
                    if (i == 1) continue;
                    var cells = paragraph[i][1..^1].Split('|', StringSplitOptions.TrimEntries);
                    blocks.Add(new(string.Join(" · ", cells.Select(VisibleMarkdown))));
                }
            }
            else blocks.Add(new(VisibleMarkdown(string.Join(" ", paragraph))));
            paragraph.Clear();
        }
        foreach (var raw in markdown.Split('\n'))
        {
            token.ThrowIfCancellationRequested();
            var line = raw.Trim();
            if (comment || line.StartsWith("<!--", StringComparison.Ordinal))
            {
                comment = !line.Contains("-->", StringComparison.Ordinal);
                continue;
            }
            if (Heading().Match(line) is { Success: true } heading)
            {
                Finish();
                var nameText = VisibleMarkdown(heading.Groups[2].Value);
                var level = heading.Groups[1].Length;
                if (level == 1 && title is null && blocks.Count == 0 && !PdfImporter.IsManuscriptHeading(nameText))
                {
                    title = nameText;
                    continue;
                }
                contents = IsContents(nameText);
                if (!contents) blocks.Add(new(nameText, level));
                continue;
            }
            if (contents) continue;
            if (line.Length == 0 || EditorialMarker().IsMatch(line) || line.StartsWith("![", StringComparison.Ordinal))
            {
                Finish();
                continue;
            }
            paragraph.Add(line.TrimStart('>').TrimStart());
        }
        Finish();
        return Build(name, Convert.ToHexString(SHA256.HashData(bytes)), title, null, blocks);
    }

    private static bool IsPipeTable(List<string> lines)
    {
        if (lines.Count < 3 || !lines[0].StartsWith('|')) return false;
        var borders = lines[0].Count(c => c == '|');
        if (borders < 3 || lines.Any(line => !line.StartsWith('|') || !line.EndsWith('|') ||
                line.Contains(@"\|", StringComparison.Ordinal) || line.Count(c => c == '|') != borders)) return false;
        return lines[1][1..^1].Split('|', StringSplitOptions.TrimEntries).All(cell =>
        {
            var value = cell.AsSpan();
            if (value.StartsWith(':')) value = value[1..];
            if (value.EndsWith(':')) value = value[..^1];
            return value.Length >= 3 && !value.ContainsAnyExcept('-');
        });
    }

    private static async Task<ImportedBook> ImportWordAsync(string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        var digest = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
        stream.Position = 0;
        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            if (archive.Entries.Count > 12000) throw new InvalidDataException("The DOCX contains too many entries.");
            var document = await ReadXml("word/document.xml", MaximumTextBytes) ??
                throw new InvalidDataException("The DOCX has no main document.");
            var ns = document.Root?.Name.Namespace ?? XNamespace.None;
            if (ns.NamespaceName is not ("http://schemas.openxmlformats.org/wordprocessingml/2006/main" or
                "http://purl.oclc.org/ooxml/wordprocessingml/main") || document.Root?.Element(ns + "body") is not { } body)
                throw new InvalidDataException("The DOCX has no readable document body.");
            var metadata = await ReadXml("docProps/core.xml", 128 * 1024);
            XNamespace dc = "http://purl.org/dc/elements/1.1/";
            var styles = await ReadXml("word/styles.xml", 1024 * 1024);
            var levels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var style in styles?.Root?.Elements(ns + "style") ?? [])
                if (style.Attribute(ns + "styleId")?.Value is { } id && Level(style.Element(ns + "pPr")) is > 0 and var level)
                    levels.TryAdd(id, level);

            var blocks = new List<Block>();
            var title = metadata?.Root?.Element(dc + "title")?.Value;
            foreach (var p in body.Descendants(ns + "p").Where(p => !p.Ancestors(ns + "p").Any()))
            {
                token.ThrowIfCancellationRequested();
                var props = p.Element(ns + "pPr");
                var style = props?.Element(ns + "pStyle")?.Attribute(ns + "val")?.Value ?? "";
                if (style.StartsWith("TOC", StringComparison.OrdinalIgnoreCase) || IsWordContents(p, ns)) continue;
                var text = string.Concat(p.Descendants().Where(node =>
                        (node.Name == ns + "t" || node.Name == ns + "tab" || node.Name == ns + "br") &&
                        node.Ancestors(ns + "p").FirstOrDefault() == p && !node.Ancestors(ns + "del").Any())
                    .Select(node => node.Name == ns + "t" ? node.Value : " ")).Trim();
                if (text.Length == 0) continue;
                var heading = Level(props);
                if (heading == 0) heading = levels.GetValueOrDefault(style);
                if (heading == 0 && WordHeading().Match(style) is { Success: true } match)
                    heading = match.Groups[1].Value[0] - '0';
                if (style.Equals("Title", StringComparison.OrdinalIgnoreCase) && blocks.Count == 0)
                {
                    title ??= text;
                    continue;
                }
                blocks.Add(new(text, heading));
            }
            return Build(Path.GetFileName(path), digest, title,
                metadata?.Root?.Element(dc + "creator")?.Value, blocks);

            int Level(XElement? props) => int.TryParse(props?.Element(ns + "outlineLvl")?.Attribute(ns + "val")?.Value,
                out var value) && value is >= 0 and <= 8 ? value + 1 : 0;

            async Task<XDocument?> ReadXml(string name, int maximum)
            {
                var entries = archive.Entries.Where(entry => entry.FullName == name).Take(2).ToArray();
                if (entries.Length == 0) return null;
                if (entries.Length != 1 || entries[0].Length is <= 0 || entries[0].Length > maximum)
                    throw new InvalidDataException($"Invalid DOCX part {name}.");
                await using var input = entries[0].Open();
                var bytes = new byte[checked((int)entries[0].Length)];
                await input.ReadExactlyAsync(bytes, token);
                if (input.ReadByte() != -1) throw new InvalidDataException($"Invalid DOCX part length for {name}.");
                using var buffer = new MemoryStream(bytes, writable: false);
                using var reader = XmlReader.Create(buffer, new XmlReaderSettings
                {
                    Async = true, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = maximum,
                });
                return await XDocument.LoadAsync(reader, LoadOptions.None, token);
            }
        }
        catch (XmlException ex) { throw new InvalidDataException("The DOCX contains invalid Word XML.", ex); }
    }

    private static bool IsWordContents(XElement paragraph, XNamespace ns) =>
        paragraph.Descendants(ns + "instrText").Any(n => n.Value.TrimStart().StartsWith("TOC ", StringComparison.OrdinalIgnoreCase)) ||
        paragraph.Ancestors(ns + "sdt").Any(n => n.Element(ns + "sdtPr")?.Elements(ns + "docPartObj")
            .Any(part => part.Element(ns + "docPartGallery")?.Attribute(ns + "val")?.Value == "Table of Contents") == true);

    private static ImportedBook Build(string name, string hash, string? title, string? author, List<Block> blocks,
        IReadOnlySet<string>? contentsHeadings = null)
    {
        var warnings = new List<string>();
        var chapters = new List<ImportedChapter>();
        var ordinal = 0;
        var paragraphs = new List<SourceParagraph>();
        var named = blocks.Any(b => PdfImporter.IsChapterHeading(b.Text));
        var level = blocks.Where(b => b.Heading > 0 && !IsContents(b.Text)).Select(b => b.Heading).DefaultIfEmpty(0).Min();
        bool IsChapter(Block b) => contentsHeadings?.Contains(b.Text) == true ||
            (named ? PdfImporter.IsChapterHeading(b.Text) : level > 0 && b.Heading == level);
        var start = blocks.FindIndex(IsChapter);
        if (start < 0) warnings.Add("No chapter headings were detected. Long manuscripts are grouped into sections.");
        else if (blocks.Take(start).Any(b => b.Heading == 0))
            warnings.Add("Front matter before the first chapter was omitted. Review the starting point.");
        var sectionTitle = "Section 1";
        var size = 0;
        void Finish()
        {
            if (paragraphs.Count == 0) return;
            chapters.Add(new(chapters.Count + 1, sectionTitle, paragraphs.ToArray()));
            paragraphs.Clear();
            size = 0;
        }
        foreach (var block in blocks.Skip(Math.Max(0, start)))
        {
            if (IsChapter(block))
            {
                Finish();
                sectionTitle = block.Text;
                continue;
            }
            if (string.IsNullOrWhiteSpace(block.Text) || block.Text.Contains('\0') || IsContents(block.Text) ||
                named && PdfImporter.IsManuscriptHeading(block.Text)) continue;
            if (start < 0 && size >= 16000)
            {
                Finish();
                sectionTitle = $"Section {chapters.Count + 1}";
            }
            ordinal++;
            paragraphs.Add(new($"text-{ordinal:D6}", 0, 0, block.Text));
            size += block.Text.Length;
        }
        Finish();
        if (chapters.Count is 0 or > 5000) throw new InvalidDataException("The manuscript must contain 1 to 5,000 readable sections.");
        return new(name, hash, 0, chapters, warnings)
        {
            DocumentTitle = StudioSource.Short(title, 200) ? title : null,
            DocumentAuthor = StudioSource.Short(author, 160) ? author : null
        };
    }

    internal static string VisibleMarkdown(string text)
    {
        text = MarkdownImage().Replace(text, "");
        text = MarkdownLink().Replace(text, "$1");
        text = Emphasis().Replace(text, "$2");
        return System.Net.WebUtility.HtmlDecode(text).Trim();
    }

    private static bool IsContents(string title) => title.Equals("Contents", StringComparison.OrdinalIgnoreCase) ||
        title.Equals("Table of Contents", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^(#{1,6})\s+(.+?)\s*#*$", RegexOptions.NonBacktracking)]
    private static partial Regex Heading();
    [GeneratedRegex(@"^XXX(?:\s*[:—–-].*|\s+(?:START|END)|\s*)$", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex EditorialMarker();
    [GeneratedRegex(@"^Heading([1-9])$", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex WordHeading();
    [GeneratedRegex(@"!\[[^\]\n]*\]\([^\n)]*\)", RegexOptions.NonBacktracking)]
    private static partial Regex MarkdownImage();
    [GeneratedRegex("""\[([^\]\n]+)\]\((?:<[^>\n]+>|[^\s)]+)(?:\s+"[^"\n]*")?\)""", RegexOptions.NonBacktracking)]
    private static partial Regex MarkdownLink();
    [GeneratedRegex(@"(\*\*|__|\*|_|`)([^\s*_\x60](?:[^*_\x60]*?[^\s*_\x60])?)\1")]
    private static partial Regex Emphasis();
}
