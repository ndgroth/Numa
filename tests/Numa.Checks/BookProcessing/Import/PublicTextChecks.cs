using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Numa.BookStudio;

namespace Numa.Checks;

internal static class PublicTextChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-public-text-");
        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
            builder.Configuration["Numa:Uploads:Path"] = root.FullName;
            builder.Services.AddPersonalBookProcessing();
            using var host = builder.Build();
            var workspace = host.Services.GetRequiredService<StudioWorkspace>();
            var bytes = Encoding.UTF8.GetBytes("\uFEFF" + """
                Catalogue header
                *** START OF THE PROJECT GUTENBERG EBOOK 123 ***
                The Lake
                by A. Field
                Contents

                 THE LANDING

                 THE RETURN

                THE LANDING

                René watched the boat
                reach the quay.

                The sign read _Sail_ &amp; [return](before dusk).

                THE RETURN

                By dusk the boat was gone.
                *** END OF THE PROJECT GUTENBERG EBOOK 123 ***
                Licence information
                """.ReplaceLineEndings("\r\n"));
            var project = await workspace.ImportPublicTextAsync(bytes, "pg123.txt", "The Lake", "A. Field", default);
            await workspace.SaveSetupAsync(project.Id, project.Title, project.Author, $"upload-{project.Id:N}", project.Edition, "", "");
            var source = workspace.Source(project.Id);
            Check.That(workspace.Project(project.Id) is { Title: "The Lake", Author: "A. Field", Chapters: 2, Paragraphs: 3 } &&
                source is { DocumentTitle: "The Lake", DocumentAuthor: "A. Field", FileName: "pg123.txt" } &&
                source.Sha256 == Convert.ToHexString(SHA256.HashData(bytes)) &&
                (await File.ReadAllBytesAsync(Path.Combine(workspace.Folder(project.Id), "original.txt"))).SequenceEqual(bytes),
                "private catalogue imports keep book credits and the entire downloaded original for recovery and duplicate detection");
            Check.That(source.Chapters.Select(c => c.Title).SequenceEqual(["THE LANDING", "THE RETURN"]) &&
                source.Chapters.SelectMany(c => c.Paragraphs).Select(p => p.Text).SequenceEqual([
                    "René watched the boat reach the quay.", "The sign read _Sail_ &amp; [return](before dusk).", "By dusk the boat was gone."]),
                "the contents identify unnumbered sections, wrapped lines rejoin and plain text remains literal");

            ImportedBook Read(string body) => ManuscriptImporter.ImportPublicText(
                Encoding.UTF8.GetBytes($"***START OF THIS PROJECT GUTENBERG EBOOK LAKE***\n{body}\n***END OF THIS PROJECT GUTENBERG EBOOK LAKE***"),
                "pg123.txt", "The Lake", "A. Field", default);
            var chapters = Read("Title page\n\nCHAPTER I.\nThe boat arrived.\n\nCHAPTER II.\nIt left.");
            Check.That(chapters.Chapters.Select(c => c.Title).SequenceEqual(["CHAPTER I.", "CHAPTER II."]) &&
                chapters.Chapters[0].Paragraphs.Single().Text == "The boat arrived.",
                "compact Gutenberg markers and chapter headings directly above prose remain readable");
            Check.That(Read("I.\n\nArrival.\n\nII.\n\nDeparture.").Chapters.Count == 2 &&
                Read(new string('a', 16000) + "\n\nLast paragraph.").Chapters.Count == 2,
                "plain text supports Roman numerals and the shared long-section fallback");
            Check.That(Read("She unfolded the page.\n\nI\n\nThe rest was unreadable.\n\n1909").Chapters.Single()
                .Paragraphs.First().Text == "She unfolded the page.",
                "a lone Roman numeral or date does not discard the opening of a story");
            Check.That(Read("Contents\n\n Letter 1\n Chapter 1\n\nLetter 1\n\nDear reader,\n\nChapter 1\n\nArrival.")
                .Chapters.Select(c => c.Title).SequenceEqual(["Letter 1", "Chapter 1"]),
                "numbered chapter recognition preserves earlier sections listed in the contents");

            using var file = new MemoryStream(bytes);
            await Check.ThrowsAsync<InvalidDataException>(() => workspace.ImportAsync(
                new FormFile(file, 0, file.Length, "pdf", "pg123.txt"), default), "the PDF form still rejects text files");
            foreach (var invalid in new byte[][] { [0xff], "<html>Unavailable</html>"u8.ToArray(),
                "*** START OF THE PROJECT GUTENBERG EBOOK 123 ***\nTruncated."u8.ToArray() })
                await Check.ThrowsAsync<InvalidDataException>(() => workspace.ImportPublicTextAsync(invalid, "pg123.txt",
                    "The Lake", "A. Field", default), "invalid or truncated downloads never reach the queue");
            await Check.ThrowsAsync<OperationCanceledException>(() => workspace.ImportPublicTextAsync(bytes, "pg123.txt",
                "The Lake", "A. Field", new CancellationToken(canceled: true)), "a cancelled import does not register a book");
            await workspace.DeletePersonalProjectAsync(project.Id);
            await CheckArchiveAsync(workspace);
            Check.That(!Directory.EnumerateDirectories(root.FullName).Any(), "failed and cancelled imports leave no personal projects");
        }
        finally { root.Delete(recursive: true); }
    }

    private static async Task CheckArchiveAsync(StudioWorkspace workspace)
    {
        const string name = "beacon_djvu.txt";
        var bytes = Encoding.UTF8.GetBytes("\uFEFFDigitized by the Internet Archive\r\n\r\nCHAPTER ONE\r\n" +
            "The night-\r\nwatchman saw a light\r\nacross the harbour.\r\n[12]\fPage 13\r\n" +
            "CHAPTER TWO\r\nHe walked down to the empty jetty.");
        await Check.ThrowsAsync<InvalidDataException>(() => workspace.ImportPublicTextAsync(bytes, name, "Beacon",
            "A. Field", default), "a missing Gutenberg wrapper remains invalid for a Gutenberg download");
        var project = await workspace.ImportPublicTextAsync(bytes, name, "Beacon", "A. Field", default, gutenberg: false);
        var source = workspace.Source(project.Id);
        Check.That(source.FileName == name && source.Sha256 == Convert.ToHexString(SHA256.HashData(bytes)) &&
            (await File.ReadAllBytesAsync(Path.Combine(workspace.Folder(project.Id), "original.txt"))).SequenceEqual(bytes),
            "archive text imports retain the unaltered source and its catalogue filename");
        Check.That(source.Chapters.Select(c => c.Title).SequenceEqual(["CHAPTER ONE", "CHAPTER TWO"]) &&
            source.Chapters.SelectMany(c => c.Paragraphs).Select(p => p.Text).SequenceEqual([
                "The night-watchman saw a light across the harbour.", "He walked down to the empty jetty."]),
            "scanned text imports omit page numbers and preserve paragraph and chapter boundaries");
        await workspace.DeletePersonalProjectAsync(project.Id);

        var plain = ManuscriptImporter.ImportPublicText("On the hill stood a house of red brick."u8.ToArray(),
            "hill.txt", "The Hill", "A. Field", default, gutenberg: false);
        Check.That(plain.Chapters.Single().Paragraphs.Single().Text == "On the hill stood a house of red brick.",
            "an ordinary archive text does not need chapter headings or a Gutenberg wrapper");
        foreach (var invalid in new byte[][]
        {
            [0xff], " \r\n<!DOCTYPE html><body>Sorry, this book is not available for download.</body>"u8.ToArray(),
            "503 Service Unavailable. Please try again in a few minutes."u8.ToArray(),
            "{\"error\":\"We cannot find the requested item in our database.\"}"u8.ToArray(),
            "This should never be loaded as a book.\u0001"u8.ToArray(), "1\n\n2\n\n3\n\nxxx"u8.ToArray()
        })
            await Check.ThrowsAsync<InvalidDataException>(() => workspace.ImportPublicTextAsync(invalid, name,
                "Beacon", "A. Field", default, gutenberg: false), "web errors, binary data and unreadable scans cannot become books");
    }
}
