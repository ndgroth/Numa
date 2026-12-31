using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Numa.Web.Components;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class FreeBookChecks
{
    internal static async Task RunAsync()
    {
        using var wire = new CatalogueFixture();
        var downloads = new BookDownloads(wire);
        var catalogue = new FreeBookCatalogue(new(downloads), new(downloads));
        var search = new BookSearch("lake & Field", "Adventure & mystery", "ascending");
        var results = await catalogue.SearchAsync(search, 1, BookSources.Both, default);
        var query = QueryHelpers.ParseQuery(wire.LastQuery);
        Check.That(query["search"] == search.Words && query["topic"] == search.Topic &&
            query["sort"] == "ascending" && query["languages"] == "en" && query["copyright"] == "false" &&
            query["mime_type"] == "text/plain", "both search fields remain literal, and only English public texts are requested");
        Check.That(results is { Next: BookSources.Gutenberg, Unavailable: BookSources.None,
            Books: [{ Provider: "gutenberg", Id: "123" }, { Provider: "archive", Id: "pier" }] } &&
            wire.Downloads == 0, "Gutenberg takes precedence, scans add unique works and browsing never downloads them");

        var history = new BookSearchHistory();
        var first = history.Merge(1, results);
        var later = history.Merge(2, await catalogue.SearchAsync(search, 2, BookSources.Gutenberg, default));
        Check.That(first.Books.Count == 2 && later.Books.Count == 0 &&
            history.Merge(1, results).Books is [{ Id: "123" }, { Id: "124", Provider: "gutenberg" }] && wire.ArchiveRequests == 1,
            "later Gutenberg matches displace earlier scans, repeated books stay hidden and exhausted sources are skipped");
        var book = first.Books[0];
        Check.That(book.WorkKey == (book with { Title = "Lake: a novel", Author = "Amélie Field, 1832–1899" }).WorkKey &&
            book.WorkKey != (book with { Author = "John Field" }).WorkKey &&
            book.WorkKey != (book with { Title = "The Lake, Volume II" }).WorkKey,
            "normalization retains genuinely different authors and volumes");
        await CheckBrowserAsync(catalogue, first.Books);
        var requests = wire.ArchiveRequests;
        wire.TransientFailure = true;
        var recovered = await catalogue.SearchAsync(search, 1, BookSources.Archive, default);
        Check.That(recovered.Unavailable == BookSources.None && recovered.Books.Count > 0 &&
            wire.ArchiveRequests == requests + 2, "one short catalogue outage recovers without repeating a book download");
        wire.NoDns = true;
        var disconnected = await catalogue.SearchAsync(search, 1, BookSources.Both, default);
        Check.That(disconnected.Unresolved == BookSources.Both && disconnected.Unavailable == BookSources.Both &&
            wire.ArchiveRequests == requests + 3, "DNS failures identify affected sources without retrying");
        wire.NoDns = false;
        wire.ArchiveUnavailable = true;
        var partial = await catalogue.SearchAsync(search, 1, BookSources.Both, default);
        Check.That(partial is { Unavailable: BookSources.Archive, Books: [{ Id: "123" }] },
            "a failed supplement leaves Gutenberg searchable");

        var (choice, bytes) = await catalogue.DownloadAsync("gutenberg", "123", default);
        Check.That(choice.Id == book.Id && choice.Title == book.Title && choice.Author == book.Author,
            "selected book metadata is resolved on the server");
        Check.That(bytes.Length > 0 && wire.Downloads == 1 && choice.FileName == "pg123.txt" &&
            choice.Source == "https://www.gutenberg.org/ebooks/123", "only the selected text is retrieved from the book mirror");
        wire.Withdrawn = true;
        await Check.ThrowsAsync<InvalidDataException>(() => catalogue.DownloadAsync("gutenberg", "123", default),
            "a changed copyright notice prevents import");
        wire.Withdrawn = false;
        await Check.ThrowsAsync<InvalidDataException>(() => catalogue.DownloadAsync("gutenberg", "124", default),
            "a different book returned for the requested identifier cannot be imported");
        await Check.ThrowsAsync<InvalidDataException>(() => catalogue.DownloadAsync("other", "123", default),
            "only supported catalogues can supply books");
        await Check.ThrowsAsync<InvalidDataException>(() => catalogue.DownloadAsync("gutenberg", "123/other", default),
            "a form cannot choose a download URL");
        Check.That(wire.Downloads == 1, "failed selections never fetch a book");
        await Check.ThrowsAsync<InvalidDataException>(() => downloads.FetchAsync("https://gutendex.com/books/",
            4, TimeSpan.FromSeconds(1), default), "oversized catalogue responses are rejected");
        using var leaving = new CancellationTokenSource();
        wire.CancelSearch = leaving;
        await Check.ThrowsAsync<OperationCanceledException>(
            () => catalogue.SearchAsync(search, 1, BookSources.Gutenberg, leaving.Token),
            "a transport failure during a switch back to My PDF is treated as a cancelled search");
        Console.WriteLine("Passed English catalogue search, provenance, deduplication, selection and source availability checks.");
    }

    private static async Task CheckBrowserAsync(FreeBookCatalogue catalogue, IReadOnlyList<FreeBook> books)
    {
        var browser = new FreeBookBrowser();
        await using var services = new ServiceCollection().AddLogging().AddSingleton(catalogue)
            .AddSingleton<IComponentActivator>(new BrowserActivator(browser))
            .AddSingleton<AntiforgeryStateProvider>(new TestAntiforgery())
            .AddSingleton<IJSRuntime>(new StaticRenderJs()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var view = await renderer.RenderComponentAsync<FreeBookBrowser>();
            var html = view.ToHtmlString();
            Check.That(html.Contains("Subject keyword") && html.Contains("Next results") &&
                html.Contains("free-book-origin\">Project Gutenberg") && html.Contains("free-book-origin\">Internet Archive") &&
                html.Split("class=\"free-book-row\"").Length == 3 && !html.Contains("Import and publish"),
                "each selectable row identifies its source, with no import form before selection");
            var select = EventCallback.Factory.Create<FreeBook>(browser, browser.Select);
            foreach (var book in books)
            {
                await select.InvokeAsync(book);
                html = view.ToHtmlString();
                Check.That(html.Contains($"action=\"/uploads/books/{book.Provider}/{book.Id}\"") &&
                    html.Contains($"href=\"{book.Source}\"") && html.Contains("name=\"aiLimit\"") &&
                    html.Contains("test-verification") && html.Contains("your private library") &&
                    html.Contains("Import and publish") && !html.Contains("name=\"title\""),
                    "the selected source determines the protected private import form and spending limit");
            }
        });
    }

    private sealed class BrowserActivator(FreeBookBrowser browser) : IComponentActivator
    {
        public IComponent CreateInstance(Type type) => type == typeof(FreeBookBrowser) ? browser :
            (IComponent)Activator.CreateInstance(type)!;
    }

    private sealed class TestAntiforgery : AntiforgeryStateProvider
    {
        public override AntiforgeryRequestToken GetAntiforgeryToken() => new("test-verification", "test-token");
    }

    private sealed class CatalogueFixture : HttpMessageHandler, IHttpClientFactory
    {
        internal string LastQuery = "";
        internal int ArchiveRequests, Downloads;
        internal bool ArchiveUnavailable, Withdrawn, TransientFailure, NoDns;
        internal CancellationTokenSource? CancelSearch;
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "archive.org") ArchiveRequests++;
            if (NoDns) throw new HttpRequestException(HttpRequestError.NameResolutionError, "unresolved");
            if (uri.Host == "archive.org")
            {
                if (TransientFailure || ArchiveUnavailable)
                {
                    TransientFailure = false;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                }
                object Scan(string identifier, string title) => new
                {
                    identifier, title, mediatype = "texts", creator = "Amelie Field", format = "DjVuTXT",
                    licenseurl = "https://creativecommons.org/publicdomain/zero/1.0/", language = "eng"
                };
                return Json(new { response = new { numFound = 2, docs = new[] { Scan("lake", "Lake"), Scan("pier", "Pier") } } });
            }
            if (uri.Host == "gutendex.com")
            {
                if (CancelSearch is { } leaving)
                {
                    leaving.Cancel();
                    throw new IOException("Catalogue connection closed.");
                }
                LastQuery = uri.Query;
                var args = QueryHelpers.ParseQuery(uri.Query);
                object Entry(int id, string title, string language = "en", bool? copyright = false) => new
                {
                    id, title, languages = new[] { language }, copyright, media_type = "Text",
                    authors = new[] { new { name = "Field, Amélie" } },
                    formats = new Dictionary<string, string> { ["text/plain; charset=utf-8"] = "https://example.invalid/ignore" }
                };
                if (args.ContainsKey("ids")) return Json(new { count = 1, results = new[] { Entry(123, "The Lake", copyright: Withdrawn) } });
                if (args.TryGetValue("page", out var page) && page == "2")
                    return Json(new { count = 5, results = new[] { Entry(123, "The Lake"), Entry(124, "Pier") } });
                return Json(new { count = 5, next = "https://example.invalid/ignore", results = new[]
                {
                    Entry(123, "The Lake"), Entry(123, "The Lake"), Entry(456, "Le lac", "fr"),
                    Entry(789, "Protected", copyright: true), Entry(999, "Missing rights", copyright: null)
                } });
            }
            Check.That(uri.AbsoluteUri == "https://gutenberg.pglaf.org/cache/epub/123/pg123.txt",
                "the text source is derived from the verified identifier only");
            Downloads++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("The Lake") });

            static Task<HttpResponseMessage> Json(object value) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(value)) });
        }
    }
}
