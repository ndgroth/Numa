using System.Security.Cryptography;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CatalogStorageChecks
{
    internal static IReadOnlyList<StoredEdition> ReadPackages(string root, BookCatalog original)
    {
        var records = new List<StoredEdition>();
        foreach (var bookPath in Directory.EnumerateFiles(root, "book.json", SearchOption.AllDirectories))
        {
            var folder = Path.GetDirectoryName(bookPath)!;
            var package = Numa.Core.StoryPackage.Load(folder);
            var old = original.Edition(package.Book.Id, package.Book.Edition);
            var moduleDir = Path.Combine(folder, "world");
            var modules = Directory.Exists(moduleDir) ? Directory.GetFiles(moduleDir, "*.json").Select(p => new StoredFile(Path.GetFileName(p), File.ReadAllBytes(p))).ToArray() : [];
            var assets = old.Assets.Select(a => new StoredAssetHash(a.Key, SHA256.HashData(File.ReadAllBytes(a.Value)))).ToArray();
            var metadata = Path.Combine(folder, "catalog.json");
            records.Add(new(package.Book.Id, package.Book.Edition, File.ReadAllBytes(bookPath), File.ReadAllBytes(Path.Combine(folder, "world.json")),
                File.Exists(metadata) ? File.ReadAllBytes(metadata) : "{}"u8.ToArray(), old.Digest, modules, assets));
        }
        return records;
    }

    internal static void Cancellation()
    {
        var root = Program.Fixture("station");
        var catalog = new BookCatalog(root);
        var row = ReadPackages(root, catalog).Single();
        var previous = catalog.Current(row.Id);
        Check.Throws<OperationCanceledException>(() => catalog.Replace([], new CancellationToken(canceled: true)),
            "a cancelled empty refresh cannot clear the shelf");

        using var validation = new CancellationTokenSource();
        var assets = new CancelAfterFirst<StoredAssetHash>([new("first", new byte[SHA256.HashSizeInBytes]), new("bad", [])], validation);
        Check.Throws<OperationCanceledException>(() => catalog.Replace([row with { Assets = assets }], validation.Token),
            "cancellation during asset validation stops before the next invalid entry");

        using var complete = new CancellationTokenSource();
        var hidden = row with { Metadata = """{"unlisted":true}"""u8.ToArray() };
        var records = new CancelAfterFirst<StoredEdition>([hidden], complete);
        Check.Throws<OperationCanceledException>(() => catalog.Replace(records, complete.Token),
            "cancellation after the final edition prevents publication");
        Check.That(ReferenceEquals(catalog.Current(row.Id), previous) && ReferenceEquals(catalog.Edition(row.Id, row.Edition), previous),
            "the previous listing and saved-reading edition survive cancelled refreshes");
        catalog.Replace([hidden]);
        Check.That(catalog.Latest.Count == 0 && catalog.Edition(row.Id, row.Edition).DatabaseBacked,
            "a subsequent refresh can publish the complete replacement");
    }

    // Cancel at a specific enumeration boundary without relying on a timer or the size of the edition.
    private sealed class CancelAfterFirst<T>(T[] items, CancellationTokenSource stop) : IReadOnlyList<T>
    {
        public int Count => items.Length;
        public T this[int index] => items[index];
        public IEnumerator<T> GetEnumerator()
        {
            yield return items[0];
            stop.Cancel();
            for (var i = 1; i < items.Length; i++) yield return items[i];
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public static async Task RunAsync(string root, BookCatalog original)
    {
        var records = ReadPackages(root,original);
        var restored = new BookCatalog();
        restored.Replace(records);
        foreach (var row in records)
            Check.That(restored.Edition(row.Id, row.Edition).Digest == original.Edition(row.Id, row.Edition).Digest, "database package preserves saved-reading digest");
        var bad = records.ToArray();
        bad[0] = bad[0] with { Digest = new string('0', 64) };
        Check.Throws<InvalidOperationException>(() => restored.Replace(bad), "changed stored package must not replace the valid catalogue");
        Check.That(restored.Edition(records[0].Id, records[0].Edition).Digest == records[0].Digest, "failed refresh retains old catalogue");
        var versions = records.GroupBy(row => row.Id).FirstOrDefault(group => group.Count() > 1);
        if (versions is not null)
        {
            var newest = versions.MaxBy(row => Version.Parse(row.Edition))!;
            restored.Replace(versions.Select(row => row == newest
                ? row with { Metadata = """{"unlisted":true}"""u8.ToArray() } : row).ToList());
            Check.That(restored.Latest.Count == 0 && versions.All(row => restored.Edition(row.Id, row.Edition).Digest == row.Digest),
                "unlisting a title retains its saved editions without offering an older edition in the catalogue");
        }
        await CheckPersonalBookAsync(records.MinBy(r => r.Book.Length)!);
        CheckSaleAmounts();
        Console.WriteLine("Passed database edition reconstruction and saved-reading digests.");
    }

    internal static Task CheckAuthorAccessAsync()
    {
        var root = Program.Fixture("station");
        return CheckPersonalBookAsync(ReadPackages(root, new BookCatalog(root)).Single());
    }

    private static async Task CheckPersonalBookAsync(StoredEdition row)
    {
        var catalog = new BookCatalog();
        var store = new MemoryStore { PersonalBook = row.Id };
        using var http = new HttpClient(new ProviderStub());
        var (writer,menus) = ProviderStub.Services(http,false);
        ReaderLibrary Library(string id, bool registered = true) =>
            new(catalog,store,new TestIdentity(id,registered:registered),writer,menus);
        var author = Library("author");
        var moderator = Library("reviewer");
        var stranger = Library("someone-else");
        var buyer = Library("buyer");
        var guest = Library("guest",false);
        catalog.Replace([row with { Metadata = """{"includedWithAccount":true}"""u8.ToArray() }]);
        store.AuthoredTitle = row.Id;
        Check.That((await author.BooksForReaderAsync()).Single() is { IsCatalogueAuthor: true, StudioProjectId: null } &&
            (await author.CatalogueForReaderAsync()).Single().HasStudio &&
            !(await moderator.BooksForReaderAsync()).Single().HasStudio &&
            !(await stranger.CatalogueForReaderAsync()).Single().HasStudio &&
            !(await guest.CatalogueForReaderAsync()).Single().HasStudio,
            "only explicitly linked authors can review a published catalogue title in Studio");
        store.AuthoredTitle = null;
        // Even a package normally included with every account must stay private until approved.
        var upload = row with { Metadata = """{"includedWithAccount":true}"""u8.ToArray() };
        foreach (var status in new[] {"private","pending","declined"})
        {
            catalog.Replace([upload with { UploadStatus=status }]);
            Check.That((await author.BooksForReaderAsync()).Single() is { Private: true, FreeToRead: false } card &&
                card.StudioProjectId == store.ProjectId &&
                (await author.CatalogueForReaderAsync()).Count == 0, "private ownership cannot publish a title");
            Check.That((await stranger.BooksForReaderAsync()).Count==0 && (await guest.BooksForReaderAsync()).Count==0 &&
                (await moderator.BooksForReaderAsync()).Count==0, "a review does not grant ownership");
            await Check.ThrowsAsync<InvalidOperationException>(()=>stranger.StartAsync(row.Id),"only the uploader can start a private reading");
            await Check.ThrowsAsync<InvalidOperationException>(()=>stranger.PreviewUploadAsync(row.Id,row.Edition),"guessed review URLs fail");
            if (status=="pending") await moderator.PreviewUploadAsync(row.Id,row.Edition);
            else await Check.ThrowsAsync<InvalidOperationException>(()=>moderator.PreviewUploadAsync(row.Id,row.Edition),"a preview requires a pending submission");
        }
        var reading = await author.StartAsync(row.Id);
        catalog.Replace([upload with { UploadStatus = "approved", UploadPriceCents = 999 }]);
        Check.That((await guest.CatalogueForReaderAsync()).Single() is { Private: false, Shareable: true, FreeToRead: false, CatalogueOnly: true, PriceCents: 999 } &&
            (await buyer.BooksForReaderAsync()).Count == 0, "a paid upload is public but requires ownership to read");
        await Check.ThrowsAsync<InvalidOperationException>(() => buyer.StartAsync(row.Id), "listing a paid upload does not unlock it");
        await store.GrantBookAsync("buyer", row.Id, CancellationToken.None);
        await buyer.StartAsync(row.Id);
        Check.That((await buyer.BooksForReaderAsync()).Single().StudioProjectId is null &&
            (await buyer.CatalogueForReaderAsync()).Single().StudioProjectId is null &&
            (await author.CatalogueForReaderAsync()).Single().StudioProjectId == store.ProjectId,
            "a purchase never transfers the importer’s Studio access");
        catalog.Replace([upload with { UploadStatus="approved" }]);
        Check.That((await guest.CatalogueForReaderAsync()).Single() is { FreeToRead: true, Private: false } &&
            (await stranger.BooksForReaderAsync()).Single() is { StudioProjectId: null } other && other.Id == row.Id &&
            (await guest.CatalogueForReaderAsync()).Single().StudioProjectId is null &&
            (await author.BooksForReaderAsync()).Single().StudioProjectId == store.ProjectId &&
            (await author.GetAsync(reading.Id)).Id==reading.Id,"approval enables sharing while preserving the original private save");
    }

    private static void CheckSaleAmounts()
    {
        Check.That(new BookSale(1000, "EUR", "acct_example") is { NumaCents: 300, AuthorCents: 700 } &&
            new BookSale(999, "EUR", "acct_example") is { NumaCents: 300, AuthorCents: 699 } &&
            new BookSale(999, "EUR", null) is { NumaCents: 999, AuthorCents: 0 }, "sales use exact minor units and the author receives the remainder");
        Check.That(BookSale.TryUploadPrice("", out var free) && free == 0 && BookSale.TryUploadPrice("7.49", out var price) && price == 749 &&
            !BookSale.TryUploadPrice("0.10", out _) && !BookSale.TryUploadPrice("2.005", out _), "the submission price accepts free or a valid EUR amount");
    }
}
