using Numa.BookStudio;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.Checks;

internal static class StudioSourceChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-source-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var workspace = host.Workspace;
            var id = Guid.NewGuid();
            var folder = Directory.CreateDirectory(workspace.Folder(id));
            var first = Enumerable.Range(1, 25).Select(n => new SourceParagraph($"p{n}", 1, 1, $"The shore {n}.")).ToList();
            first[0] = new("p1", 1, 1, $"The shore 1. {new string('z', 100)} On{new string(' ', 400)}deck.");
            first.Add(new("p26", 2, 3, "The pilot’s  horn sounded. <script>alert(1)</script> PILOT’S HORN."));
            var source = new ImportedBook("harbour.pdf", "hash", 4,
                [new(1, "The harbour", first), new(2, "Open water", [new("p27", 4, 4, "On shore, a pilot's horn.")])], []);
            // Source reading must stay available independently of a generated draft.
            var project = new StudioProject(id, "Harbour", "Dana", "harbour", "v1", "", "", source.FileName,
                4, 2, 27, DateTimeOffset.UtcNow, Draft: "unavailable");
            await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "project.json"),
                JsonSerializer.SerializeToUtf8Bytes(project, JsonSerializerOptions.Web));
            await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "source.json"),
                JsonSerializer.SerializeToUtf8Bytes(source, JsonSerializerOptions.Web));

            var path = $"/manuscripts/{id}/source";
            async Task<string> Get(string query, int status = 200)
            {
                var html = await host.GetAsync(path + query, status);
                Check.That(!html.Contains("<script>alert(1)"), "escape source text on every page");
                return WebUtility.HtmlDecode(html);
            }

            Task<string> Follow(string html, string label)
            {
                var link = Regex.Match(html, "<a [^>]*href=\"([^\"]+)\"[^>]*>" + Regex.Escape(label) + "</a>");
                Check.That(link.Success, $"source page must offer {label}");
                var uri = new Uri(new Uri("https://localhost"), link.Groups[1].Value);
                Check.That(uri.AbsolutePath == path, $"stay within this manuscript on {label}");
                return Get(uri.Query);
            }

            var opening = await Get("");
            Check.That(opening.Contains("name=\"section\"") && opening.Contains("name=\"chapter\"") &&
                opening.Contains("Open water") && opening.Contains("id=\"p25\"") && !opening.Contains("id=\"p26\""),
                "offer chapter navigation and a 25-paragraph window");
            var end = await Follow(opening, "Next paragraphs");
            var next = await Follow(end, "Next chapter");
            Check.That(next.Contains("id=\"p27\"") && !next.Contains("Next chapter") &&
                (await Follow(next, "Previous chapter")).Contains("id=\"p26\""),
                "cross a chapter boundary in both directions, returning to the last window");
            var direct = await Get("?section=2&paragraph=p26");
            Check.That(direct.Contains("id=\"p26\"") && direct.Contains("#page=2") && direct.Contains("PDF page 2–3"),
                "paragraph citations take precedence and retain the original PDF range");
            const string phrase = "?q=pilot%27s%20horn";
            var hits = await Get(phrase);
            Check.That(hits.Contains("2 matching paragraphs") && hits.Contains("#p26") && hits.Contains("#p27") &&
                hits.Contains("<mark>pilot’s  horn</mark>"), "find a phrase in multiple chapters and retain original punctuation");
            var reading = await Follow(hits, "Read in context");
            Check.That(reading.Contains("The <mark>pilot’s  horn</mark> sounded. <script>alert(1)</script> <mark>PILOT’S HORN</mark>.") &&
                (await Follow(reading, "Back to matches")).Contains("2 matching paragraphs"),
                "mark repeated phrases without changing surrounding text and return to matches");
            var scoped = await Get(phrase + "&chapter=2");
            Check.That(scoped.Contains("#p27") && !scoped.Contains("#p26") &&
                !(await Follow(await Follow(scoped, "Read in context"), "Previous chapter")).Contains("<mark>"),
                "limit matches and highlights to the selected chapter");
            var pageOne = await Get("?q=shore&chapter=");
            var pageTwo = await Follow(pageOne, "Next results");
            Check.That(pageOne.Contains("26 matching paragraphs") && !pageOne.Contains("#p27") && pageTwo.Contains("#p27") &&
                !pageTwo.Contains("#p25") && (await Follow(await Follow(pageTwo, "Read in context"), "Back to matches")).Contains("Page 2 of 2"),
                "page results in groups of 25 and retain the active page through a context visit");
            Check.That((await Get("?q=absent")).Contains("No matching paragraphs"), "show an empty search state");
            var repeated = await Follow(await Get("?q=z"), "Read in context");
            Check.That(Regex.Matches(repeated, "<mark>z</mark>").Count == 64 && repeated.Contains(new string('z', 36)) &&
                (await Get("?q=on%20deck")).Contains("<mark>On deck</mark>"),
                "bound repeated highlights and long excerpts while preserving the original paragraph");
            await Get("?q=" + new string('x', 161), 400);
            await Get("?q=shore&chapter=bad", 400);
            await Get("?q=shore&chapter=3", 404);
            await Get("?paragraph=missing", 404);
            var large = source with
            {
                Chapters = Enumerable.Range(1, 201).Select(n => new ImportedChapter(n, $"Part {n}",
                    [new($"p{n}", n, n, $"Paragraph {n}.")])).ToArray()
            };
            await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "project.json"),
                JsonSerializer.SerializeToUtf8Bytes(project with { Draft = null, Chapters = 201, Paragraphs = 201 }, StudioWorkspace.Json));
            await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "source.json"),
                JsonSerializer.SerializeToUtf8Bytes(large, StudioWorkspace.Json));
            var manuscript = await host.GetAsync($"/manuscripts/{id}");
            var entry = await Follow(manuscript, "Search source");
            Check.That(entry.Contains("type=\"number\"") && entry.Contains("max=\"201\"") && !entry.Contains("<option") &&
                (await Get("?section=201")).Contains("id=\"p201\"") &&
                (await Get("?q=paragraph&chapter=201")).Contains("1 matching paragraph"),
                "reach large imports from the project and search by chapter without duplicating long lists");
            Console.WriteLine("Passed Studio source jumps, chapter boundaries, phrase search, scope and context highlights.");
        }
        finally { root.Delete(recursive: true); }
    }
}
