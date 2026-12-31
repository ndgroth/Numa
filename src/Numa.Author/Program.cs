using System.Globalization;
using System.Text;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Author;

internal static class Program
{
    private const string Usage = """
        Numa.Author validate <editionDirectory>
        Numa.Author review-maps <bookId> [...]
        Numa.Author apply-maps <bookId> [...]
        Numa.Author readiness <editionDirectory> [expectedFingerprint] [--require-review]
        Numa.Author rehearse <manuscript> <title> <author>
        Numa.Author upgrade <editionDirectory> <newEdition>
        Numa.Author reanalyse <editionDirectory> <newEdition> [proposals.json]
        Numa.Author enrich <editionDirectory> <newEdition> [proposals.json]
        Numa.Author review-sound <editionDirectory> <newEdition>
        Numa.Author review-weather <editionDirectory> <report.json>
        Numa.Author attach-sounds <editionDirectory> <newEdition> <recordingDirectory>
        Numa.Author review-rules <editionDirectory> <report.json>
        Numa.Author review-graph <editionDirectory> <report.json>
        Numa.Author playtest <editionDirectory> [report.json]
        Numa.Author compare <editionDirectory> <comparisons.json> [report.json]
        Numa.Author discover <editionDirectory> [report.json]
        Numa.Author sample <editionDirectory> <reader-count> <report.json>
        Numa.Author stress <editionDirectory> <report.json>
        Numa.Author live <editionDirectory> <installed-llama-model> <attempt-count> <report.json>
        Numa.Author live-story <editionDirectory> <installed-llama-model> <attempt-count> <report.json>
        Numa.Author replay <editionDirectory> <path-id> [report.json]
        Numa.Author replay-comparison <editionDirectory> <evidence.json> [report.json]
        Numa.Author brief <editionDirectory> <chapter> [--author]
        Numa.Author draft <editionDirectory> <source-md> <reviewed-changes.json>
        Numa.Author index-baseline <editionDirectory> <source-md>
        Numa.Author validate-baseline <editionDirectory> <source-md>
        """;

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args is ["--help"] or ["-h"])
        {
            Console.WriteLine(Usage);
            return 0;
        }
        try
        {
            switch (args)
            {
                case ["review-maps" or "apply-maps", .. var mapBooks] when mapBooks.Length>0:
                    return await MapMaintenance.RunAsync(mapBooks,args[0]=="apply-maps");
                case ["readiness", var folder, .. var options]:
                    var requireReview = options.LastOrDefault() == "--require-review";
                    var remaining = requireReview ? options[..^1] : options;
                    if (remaining.Length > 1) throw new ArgumentException(Usage);
                    var result = PublicationReadiness.Inspect(folder, remaining.SingleOrDefault());
                    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result));
                    return requireReview && !result.ReviewClear ? 1 : 0;
                case ["rehearse", var sourceFile, var trialTitle, var trialAuthor]:
                    var trial = await ConversionRehearsal.RunAsync(sourceFile, trialTitle, trialAuthor);
                    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(trial));
                    return trial.RepeatMatches ? 0 : 1;
                case ["upgrade" or "reanalyse" or "enrich" or "review-sound",var original,var newEdition]:
                    return await UpgradeAsync(original,newEdition,args[0]);
                case ["reanalyse" or "enrich",string inputDirectory,string candidateEdition,string extraFile]:
                    return await UpgradeAsync(inputDirectory,candidateEdition,args[0],extraFile);
                case ["attach-sounds",var soundSource,var soundEdition,var recordings]:
                    Console.WriteLine(await EditionSoundFiles.AttachAsync(soundSource,soundEdition,recordings));
                    return 0;
                case ["review-graph",var graphEdition,var graphFile]:
                    var references = await SemanticIndex.WriteAsync(StoryPackage.Load(graphEdition),graphFile);
                    Console.WriteLine($"{references} source-backed relation candidates for editorial review.");
                    return 0;
                case ["review-weather", var weatherEdition, var weatherFile]:
                    await WeatherReview.WriteAsync(weatherEdition, weatherFile);
                    return 0;
                case ["review-rules",var editionFolder,var reportFile]:
                    var proposals = await EditionRuleReview.WriteAsync(StoryPackage.Load(editionFolder),reportFile);
                    Console.WriteLine($"{proposals} possible conditions and thresholds for editorial review.");
                    return 0;
                case ["live" or "live-story", _, _, _, _]:
                    return await LivePlaytest.RunAsync(args);
                case ["playtest", _] or ["playtest", _, _]:
                case ["discover", _] or ["discover", _, _]:
                case ["compare", _, _] or ["compare", _, _, _]:
                case ["sample", _, _, _]:
                case ["stress", _, _]:
                case ["replay", _, _] or ["replay", _, _, _]:
                case ["replay-comparison", _, _] or ["replay-comparison", _, _, _]:
                    return await PlaytestCommand.RunAsync(args);
                case ["validate", var directory]:
                    var edition = LoadEdition(directory);
                    Console.WriteLine($"{edition.Book.Title} ({edition.Book.Edition}) validates with {edition.Book.Scenes.Count} scenes and {edition.Guide.Entries.Count} world entries.");
                    return 0;
                case ["brief", _, _]:
                case ["brief", _, _, "--author"]:
                    if (!int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var chapter))
                        throw new FormatException("Chapter must be a nonnegative integer.");
                    var (book, guide) = LoadEdition(args[1]);
                    var author = args.Length == 4;
                    var arc = author ? ArcNotes.ForChapter(args[1], book.Edition, chapter) : "";
                    Console.Write(Brief(book, guide, chapter, author, arc));
                    return 0;
                case ["draft", var editionDir, var source, var changes]:
                    var (_, world) = LoadEdition(editionDir);
                    Console.WriteLine(DraftBuilder.Create(source, changes, world, NumaDataPaths.Local(editionDir,"drafts")));
                    return 0;
                case ["index-baseline", var baselineEdition, var manuscript]:
                    Console.WriteLine(BaselineIndex.Create(baselineEdition, manuscript));
                    return 0;
                case ["validate-baseline", var indexedEdition, var indexedManuscript]:
                    Console.WriteLine(BaselineIndex.Validate(indexedEdition, indexedManuscript));
                    return 0;
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (OperationCanceledException) { return 130; }
        catch (HttpRequestException)
        {
            Console.Error.WriteLine("The local model service is unavailable. Check that the selected model is installed and running.");
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or
            InvalidDataException or InvalidOperationException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static async Task<int> UpgradeAsync(string original,string newEdition,string operation,string? proposals = null)
    {
        using var stop = new CancellationTokenSource();
        void Cancel(object? sender,ConsoleCancelEventArgs e) { e.Cancel = true; stop.Cancel(); }
        Console.CancelKeyPress += Cancel;
        try
        {
            var root = NumaDataPaths.Local(original,"edition-upgrades");
            var result = await EditionUpgrade.CreateAsync(original,root,newEdition,stop.Token,
                reanalyse:operation is "reanalyse" or "enrich",soundOnly:operation=="review-sound",
                proposalsFile:proposals,enrich:operation=="enrich");
            if(operation is "reanalyse" or "enrich") Console.WriteLine($"Cited rule analysis saved to {Path.Combine(result.Directory,"authoring","reanalysis.json")}");
            Console.WriteLine($"Candidate {result.Directory} · {result.Scenes} scenes · {result.Lines} attributed lines · " +
                $"{result.Cues} sound cues · {result.Themes} scored scenes · {result.Paths} verified paths · {result.Commands} commands.");
            return 0;
        }
        finally { Console.CancelKeyPress -= Cancel; }
    }

    private static (BookEdition Book, WorldGuide Guide) LoadEdition(string directory)
    {
        var package = StoryPackage.Load(directory);
        return (package.Book, package.Guide);
    }

    private static string Brief(BookEdition book, WorldGuide guide, int chapter, bool author, string arc)
    {
        var output = new StringBuilder();
        output.AppendLine($"# {book.Title} — {(author ? "Author brief" : "Reader brief")}").AppendLine();
        output.AppendLine(author ? $"Chapter {chapter}" : $"Baseline after the events of Chapter {chapter}").AppendLine();
        if (arc.Length > 0) output.Append(arc);
        var entries = guide.ForChapter(chapter, author).ToList();
        if (entries.Count == 0)
            output.AppendLine("There are no shared entries for this chapter.");
        foreach (var entry in entries)
        {
            output.AppendLine($"## {entry.Name}").AppendLine();
            output.AppendLine(entry.Description).AppendLine();
            if (!author) continue;
            output.AppendLine($"**Record** {entry.Id} · {entry.Kind} · {entry.Status}").AppendLine();
            if (entry.Detail.Length > 0) output.AppendLine(entry.Detail).AppendLine();
            if (entry.Continuity.Length > 0) output.AppendLine($"**Continuity** {entry.Continuity}").AppendLine();
            output.AppendLine($"**Source** {entry.Source}").AppendLine();
            if (entry.Tags.Count > 0) output.AppendLine($"**Tags** {string.Join(", ", entry.Tags)}").AppendLine();
        }
        return output.ToString();
    }
}
