using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using UglyToad.PdfPig.Exceptions;

namespace Numa.BookStudio;

public sealed record ImportedBook(string FileName, string Sha256, int PageCount, IReadOnlyList<ImportedChapter> Chapters,
    IReadOnlyList<string> Warnings)
{
    public string? DocumentTitle { get; init; }
    public string? DocumentAuthor { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, IReadOnlyList<ManuscriptWorldHint>>? WorldHints { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, string>? WorldFingerprints { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, string>? RevisionReviewKeys { get; init; }
}
public sealed record ImportedChapter(int Number, string Title, IReadOnlyList<SourceParagraph> Paragraphs);
public sealed record SourceParagraph(string Id, int Page, int EndPage, string Text);

public static partial class PdfImporter
{
    internal static bool IsChapterHeading(string text) => text.Length <= 200 && ChapterHeading().IsMatch(text);
    internal static bool IsManuscriptHeading(string text) => IsChapterHeading(text) || text.Length <= 200 && PartHeading().IsMatch(text);

    private sealed record Line(string Text, int Page, bool NewParagraph, bool AtMargin, bool Centered);

    public static ImportedBook Import(string path, CancellationToken cancellationToken = default, bool useOcr = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(path);
        if (stream.Length is 0 or > 512L * 1024 * 1024)
            throw new InvalidDataException("Choose a nonempty PDF up to 512 MiB.");
        var digest = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        try
        {
            using var pdf = PdfDocument.Open(stream);
            if (pdf.NumberOfPages is 0 or > 5000) throw new InvalidDataException("Import supports PDFs of 1–5,000 pages.");
            var order = new UnsupervisedReadingOrderDetector(3, UnsupervisedReadingOrderDetector.SpatialReasoningRules.ColumnWise, false);
            var pages = new List<List<Line>>(pdf.NumberOfPages);
            var scanCandidates = new List<int>();
            long chars = 0;
            for (var number = 1; number <= pdf.NumberOfPages; number++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var page = pdf.GetPage(number);
                if (page.Letters.Count > 100_000)
                    throw new InvalidDataException($"PDF page {number} exceeds the importer’s text-density limit.");
                var lines = new List<Line>();
                var words = page.GetWords(NearestNeighbourWordExtractor.Instance).ToArray();
                var blocks = DocstrumBoundingBoxes.Instance.GetBlocks(words);
                foreach (var block in order.Get(blocks))
                {
                    var firstLine = true;
                    foreach (var line in block.TextLines)
                    {
                        var text = Spaces().Replace(line.Text.Normalize(NormalizationForm.FormKC).Trim(), " ");
                        if (text.Length == 0) continue;
                        var box = line.BoundingBox;
                        var indented = box.Left - block.BoundingBox.Left > Math.Max(5, box.Height * .65);
                        var margin = box.Bottom > .91 * page.Height || box.Top < .09 * page.Height;
                        var centered = Math.Abs((box.Left + box.Right) / 2 - page.Width / 2) < page.Width * .12;
                        lines.Add(new(text, number, firstLine || indented, margin, centered));
                        firstLine = false;
                        chars += text.Length;
                    }
                }
                if (chars > 30_000_000) throw new InvalidDataException("Extracted text exceeds the 30 million character import limit.");
                if (useOcr && (lines.Count == 0 || page.NumberOfImages > 0 && lines.Sum(l => l.Text.Length) < 160))
                    scanCandidates.Add(number);
                pages.Add(lines);
            }
            var warnings = new List<string>();
            if (scanCandidates.Count > 0)
            {
                var recognized = new List<int>();
                string? language = null;
                WindowsPdfOcr.ReadAsync(path, scanCandidates, scan =>
                {
                    var native = pages[scan.Page - 1];
                    var extracted = OcrLines(scan);
                    var difference = extracted.Sum(l => l.Text.Length) - native.Sum(l => l.Text.Length);
                    if (difference <= 0) return;
                    chars += difference;
                    if (chars > 30_000_000) throw new InvalidDataException("Extracted text exceeds the 30 million character import limit.");
                    pages[scan.Page - 1] = extracted;
                    recognized.Add(scan.Page);
                    language = scan.Language;
                }, cancellationToken).GetAwaiter().GetResult();
                if (recognized.Count > 0)
                    warnings.Add($"Windows OCR ({language}) recovered {recognized.Count} page(s): {PageNumbers(recognized)}. Check the original scan for names, punctuation and reading order.");
            }
            var empty = pages.Select((page, index) => (page, index)).Where(p => p.page.Count == 0).Select(p => p.index + 1).ToList();
            if (empty.Count > 0) warnings.Add($"No extractable text on {empty.Count} page(s): {PageNumbers(empty)}. Check those pages for scanned text.");
            var chapters = Segment(pages, warnings);
            if (!chapters.SelectMany(c => c.Paragraphs).Any(p => p.Text.Any(char.IsLetter)))
                throw new InvalidDataException(useOcr
                    ? "The PDF has no readable story text after scan recognition. Check scan quality and the installed OCR language."
                    : "This PDF has no extractable story text. Select “Read scanned pages with Windows OCR” or import a searchable PDF.");
            return new(Path.GetFileName(path), digest, pdf.NumberOfPages, chapters, warnings)
            {
                DocumentTitle = Credit(pdf.Information.Title, 200),
                DocumentAuthor = Credit(pdf.Information.Author, 160)
            };
        }
        catch (PdfDocumentEncryptedException ex)
        {
            throw new InvalidDataException("The PDF requires a password. Import a readable copy.", ex);
        }
        catch (PdfDocumentFormatException ex)
        {
            throw new InvalidDataException("The PDF structure could not be read. Export it again as a searchable PDF.", ex);
        }
    }

    private static List<Line> OcrLines(WindowsPdfOcr.OcrPage scan)
    {
        var result = new List<Line>();
        var spacing = scan.Lines.Zip(scan.Lines.Skip(1), (a, b) => (b.Top - a.Bottom) / Math.Max(1, b.Bottom - b.Top))
            .Where(s => s >= 0 && s < 2).Order().ToArray();
        var paragraphGap = spacing.Length == 0 ? .8 : Math.Clamp(spacing[spacing.Length / 4] + .23, .48, 1.3);
        WindowsPdfOcr.OcrLine? previous = null;
        foreach (var line in scan.Lines)
        {
            var text = Spaces().Replace(line.Text.Normalize(NormalizationForm.FormKC).Trim(), " ");
            if (text.Length == 0) continue;
            // Some serif scans recognize the final I in XI as 1. Restrict the repair to chapter numerals.
            var numeral = OcrChapterNumber().Match(text);
            if (numeral.Success && numeral.Groups[2].Value.Any(char.IsAsciiLetter))
                text = numeral.Groups[1].Value + numeral.Groups[2].Value.Replace('1', 'I');
            var height = Math.Max(1, line.Bottom - line.Top);
            var start = previous is null || line.Top < previous.Top || line.Top - previous.Bottom > height * paragraphGap ||
                line.Left > previous.Left + height * .8;
            var margin = line.Bottom < scan.Height * .09 || line.Top > scan.Height * .91;
            var center = Math.Abs((line.Left + line.Right - scan.Width) / 2) < scan.Width * .12;
            result.Add(new(text, scan.Page, start, margin, center));
            previous = line;
        }
        return result;
    }

    [GeneratedRegex(@"^(chapter\s+)([IVXLCDM1]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OcrChapterNumber();

    private static string? Credit(string? value, int limit)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var clean = Spaces().Replace(value.Trim(), " ");
        return clean.Length > limit || clean.Any(char.IsControl) ? null : clean;
    }

    private static List<ImportedChapter> Segment(List<List<Line>> pages, List<string> warnings)
    {
        var repeatedMargins = pages.SelectMany(p => p.Where(l => l.AtMargin).Select(l => MarginKey(l.Text)).Distinct())
            .GroupBy(k => k).Where(g => g.Count() >= 3).Select(g => g.Key).ToHashSet();
        var lines = pages.SelectMany(page => page.Where(line => !line.AtMargin ||
            ChapterHeading().IsMatch(line.Text) || PartHeading().IsMatch(line.Text) ||
            !(IsPageNumber(line.Text) || repeatedMargins.Contains(MarginKey(line.Text))))).ToList();
        var contents = pages.Where(page =>
        {
            var entries = page.Count(l => ChapterHeading().IsMatch(l.Text) || ContentsEntry().IsMatch(l.Text));
            return entries >= 3 && (entries >= .75 * page.Count ||
                page.Any(l => l.Text.Equals("Contents", StringComparison.OrdinalIgnoreCase)) && page.All(l => l.Text.Length <= 90));
        }).Select(p => p[0].Page).ToHashSet();
        if (contents.Count > 0)
        {
            lines.RemoveAll(l => contents.Contains(l.Page));
            warnings.Add($"Contents or outline page(s) omitted: {PageNumbers(contents.Order())}.");
        }
        int first = lines.FindIndex(l => Heading(l) is not null);
        var chapters = new List<ImportedChapter>();
        var title = "Section 1";
        if (first < 0) warnings.Add("No chapter headings were detected. Source passages are grouped into sections of roughly ten PDF pages.");
        if (first > 0) warnings.Add($"Material before the first detected heading on PDF page {lines[first].Page} is omitted. Review the starting point.");
        var part = "";
        var chapterHeading = "";
        var paragraphs = new List<SourceParagraph>();
        var paragraph = new StringBuilder();
        var startPage = 0;
        var endPage = 0;
        var nextId = new Dictionary<int, int>();

        void FinishParagraph()
        {
            if (paragraph.Length == 0) return;
            var ordinal = nextId.GetValueOrDefault(startPage) + 1;
            nextId[startPage] = ordinal;
            paragraphs.Add(new($"p{startPage:D4}-{ordinal:D3}", startPage, endPage, paragraph.ToString()));
            paragraph.Clear();
        }
        void FinishChapter()
        {
            FinishParagraph();
            if (paragraphs.Count == 0) return;
            chapters.Add(new(chapters.Count + 1, title, paragraphs.ToArray()));
            paragraphs.Clear();
        }
        for (var i = Math.Max(first, 0); i < lines.Count; i++)
        {
            var line = lines[i];
            if (Heading(line) is { } heading)
            {
                // Many print editions repeat their division or chapter as a running title.
                if (line.AtMargin && (heading == part || heading == chapterHeading)) continue;
                FinishChapter();
                if (PartHeading().IsMatch(heading)) { part = heading; title = heading; chapterHeading = ""; }
                else { chapterHeading = heading; title = part.Length == 0 ? heading : $"{part} — {heading}"; }
                continue;
            }
            var newPage = line.Page != endPage;
            if (first < 0 && newPage && paragraphs.Count > 0 && line.Page - paragraphs[0].Page >= 10)
            {
                FinishChapter();
                title = $"Section {chapters.Count + 1}";
            }
            var continues = newPage && paragraph.Length > 0 && line.Page == endPage + 1 &&
                (char.IsLower(line.Text[0]) || paragraph[^1] == '\u00ad') && !EndsSentence(paragraph[^1]);
            if (line.NewParagraph && !continues || paragraph.Length + line.Text.Length > 4800) FinishParagraph();
            if (paragraph.Length == 0) startPage = line.Page;
            else if (paragraph[^1] == '\u00ad') paragraph.Length--;
            else if (paragraph[^1] != '-') paragraph.Append(' ');
            paragraph.Append(line.Text);
            endPage = line.Page;
        }
        FinishChapter();
        return chapters;
    }

    private static string? Heading(Line line)
    {
        if (line.Text.Length > 120 || ContentsEntry().IsMatch(line.Text)) return null;
        return ChapterHeading().IsMatch(line.Text) || PartHeading().IsMatch(line.Text) || line.Centered && IsPageNumber(line.Text)
            ? line.Text : null;
    }

    private static bool IsPageNumber(string text) => PageNumber().IsMatch(text);
    private static bool EndsSentence(char c) => c is '.' or '!' or '?' or '”' or '»' or '"';
    private static string MarginKey(string value) => Digits().Replace(value.ToUpperInvariant(), "#");
    private static string PageNumbers(IEnumerable<int> numbers)
    {
        var pages = numbers.ToArray();
        return string.Join(", ", pages.Take(20)) + (pages.Length > 20 ? ", …" : "");
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\d+")] private static partial Regex Digits();
    [GeneratedRegex(@"^(?:[-–—]\s*)?(?:[0-9]{1,4}|[IVXLCDMivxlcdm]{1,8})(?:\s*[-–—])?$")] private static partial Regex PageNumber();
    [GeneratedRegex(@"(?:\.{2,}|…+)\s*\d+\s*$")] private static partial Regex ContentsEntry();
    private const string Number = @"(?:\d+|[ivxlcdm]+|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|(?:twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:[ -](?:one|two|three|four|five|six|seven|eight|nine))?|first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth|premier|première)";
    private const string Subtitle = @"(?:\s*[:.\-–—]\s*.*)?";
    [GeneratedRegex(@"^(?:(?:chapter|chapitre|capítulo|kapitel|глава)\s+(?:the\s+)?" + Number + Subtitle + @"|(?:prologue|epilogue|epílogo|prólogo)" + Subtitle + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChapterHeading();
    [GeneratedRegex(@"^(?:(?:book|part|volume|livre|partie|книга)\s+" + Number + @"|(?:first|second) epilogue)" + Subtitle + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PartHeading();
}
