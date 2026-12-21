using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Author;

// Author-only source records: candidates are not cleared for reader disclosure or play.
internal static partial class BaselineIndex
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly (string Id, Regex Pattern)[] Candidates =
    [
        Candidate("keys", @"\bkeys?\b"), Candidate("doors-and-gates", @"\b(doors?|gates?|locks?|latches?)\b"),
        Candidate("papers-and-records", @"\b(letters?|notes?|papers?|forms?|reports?|records?|files?|invoices?|receipts?)\b"),
        Candidate("screens-and-cameras", @"\b(screens?|terminals?|cameras?|recordings?)\b"),
        Candidate("phone-and-messages", @"\b(phones?|calls?|messages?|texts?)\b"),
        Candidate("photographs", @"\b(photographs?|photos?|pictures?|prints?)\b"),
        Candidate("books-and-writing", @"\b(books?|notebooks?|journals?|pages?|pencils?|pens?)\b"),
        Candidate("rooms-and-furniture", @"\b(rooms?|tables?|chairs?|shelves|cupboards?|drawers?|windows?|desks?)\b"),
        Candidate("money-and-travel", @"\b(money|wages?|bills?|loans?|fares?|trains?|cars?|tickets?|payments?)\b"),
        Candidate("clothing-and-shoes", @"\b(dresses|dress|skirts?|coats?|shoes?|heels?|boots?|latex|handbags?)\b"),
        Candidate("clinical-and-medicine", @"\b(clinics?|appointments?|prescriptions?|medicines?|pills?|doses?|referrals?)\b")
    ];

    internal static string Create(string editionDirectory, string sourcePath)
    {
        var edition = Path.GetFullPath(editionDirectory);
        var source = Path.GetFullPath(sourcePath);
        var package = StoryPackage.Load(edition);
        var bytes = File.ReadAllBytes(source);
        var manuscript = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        var sourceHash = Convert.ToHexString(SHA256.HashData(bytes));
        using var arcFile = File.OpenRead(Path.Combine(edition, "arc.json"));
        using var arc = JsonDocument.Parse(arcFile, new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (arc.RootElement.GetProperty("edition").GetString() != package.Book.Edition)
            throw new FormatException("The arc and edition versions do not match.");
        var chapters = arc.RootElement.GetProperty("chapters").EnumerateArray().ToDictionary(x => x.GetProperty("chapter").GetInt32(), x => x.Clone());
        var headings = OrderedHeadings(manuscript);
        if (headings.Length != chapters.Count || headings.Length == 0) throw new FormatException("Manuscript chapters do not match the arc.");

        var records = new List<(string Name, string Contents)>();
        for (var i = 0; i < headings.Length; i++)
        {
            var heading = headings[i];
            var number = i + 1;
            var title = heading.Groups["title"].Value.Trim();
            if (!chapters.TryGetValue(number, out var chapter) || chapter.GetProperty("title").GetString() != title ||
                (chapter.TryGetProperty("label", out var label) ? label.GetString() : number.ToString()) != heading.Groups["number"].Value)
                throw new FormatException($"Manuscript and arc differ at chapter {number}.");
            var begin = heading.Index + heading.Length;
            var end = i + 1 < headings.Length ? headings[i + 1].Index : manuscript.Length;
            var body = manuscript[begin..end];
            var blocks = Paragraph().Matches(body).Cast<Match>().Select((match, index) =>
            {
                var text = match.Value.Trim();
                var topics = Candidates.Where(candidate => candidate.Pattern.IsMatch(text)).Select(candidate => candidate.Id).ToArray();
                var refs = CastReference().Matches(text).Cast<Match>().Select(link => new
                {
                    label = link.Groups["label"].Value,
                    profile = link.Groups["profile"].Value,
                    name = link.Groups["name"].Success ? link.Groups["name"].Value : null
                }).ToArray();
                return new
                {
                    id = $"chapter-{number:00}-paragraph-{index + 1:000}",
                    kind = text.StartsWith("XXX", StringComparison.Ordinal) ? "editorial-note" : text.StartsWith('#') || text == "* * *" ? "structural" : "source-paragraph",
                    visibility = "author-only-unreviewed",
                    sourceOffset = begin + match.Index,
                    sourceLength = match.Length,
                    sourceSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))),
                    text,
                    candidateTopics = topics,
                    castReferences = refs
                };
            }).Where(block => block.text.Length > 0).ToArray();
            if (blocks.Length == 0) throw new FormatException($"Chapter {number} has no source paragraphs.");
            var world = package.Guide.Entries.Where(entry => entry.Chapters.Contains(number)).Select(entry => new { entry.Id, entry.Name, entry.Kind, entry.Status }).ToArray();
            var record = new
            {
                schemaVersion = 1,
                bookId = package.Book.Id,
                edition = package.Book.Edition,
                chapter = number,
                title,
                visibility = "author-only-unreviewed",
                source = new { path = Path.GetRelativePath(edition, source).Replace('\\', '/'), sha256 = sourceHash, headingOffset = heading.Index },
                arc = chapter,
                relatedWorldEntries = world,
                paragraphs = blocks
            };
            records.Add(($"chapter-{number:00}.json", JsonSerializer.Serialize(record, Json)));
        }
        var destination = Path.Combine(edition, "authoring", "baseline");
        if (Directory.Exists(destination)) throw new IOException("The baseline index already exists; choose an edition without an existing index.");
        Directory.CreateDirectory(destination);
        foreach (var (name, contents) in records) File.WriteAllText(Path.Combine(destination, name), contents + Environment.NewLine, new UTF8Encoding(false));
        return $"Indexed {records.Count} chapters into {destination}. All paragraphs remain author-only pending scene and viewpoint review.";
    }

    internal static string Validate(string editionDirectory, string sourcePath)
    {
        var edition = Path.GetFullPath(editionDirectory);
        var bytes = File.ReadAllBytes(Path.GetFullPath(sourcePath));
        var manuscript = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        var sourceHash = Convert.ToHexString(SHA256.HashData(bytes));
        var headings = OrderedHeadings(manuscript);
        var directory = Path.Combine(edition, "authoring", "baseline");
        if (Directory.GetFiles(directory, "chapter-*.json").Length != headings.Length)
            throw new FormatException("The baseline index has a different number of chapter files.");
        var count = 0;
        for (var i = 0; i < headings.Length; i++)
        {
            var heading = headings[i];
            var number = i + 1;
            using var record = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, $"chapter-{number:00}.json")));
            var root = record.RootElement;
            if (root.GetProperty("chapter").GetInt32() != number || root.GetProperty("visibility").GetString() != "author-only-unreviewed" ||
                root.GetProperty("source").GetProperty("sha256").GetString() != sourceHash)
                throw new FormatException($"Chapter {number} has stale source or incorrect visibility.");
            var begin = heading.Index + heading.Length;
            var end = i + 1 < headings.Length ? headings[i + 1].Index : manuscript.Length;
            var expected = Paragraph().Matches(manuscript[begin..end]).Cast<Match>().ToArray();
            var blocks = root.GetProperty("paragraphs").EnumerateArray().ToArray();
            if (blocks.Length != expected.Length) throw new FormatException($"Chapter {number} does not contain every source paragraph.");
            for (var n = 0; n < blocks.Length; n++)
            {
                var block = blocks[n];
                var text = expected[n].Value.Trim();
                if (block.GetProperty("id").GetString() != $"chapter-{number:00}-paragraph-{n + 1:000}" ||
                    block.GetProperty("visibility").GetString() != "author-only-unreviewed" ||
                    block.GetProperty("sourceOffset").GetInt32() != begin + expected[n].Index ||
                    block.GetProperty("sourceLength").GetInt32() != expected[n].Length ||
                    block.GetProperty("text").GetString() != text ||
                    block.GetProperty("sourceSha256").GetString() != Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))))
                    throw new FormatException($"Chapter {number}, paragraph {n + 1}, does not match the source or author-only visibility.");
                count++;
            }
        }
        return $"Validated {headings.Length} source-linked chapters and {count} author-only paragraphs.";
    }

    private static (string Id, Regex Pattern) Candidate(string id, string pattern) =>
        (id, new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled));

    // A lettered insertion occupies its own ordinal while keeping later printed numbers intact.
    private static Match[] OrderedHeadings(string text)
    {
        var headings = ChapterHeading().Matches(text).Cast<Match>().ToArray();
        int last = 0;
        char next = 'A';
        foreach (var heading in headings)
        {
            var label = heading.Groups["number"].Value;
            if (last > 0 && label == $"{last}{next}") { next++; continue; }
            if (!int.TryParse(label, out var value) || value != last + 1)
                throw new FormatException($"Out of sequence chapter {label}.");
            last = value;
            next = 'A';
        }
        return headings;
    }

    [GeneratedRegex(@"(?m)^### Chapter (?<number>\d+[A-Z]?): (?<title>[^\r\n]+)\r?$")]
    private static partial Regex ChapterHeading();

    [GeneratedRegex(@"\S[\s\S]*?(?=(?:\r?\n){2,}|\z)")]
    private static partial Regex Paragraph();

    [GeneratedRegex("""\[(?<label>[^\]]+)\]\((?<profile>\.\./cast/[^)\s]+)(?:\s+"(?<name>[^"]+)")?\)""")]
    private static partial Regex CastReference();
}
