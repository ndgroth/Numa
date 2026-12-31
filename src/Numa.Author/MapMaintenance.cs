using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Author;

internal static class MapMaintenance
{
    internal static async Task<int> RunAsync(string[] ids,bool apply)
    {
        using var stop=new CancellationTokenSource();
        void Cancel(object? sender,ConsoleCancelEventArgs e) { e.Cancel=true; stop.Cancel(); }
        Console.CancelKeyPress+=Cancel;
        try
        {
            var token=stop.Token;
            var books=NumaDataPaths.Books(NumaDataPaths.Root(AppContext.BaseDirectory));
            var changes=new List<ReadingMapUpdate>();
            foreach (var id in ids)
            {
                var current=NumaDataPaths.FindPublication(books,id)??throw new InvalidOperationException($"No publication for {id}.");
                var folder=current.Folder;
                var project=Directory.GetParent(folder)!.FullName;
                var (edition,package)=BookCatalog.LoadEditionFolder(folder);
                var prepared=await GeographyAgent.PrepareAsync(package,project,token);
                var map=prepared.Map??throw new InvalidDataException($"No cited geography for {id}.");
                var prior=await File.ReadAllBytesAsync(Path.Combine(folder,"catalog.json"),token);
                var updated=GeographyAgent.Attach(prior,package,map);
                var counts=prepared.Coverage;
                Console.WriteLine($"{id} {current.Edition} · {counts.Places} labels / {counts.Positions} positions · " +
                    $"{counts.Chapters}/{counts.TotalChapters} chapters · {counts.Scenes} scenes · " +
                    $"{counts.Connections} connections · {counts.Journeys} timed actions · {counts.ReturnWalks} approved walks.");
                foreach (var guess in prepared.Suggestions.Take(20))
                    Console.WriteLine($"Review only · {guess.SceneId} · {guess.PlaceId} · similarity {guess.Similarity:F3}");
                Console.WriteLine($"Unpublished ML suggestions: {prepared.Suggestions.Count}");
                changes.Add(new(id,current.Edition,edition.Digest,prior,updated));
            }
            if (!apply) return 0;
            var config=new ConfigurationBuilder().Build();
            await using var store=new PostgresReadingStore(NumaLocalConnection.Resolve(config,Environment.CurrentDirectory));
            var changed=await store.ApplyReadingMapsAsync(changes,token);
            foreach (var item in changes)
            {
                var record=(await store.LoadTitleAsync(item.BookId,token:token)).Single();
                if (record.Digest!=item.Digest || !record.Metadata.AsSpan().SequenceEqual(item.After))
                    throw new InvalidDataException($"Check the deployed metadata of {item.BookId}.");
            }
            Console.WriteLine($"Updated {changed} maps and verified {changes.Count} publications.");
            return 0;
        }
        finally { Console.CancelKeyPress-=Cancel; }
    }
}
