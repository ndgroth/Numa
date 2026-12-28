using Numa.Core;
using Numa.BookStudio;
using Microsoft.Extensions.Configuration;
using Numa.Web.Services;
using System.Security.Cryptography;
using System.Text.Json;

namespace Numa.Checks;

internal static class BenchmarkTrial
{
    internal static async Task VerifyReferenceAsync(string path,string source)
    {
        var local=new BookCatalog(Path.GetFullPath(path)).Latest.Single();
        var connection=NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(),Environment.CurrentDirectory);
        await using var database=new PostgresReadingStore(connection);
        var live=await BenchmarkReview.LoadPublicAsync(database,local.Book.Id,null,default)
            ?? throw new InvalidDataException("A single listed publication was required.");
        await using var stream=File.OpenRead(Path.GetFullPath(source));
        var hash=Convert.ToHexString(await SHA256.HashDataAsync(stream));
        var manifest=await database.EditorialFileAsync(live.Book.Id,live.Book.Edition,"references.json",default);
        var stored=await database.EditorialFileAsync(live.Book.Id,live.Book.Edition,"manuscript.md",default);
        Check.That(local.Book.Edition==live.Book.Edition && local.Digest==live.Digest &&
            ShelfComparison.ManuscriptHash(manifest,live.Book.Id,live.Book.Edition)==hash &&
            stored!=null && Convert.ToHexString(SHA256.HashData(stored))==hash,
            "The live edition, deployment, source reference and supplied manuscript must agree.");
        static IEnumerable<(int Chapter,string Title,string Passage)> Complete(BookEdition book) =>
            book.Scenes.Where(s=>s.ViewpointId==FullBookCompiler.BaselineId).Select(s=>(s.Chapter,s.Title,s.Passage));
        Check.That(Complete(local.Book).Any() && Complete(local.Book).SequenceEqual(Complete(live.Book)),
            "Complete-text passages must match the publication in order.");
        Console.WriteLine($"{live.Book.Title} {live.Book.Edition} · {Complete(live.Book).DistinctBy(p=>p.Chapter).Count()} sections · " +
            $"source {hash} · deployment and PostgreSQL agree.");
    }

    internal static async Task RunAsync(string reference,string target,string output)
    {
        // Read a verified edition in place. Never write a copy of the book.
        var benchmark=await EditionBenchmark.MeasureAsync(StoryPackage.Load(Path.GetFullPath(reference)));
        EditionBenchmark subject;
        string? sourceHash=null;
        if (Directory.Exists(target))
            subject=await EditionBenchmark.MeasureAsync(StoryPackage.Load(Path.GetFullPath(target)));
        else
        {
            var source=await ManuscriptImporter.ImportAsync(Path.GetFullPath(target),default,false);
            var draft=FullBookCompiler.CreateDraft(source,new("Source survey","Independent manuscript","",[]));
            var roles=draft.Scenes.Select(s=>s.Viewpoint).Distinct().ToArray();
            var issues=EditionCompiler.Check(draft,source,roles);
            if (issues.Count>0) throw new InvalidDataException(string.Join("\n",issues.Take(3)));
            sourceHash=source.Sha256;
            subject=await EditionBenchmark.MeasureAsync(EditionCompiler.Rehearse(draft,source,roles));
        }
        var rows=BenchmarkReview.Compare(subject,benchmark);
        Check.That(rows.Count==11 && rows.All(r=>r.Reference!=null),"same measures for subject and reference");
        var data=new { version=1,kind=sourceHash==null?"publication":"source survey",sourceHash,subject,benchmark,
            priorities=rows.Where(r=>r.Priority>0).OrderBy(r=>r.Priority).Select(r=>r.Subject.Area) };
        var folder=Directory.CreateDirectory(Path.GetFullPath(output)).FullName;
        var name=sourceHash ?? ManuscriptCast.Hash(subject.Digest);
        await File.WriteAllBytesAsync(Path.Combine(folder,name+".json"),
            JsonSerializer.SerializeToUtf8Bytes(data,new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true}));
        Console.WriteLine($"{subject.BookId} · {subject.Routes} routes · {subject.Played}/{subject.Sampled} sample · {name}");
        foreach (var row in rows)
            Console.WriteLine($"{row.Subject.Area} · {row.Subject.Passed}/{row.Subject.Total} reference {row.Reference!.Passed}/{row.Reference.Total}");
    }
}
