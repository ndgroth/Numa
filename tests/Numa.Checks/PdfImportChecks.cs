using Numa.BookStudio;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Numa.Checks;

internal static class PdfImportChecks
{
    public static void Run()
    {
        if (Environment.GetEnvironmentVariable("NUMA_CHECK_WINDOWS_OCR") == "1") CheckMixedScan();
        var path = Path.Combine(Path.GetTempPath(), $"numa-source-{Guid.NewGuid():N}.pdf");
        try
        {
            using var pdf = new PdfDocumentBuilder { IncludeDocumentInformation = true };
            pdf.DocumentInformation.Title = "The Town Bell";
            pdf.DocumentInformation.Author = "Ada Hart";
            var font = pdf.AddStandard14Font(Standard14Font.TimesRoman);
            for (var number = 1; number <= 3; number++)
            {
                var page = pdf.AddPage(500, 700);
                // Put the second line into the PDF stream first. Geometry determines reading order.
                page.AddText("the town bell.", 11, new PdfPoint(45, 535), font);
                page.AddText($"On day {number} she followed", 11, new PdfPoint(45, 550), font);
                page.AddText("CHAPTER I", 17, new PdfPoint(45, 650), font);
                page.AddText($"BOOK {number}", 19, new PdfPoint(45, 679), font);
                page.AddText("Recurring footer", 9, new PdfPoint(45, 22), font);
            }
            File.WriteAllBytes(path, pdf.Build());
            var source = PdfImporter.Import(path);
            Check.That(source.DocumentTitle == "The Town Bell" && source.DocumentAuthor == "Ada Hart",
                "PDF title and author credits survive import");
            Check.That(source.Chapters.Count == 3 && source.Chapters[2].Title == "BOOK 3 — CHAPTER I",
                "repeated chapter numbers in successive books survive header removal");
            var paragraphs = source.Chapters.SelectMany(c => c.Paragraphs).ToArray();
            Check.That(paragraphs.Select(p => p.Id).Distinct().Count() == paragraphs.Length &&
                source.Chapters.All(c => c.Paragraphs.All(p => p.Page == c.Number && p.EndPage == c.Number)) &&
                source.Chapters.All(c => string.Join(" ", c.Paragraphs.Select(p => p.Text)) == $"On day {c.Number} she followed the town bell."),
                "PDF has stable physical-page references and reads prose in geometric order without its running footer");
            using var empty = new PdfDocumentBuilder();
            empty.AddPage(500, 700);
            File.WriteAllBytes(path, empty.Build());
            Check.Throws<InvalidDataException>(() => PdfImporter.Import(path), "a PDF with no extractable text must request OCR");
        }
        finally { File.Delete(path); }
    }

    private static void CheckMixedScan()
    {
        var fixture = Program.Fixture("pdf", "mixed-scan.pdf");
        var native = PdfImporter.Import(fixture);
        var recovered = PdfImporter.Import(fixture, useOcr: true);
        var scannedText = recovered.Chapters.SelectMany(c => c.Paragraphs).Single(p => p.Page == 1);
        Check.That(native.Chapters.SelectMany(c => c.Paragraphs).All(p => p.Page == 2) &&
            recovered.Chapters.Count == 2 && scannedText.Text.Contains("evening bell", StringComparison.OrdinalIgnoreCase) &&
            recovered.Chapters[1].Paragraphs.Single() == native.Chapters.Single().Paragraphs.Single() &&
            recovered.Warnings.Any(w => w.Contains("Windows OCR", StringComparison.Ordinal)),
            "Windows OCR recovers the scanned page and retains the available digital text with its original reference");
    }
}
