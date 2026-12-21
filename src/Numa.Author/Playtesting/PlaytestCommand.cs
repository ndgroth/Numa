using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Author;

internal static class PlaytestCommand
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations=true, RespectRequiredConstructorParameters=true, AllowDuplicateProperties=false,
        WriteIndented=true
    };

    internal static async Task<int> RunAsync(string[] args)
    {
        using var stop = new CancellationTokenSource();
        void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop.Cancel(); }
        Console.CancelKeyPress += Cancel;
        try
        {
            var directory = Path.GetFullPath(args[1]);
            if (args[0] == "replay-comparison")
            {
                var (edition, _) = BookCatalog.LoadEditionFolder(directory);
                var replayed = await RouteEvidence.ReplayAsync(edition, args[2], stop.Token);
                if (replayed.Failure is { } failure)
                {
                    var reading = failure.Reading is int side ? $" · reading {side}" : "";
                    var step = failure.Step is int number ? $" · step {number}" : "";
                    Console.Error.WriteLine($"{failure.Phase}{reading}{step} · {failure.Message}");
                }
                else
                {
                    var checkpoints = replayed.Checkpoints == 1 ? "checkpoint" : "checkpoints";
                    var choices = replayed.VerifiedChoices == 1 ? "exclusive choice" : "exclusive choices";
                    Console.WriteLine($"Reproduced {replayed.Checkpoints} {checkpoints} and {replayed.VerifiedChoices} {choices} offline.");
                }
                if (args.Length == 4) await WriteAsync(args[3], replayed, stop.Token);
                return replayed.Passed ? 0 : 1;
            }
            var package = StoryPackage.Load(directory);
            Console.WriteLine($"{package.Book.Title} · {package.Book.Edition} · offline");
            if (args[0] == "compare")
            {
                await using var input = File.OpenRead(args[2]);
                if (input.Length > 1024 * 1024) throw new InvalidDataException("A comparison file must fit in one MiB.");
                var options = new JsonSerializerOptions(Json)
                    { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
                var cases = await JsonSerializer.DeserializeAsync<EquivalentReading[]>(input,options,stop.Token)
                    ?? throw new InvalidDataException("Expected a list of paired readings.");
                var comparisons = await VirtualReaders.CompareAsync(package, cases, stop.Token);
                foreach (var result in comparisons)
                    Console.WriteLine($"{result.Name} · {(result.Passed ? "passed" : "failed")} · " +
                        $"{string.Join(", ",result.Passed ? result.Differences : result.Failed)} {result.Branch} {result.Step}");
                if (args.Length == 4) await WriteAsync(args[3],new { package.Book.Id, package.Book.Edition, comparisons },stop.Token);
                return comparisons.All(c => c.Passed) ? 0 : 1;
            }
            if (args[0]=="sample")
            {
                if (!int.TryParse(args[2],out var count)) throw new FormatException("Enter a reader count from 1 to 10,000.");
                var sample = await VirtualReaders.SampleAsync(package,count,stop.Token);
                Console.WriteLine($"{sample.Readers} readers · {sample.Commands} commands · {sample.ScenesReached} scenes · {sample.Endings} endings · {sample.Failures} failures");
                foreach (var path in sample.VirtualReaders.Paths.Where(p=>p.Failure!=null)) Print(path);
                await WriteAsync(args[3],sample,stop.Token);
                return sample.Failures==0 ? 0 : 1;
            }
            if (args[0] is "playtest" or "stress" or "discover")
            {
                var report = args[0]=="discover" ? await VirtualReaders.DiscoverAsync(package,stop.Token) :
                    args[0]=="stress" ? await VirtualReaders.StressAsync(package,stop.Token) :
                    await VirtualReaders.RunAsync(package,stop.Token);
                foreach (var path in report.Paths) Print(path);
                foreach (var pair in report.Pairs)
                {
                    Console.WriteLine($"{pair.Left} / {pair.Right} · {pair.Failure?.Code ?? "passed"} · {pair.Comparison}");
                    if(pair.Impact!=null)Console.WriteLine(pair.Impact.Describe());
                }
                if (args.Length==3) await WriteAsync(args[2],report,stop.Token);
                return report.Paths.Any(p=>p.Failure!=null) || report.Pairs.Any(p=>p.Failure!=null) ? 1 : 0;
            }

            var file = args.Length==4 ? args[3] : Path.Combine(directory,"authoring",EditionPlaytest.FileName);
            await using var stream = File.OpenRead(file);
            if (stream.Length>8*1024*1024) throw new InvalidDataException("Playtest report exceeds 8 MiB.");
            using var json = await JsonDocument.ParseAsync(stream,cancellationToken:stop.Token);
            var data = json.RootElement;
            if (data.ValueKind!=JsonValueKind.Object) throw new InvalidDataException("Expected a playtest report.");
            if (data.TryGetProperty("virtualReaders",out var embedded)) data=embedded;
            var saved = data.Deserialize<VirtualReaderReport>(Json) ??
                throw new InvalidDataException("This edition has no virtual reader report.");
            var replay = await VirtualReaders.ReplayAsync(package,saved,args[2],stop.Token);
            Print(replay);
            var expected = saved.Paths.First(p=>p.Id==args[2]);
            if (VirtualReaders.FirstReplayDifference(expected, replay) is { } difference)
            {
                var location = difference.Step is int step ? $"Command {step} · " : "";
                Console.Error.WriteLine(location + difference.Message);
                return 1;
            }
            Console.WriteLine(replay.Failure == null ? "Path reproduced." : "First failure reproduced.");
            return 0;
        }
        finally { Console.CancelKeyPress -= Cancel; }
    }

    private static async Task WriteAsync(string filename,object report,CancellationToken token)
    {
        var path = Path.GetFullPath(filename);
        if (!Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a new JSON file for the report.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(report,Json);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        await output.WriteAsync(bytes,token);
        Console.WriteLine($"Saved {path}");
    }

    private static void Print(VirtualPath path)
    {
        var commands = path.Steps.Count == 1 ? "command" : "commands";
        Console.WriteLine($"{path.Id} · {path.Status} · {path.Steps.Count} {commands} · {path.Scenario ?? "default"} · {path.Note}");
        if (path.Completion is { } completion)
            Console.WriteLine($"  Stopped at {completion.SceneId} · turn {completion.Revision} · budget {completion.Budget} commands");
        if (path.Failure is {} failure)
            Console.WriteLine($"  {failure.Code} · turn {failure.Turn} · {failure.SceneId} · {failure.Message}");
    }
}
