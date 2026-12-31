using Numa.Web.Services;
using Microsoft.Extensions.Caching.Memory;
using System.Text.Json;
using Numa.Core;

namespace Numa.BookStudio;

// Use the original authored rules, scenarios and visibility gates in the Studio reader.
// The build digest also keeps preview sessions separate when an edition changes.
public sealed class PlaytestEdition
{
    private readonly IEditionEditorialFiles editorial;
    private long revision = -1;
    public PublishedBook? Current { get; private set; }
    internal string? BookId { get; private set; }
    internal string? BenchmarkBookId { get; }
    internal string? LoadError { get; private set; }

    internal string? RehearsalPath { get; }
    internal string? ExpansionReference { get; }
    public PlaytestEdition(IConfiguration configuration, IEditionEditorialFiles editorial,IHostEnvironment? environment=null)
    {
        this.editorial = editorial;
        if (configuration["Numa:Studio:ExpansionReference"] is {Length:>0} reference)
        {
            if (Path.IsPathFullyQualified(reference)) ExpansionReference=reference;
            else if (environment?.IsDevelopment()==true)
                ExpansionReference=Path.GetFullPath(reference,environment.ContentRootPath);
        }
        var bookId = configuration["Numa:Studio:PlaytestBook"];
        BenchmarkBookId = BenchmarkReview.ReferenceId(configuration);
        if (string.IsNullOrWhiteSpace(bookId)) return;
        if (bookId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            throw new InvalidDataException("The playtest book must be a book identifier.");
        BookId = bookId;
        if (environment?.IsDevelopment()==true &&
            configuration["Numa:Studio:ResponseRehearsal"] is {Length:>0} path)
            RehearsalPath=Path.GetFullPath(path,environment.ContentRootPath);
    }

    // Called on the web host's request-scoped instance only after checking the author grant.
    public void SelectPublishedEdition(PublishedBook edition)
    {
        if (BookId is not null || edition.UploadStatus is not null)
            throw new InvalidOperationException("Select one catalogue edition for this request.");
        BookId = edition.Book.Id;
        Current = edition;
    }

    public void Load(IReadOnlyList<StoredEdition> editions)
    {
        if (BookId is null) return;
        try
        {
            var catalog = new BookCatalog();
            catalog.Replace(editions);
            Current = catalog.Current(BookId);
            LoadError = null;
        }
        catch (Exception ex) when (StudioEditionCache.IsPackageError(ex))
        {
            Current = null;
            LoadError = ex.Message;
        }
    }

    // A package can be replaced by the command-line importer while Studio
    // stays open. Check the revision at page entry, never per media request.
    internal async Task RefreshAsync(PostgresReadingStore store,CancellationToken token)
    {
        if (BookId is null) return;
        var next = await store.CatalogRevisionAsync(token);
        if (next == Volatile.Read(ref revision)) return;
        var rows = await store.LoadTitleAsync(BookId,token:token);
        token.ThrowIfCancellationRequested();
        if (next < Volatile.Read(ref revision)) return;
        Load(rows);
        Volatile.Write(ref revision,next);
    }

    internal Task<byte[]?> EditorialFileAsync(PublishedBook edition,string name,CancellationToken token) =>
        editorial.EditorialFileAsync(edition.Book.Id,edition.Book.Edition,name,token);
}

internal static class StudioEditionCache
{
    internal static bool IsPackageError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or JsonException or InvalidOperationException or KeyNotFoundException;

    internal static PublishedBook Get(IMemoryCache cache, string directory) => GetBuild(cache, directory).Edition;

    internal static (PublishedBook Edition, StoryPackage Package) GetBuild(IMemoryCache cache, string directory) =>
        cache.GetOrCreate(directory, entry =>
        {
            entry.SlidingExpiration = TimeSpan.FromMinutes(15);
            return BookCatalog.LoadEditionFolder(directory);
        });
}
