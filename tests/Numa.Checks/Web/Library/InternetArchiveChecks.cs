using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class InternetArchiveChecks
{
    internal static async Task RunAsync()
    {
        const string id = "book_1901";
        const string license = "https://creativecommons.org/publicdomain/mark/1.0/";
        const string delivery = "https://ia800308.us.archive.org/21/items/book_1901/Book%201901_djvu.txt";
        const string text = "CHAPTER I\n\nAn unfamiliar ship arrived.";
        var metadata = new Dictionary<string, object>
        {
            ["identifier"] = id, ["title"] = "At Port", ["creator"] = new[] { "Morgan, Alice" },
            ["subject"] = "Adventure", ["language"] = "eng", ["mediatype"] = "texts",
            ["format"] = new[] { "DjVuTXT", "Text PDF" }, ["licenseurl"] = license
        };
        var file = new { name = "Book 1901_djvu.txt", format = "DjVuTXT", size = text.Length.ToString(), @private = false };
        var location = delivery;
        var completed = 0;
        using var wire = new Wire(uri =>
        {
            if (uri.AbsolutePath == "/advancedsearch.php")
            {
                var args = QueryHelpers.ParseQuery(uri.Query);
                var filter = args["q"].ToString();
                Check.That(uri.Host == "archive.org" && args["page"] == "2" && args["rows"] == "10" &&
                    filter.Contains("title:\"port\"") && filter.Contains("creator:\"Morgan\"") &&
                    filter.Contains("subject:\"adventure\"") && filter.Contains("licenseurl:http*publicdomain*") &&
                    !filter.Contains("language:fr") && args["sort[]"][0] == "publicdate desc",
                    "archive filters include words, subjects and sorting without interpreting user query operators");
                Dictionary<string, object> Other(string key, object field) =>
                    new(metadata) { ["identifier"] = $"other-{key}", [key] = field };
                return new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { response = new { numFound = 28, docs = new[]
                    {
                        metadata, Other("language", new[] { "eng", "fre" }), Other("licenseurl", "https://example.org/publicdomain/mark/1.0/"),
                        Other("collection", "gutenberg"), Other("access-restricted-item", true), Other("format", "Text PDF"),
                        Other("mediatype", "audio")
                    } } })
                };
            }
            if (uri.AbsoluteUri == $"https://archive.org/metadata/{id}")
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { metadata, files = new[] { file } }) };
            if (uri.AbsoluteUri == "https://archive.org/download/book_1901/Book%201901_djvu.txt")
                return new(HttpStatusCode.Found) { Headers = { Location = new Uri(location) } };
            Check.That(uri.AbsoluteUri == delivery, "only the selected Archive file may be downloaded");
            completed++;
            return new(HttpStatusCode.OK) { Content = new StringContent(text) };
        });
        var provider = new InternetArchiveCatalogue(new BookDownloads(wire));
        var page = await provider.SearchAsync(new("port Morgan", "adventure\" OR language:fr", "descending"), 2, default);
        Check.That(page.HasNext && page.Books is [{ Provider: "archive", Id: id, Title: "At Port", Author: "Morgan, Alice" }],
            "only English public-domain text items appear in supplementary results");
        metadata["licenseurl"] = "http://creativecommons.org/publicdomain/zero/1.0/";
        var (book, bytes) = await provider.DownloadAsync(id, default);
        Check.That(book.Id == id && Encoding.UTF8.GetString(bytes) == text && completed == 1,
            "the selected item's CC0 eligibility is verified before reading its text");
        Task Download() => provider.DownloadAsync(id, default);
        location = delivery.Replace(".org/", ".org.example.org/");
        await Check.ThrowsAsync<InvalidDataException>(Download, "an untrusted delivery redirection is rejected");
        location = delivery.Replace("book_1901", "other");
        await Check.ThrowsAsync<InvalidDataException>(Download, "delivery cannot redirect to a different book");
        location = delivery;
        file = file with { name = "../book_djvu.txt" };
        await Check.ThrowsAsync<InvalidDataException>(Download, "a metadata filename cannot direct the reader outside the item");
        file = file with { name = "Book 1901_djvu.txt", @private = true };
        await Check.ThrowsAsync<InvalidDataException>(Download, "an item cannot expose its private text derivatives");
        file = file with { @private = false };
        metadata["access-restricted-item"] = "true";
        await Check.ThrowsAsync<InvalidDataException>(Download, "a newly restricted item cannot be imported");
        metadata.Remove("access-restricted-item");
        metadata.Remove("licenseurl");
        await Check.ThrowsAsync<InvalidDataException>(Download, "a removed license prevents import");
        await Check.ThrowsAsync<InvalidDataException>(() => provider.DownloadAsync("../private", default),
            "user identifiers are checked before metadata lookup");
        Check.That(completed == 1, "ineligible archive selections never download text");
    }

    private sealed class Wire(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request.RequestUri!));
    }
}
