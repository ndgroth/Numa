using Numa.BookStudio;

namespace Numa.Web.Services;

internal sealed class BookDownloads(IHttpClientFactory clients)
{
    internal const int MetadataLimit = 1024 * 1024;
    internal const int TextLimit = StudioWorkspace.MaximumPublicTextBytes;

    // A short gateway outage should not discard a search. Both attempts share one
    // deadline. Never retry a book download, provider call or rate-limited request.
    internal Task<byte[]> MetadataAsync(string uri, CancellationToken token) =>
        FetchAsync(uri, MetadataLimit, TimeSpan.FromSeconds(15), token, retryMetadata: true);

    internal async Task<byte[]> FetchAsync(string uri, int maximum, TimeSpan limit, CancellationToken token,
        Func<Uri, bool>? allowRedirect = null, bool retryMetadata = false)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(limit);
        using var client = clients.CreateClient(nameof(BookDownloads));
        var address = new Uri(uri);
        for (var hop = 0; ; hop++)
        {
            using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (retryMetadata && (int)response.StatusCode is 502 or 503 or 504 &&
                !response.Headers.Contains("Retry-After"))
            {
                retryMetadata = false;
                response.Dispose();
                await Task.Delay(TimeSpan.FromMilliseconds(500), timeout.Token);
                continue;
            }
            if (allowRedirect is not null && hop < 3 && (int)response.StatusCode is 301 or 302 or 303 or 307 or 308 &&
                response.Headers.Location is { } location)
            {
                var next = new Uri(address, location);
                if (next.Scheme != Uri.UriSchemeHttps || !next.IsDefaultPort || next.UserInfo.Length != 0 || !allowRedirect(next))
                    throw new InvalidDataException("Unexpected download location.");
                address = next;
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > maximum)
                throw new InvalidDataException("The selected file is too large.");
            await response.Content.LoadIntoBufferAsync(maximum, timeout.Token);
            return await response.Content.ReadAsByteArrayAsync(timeout.Token);
        }
    }
}
