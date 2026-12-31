using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StorageBenchmark
{
    private const int Repetitions = 20;
    private static readonly int[] Depths = [1,16,128,512,1024,2048];
    private sealed record Timing(double MedianMs,double P95Ms);
    private sealed record Result(string Book,string Edition,string Route,int Turns,int Bytes,int ColumnBytes,Timing Write,Timing Read,
        int FullSaveBytes,long JournalColumnBytes,int AppendBytes,Timing Append);

    // The full journal is built by the normal offline reader. Only the sampled
    // checkpoints enter PostgreSQL, avoiding several GiB of intermediate writes.
    internal static async Task RunAsync(string file)
    {
        var path = Path.GetFullPath(file);
        if (File.Exists(path) || !Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a new JSON file for the storage report.");
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        void Cancel(object? sender,ConsoleCancelEventArgs e) { e.Cancel = true; limit.Cancel(); }
        Console.CancelKeyPress += Cancel;
        try
        {
            var root = NumaLocalConnection.SolutionRoot(Environment.CurrentDirectory);
            // Deliberately ignore configured deployment connection strings.
            var connection = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(),root);
            await using var database = new PostgresReadingStore(connection);
            await using var sizes = new NpgsqlConnection(connection);
            var results = new List<Result>();
            var bytes = new List<int>();
            using var listener = new MeterListener();
            listener.InstrumentPublished = (instrument,l) =>
            {
                if (instrument.Meter.Name=="Numa.Story" && instrument.Name=="numa.reading.save.size")
                    l.EnableMeasurementEvents(instrument);
            };
            listener.SetMeasurementEventCallback<int>((metric,value,tags,_)=>bytes.Add(value));
            listener.Start();
            var owner = "storage-check-"+Guid.NewGuid().ToString("N");
            var books = Program.FindBooks();
            var catalog = new BookCatalog(books);
            using var stub = new ProviderStub();
            using var http = new HttpClient(stub);
            var (writer,menus) = ProviderStub.Services(http,false);
            var memory = new MemoryStore();
            var reader = new ReaderLibrary(catalog,memory,new TestIdentity(owner,registered:true),writer,menus);
            var token = limit.Token;
            foreach (var published in catalog.Latest.Where(b=>b.Book.Id==Program.NikaId || b.Book.Id=="tom-sawyer"))
            {
                token.ThrowIfCancellationRequested();
                var id = published.Book.Id;
                var package = published.Package ?? StoryPackage.Load(Program.LatestBookPath(id,books));
                var route = (await VirtualReaders.RunAsync(package,token)).Paths.Single(p=>p.Id=="source");
                Check.That(route.Status=="passed" && route.Steps.Count>0,"source route ready for storage check");
                await memory.GrantBookAsync(owner,id,token);
                var current = await reader.StartAsync(id,route.Scenario);
                foreach (var step in route.Steps)
                {
                    token.ThrowIfCancellationRequested();
                    var end = Math.Max(0,current.SourceSegments.Count-1);
                    current = step.Kind switch
                    {
                        "choice" => await reader.ChooseAsync(current.Id,current.Revision,step.Input,current.SubmissionId,end),
                        "custom" => await reader.CustomAsync(current.Id,current.Revision,step.Input,current.SubmissionId,sourcePart:end),
                        _ => throw new InvalidDataException("The source path needs a supported prepared choice.")
                    };
                }
                Check.That(current.Ended,"the source path reached its ending before storage measurement");
                await SampleAsync(current,"source");
                await memory.DeleteAsync(owner,current.Id);
            }
            var longRun = await reader.StartAsync(Program.NikaId);
            foreach (var depth in Depths)
            {
                while (longRun.Revision<depth)
                {
                    token.ThrowIfCancellationRequested();
                    longRun = await reader.CustomAsync(longRun.Id,longRun.Revision,"wait 1 minute",longRun.SubmissionId);
                }
                await SampleAsync(longRun,"repeated-wait");
            }
            Check.That(stub.Calls==0 && (await database.ListAsync(owner)).Count==0,
                "offline benchmark made no provider calls and removed all temporary saves");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var report = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            await JsonSerializer.SerializeAsync(report,new
            {
                version=2, database="numa_reader_dev", providerCalls=stub.Calls, repetitions=Repetitions,
                checkpoints=results.Count, timedWrites=results.Count*Repetitions, timedReads=results.Count*Repetitions, timedAppends=results.Count*Repetitions,
                turns=results.Where(r=>r.Route=="source").Sum(r=>r.Turns)+longRun.Revision, cleanupVerified=true, results
            },new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true},token);

            async Task SampleAsync(ReadingView view,string route)
            {
                token.ThrowIfCancellationRequested();
                var snapshot = (await memory.GetAsync(owner,view.Id)).Save;
                var book = catalog.For(snapshot);
                Check.That(snapshot.State.Revision==view.Revision && snapshot.Moments.Count==view.Revision+1,
                    "the reading has a complete journal");
                var writes = new List<double>();
                var reads = new List<double>();
                var revision = (await database.WriteAsync(owner,book,snapshot,null)).Revision;
                try
                {
                    await database.GetAsync(owner,view.Id);
                    Check.That(bytes.Count>0 && bytes[^1]<16*1024*1024,"missing size or checkpoint exceeds the 16 MiB trial budget");
                    if (sizes.State!=System.Data.ConnectionState.Open) await sizes.OpenAsync(token);
                    await using var column = new NpgsqlCommand("""
                        SELECT pg_catalog.pg_column_size(save_json),
                            (SELECT coalesce(sum(pg_catalog.pg_column_size(entry)),0)
                             FROM numa_reader.reading_journal WHERE reading_id=$2)
                        FROM numa_reader.readings
                        WHERE owner=$1 AND id=$2 AND revision=$3
                        """,sizes);
                    column.Parameters.AddWithValue(owner);
                    column.Parameters.AddWithValue(view.Id);
                    column.Parameters.AddWithValue(revision);
                    int columnBytes;
                    long journalBytes;
                    await using(var row=await column.ExecuteReaderAsync(token))
                    {
                        if(!await row.ReadAsync(token)) throw new InvalidDataException("A storage sample disappeared.");
                        columnBytes=row.GetInt32(0);
                        journalBytes=row.GetInt64(1);
                    }
                    bytes.Clear();
                    for (int i=0;i<Repetitions;i++)
                    {
                        token.ThrowIfCancellationRequested();
                        var start = Stopwatch.GetTimestamp();
                        var written = await database.WriteAsync(owner,book,snapshot,revision);
                        writes.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                        start = Stopwatch.GetTimestamp();
                        var read = await database.GetAsync(owner,view.Id);
                        reads.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                        revision++;
                        Check.That(read.Revision==revision && written.Revision==revision &&
                            read.Save.State.Id==view.Id && read.Save.State.Revision==view.Revision &&
                            read.Save.Moments.Count==snapshot.Moments.Count && read.Save.EditionDigest==book.Digest &&
                            read.Save.LastSubmission==snapshot.LastSubmission && read.Save.Moments[^1].Text==snapshot.Moments[^1].Text,
                            "a measured write and reload preserved the reading");
                    }
                    Check.That(bytes.Count==Repetitions && bytes.Distinct().Count()==1,"one stable serialized size per write");
                    var rewritten=bytes[0];
                    // Rerun the same final transition on independent copies of its true predecessor.
                    // Exclude the setup, verification and cleanup from the timed write.
                    var earlier=await reader.ForkAsync(view.Id,view.Revision-1);
                    var parent=(await memory.GetAsync(owner,earlier.Id)).Save;
                    await memory.DeleteAsync(owner,earlier.Id);
                    var appendTimes=new List<double>();
                    var appendSizes=new List<int>();
                    int full=JsonSerializer.SerializeToUtf8Bytes(snapshot,JsonSerializerOptions.Web).Length;
                    for(int i=0;i<Repetitions;i++)
                    {
                        token.ThrowIfCancellationRequested();
                        var id=Guid.NewGuid();
                        var seed=parent with {State=parent.State with {Id=id}};
                        var transition=snapshot with
                        {
                            ParentId=seed.ParentId,ParentTurn=seed.ParentTurn,
                            State=snapshot.State with {Id=id,Turns=[..seed.State.Turns,snapshot.State.Turns[^1]]},
                            Moments=[..seed.Moments.Take(seed.Moments.Count-1),snapshot.Moments[^2],snapshot.Moments[^1]]
                        };
                        await database.WriteAsync(owner,book,seed,null);
                        try
                        {
                            bytes.Clear();
                            var start=Stopwatch.GetTimestamp();
                            var changed=await database.WriteAsync(owner,book,transition,0);
                            appendTimes.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                            appendSizes.Add(bytes.Single());
                            var loaded=await database.GetAsync(owner,id);
                            Check.That(changed.Revision==1 && loaded.Revision==1 && loaded.Save.State.Revision==view.Revision &&
                                loaded.Save.Moments.Count==view.Revision+1 && loaded.Save.Moments[^1].Text==snapshot.Moments[^1].Text &&
                                loaded.Save.Moments[^2].ReadThrough==snapshot.Moments[^2].ReadThrough &&
                                loaded.Save.State.Turns[^1].ActionId==snapshot.State.Turns[^1].ActionId,
                                "a timed append kept the resolved turn and the source boundary");
                        }
                        finally { await database.DeleteAsync(owner,id); }
                    }
                    Check.That(appendSizes.Distinct().Count()==1,"stable payload for the same transition");
                    var sample = new Result(book.Book.Id,book.Book.Edition,route,view.Revision,rewritten,columnBytes,
                        Describe(writes),Describe(reads),full,journalBytes,appendSizes[0],Describe(appendTimes));
                    results.Add(sample);
                    Console.WriteLine($"{sample.Book} {route} · {sample.Turns} turns · {sample.Bytes} bytes · " +
                        $"append {sample.AppendBytes}/{sample.FullSaveBytes} bytes · p95 append {sample.Append.P95Ms} ms · "+
                        $"rewrite {sample.Write.P95Ms} ms · read {sample.Read.P95Ms} ms");
                }
                finally { await database.DeleteAsync(owner,view.Id); }
            }
        }
        finally { Console.CancelKeyPress -= Cancel; }
    }

    private static Timing Describe(List<double> values)
    {
        values.Sort();
        return new(Math.Round((values[values.Count/2-1]+values[values.Count/2])/2,3),
            Math.Round(values[(int)Math.Ceiling(values.Count*.95)-1],3));
    }
}
