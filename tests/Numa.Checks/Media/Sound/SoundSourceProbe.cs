using Microsoft.Extensions.DependencyInjection;
using Numa.Web.Services;

namespace Numa.Checks;

// Explicit opt-in only. Uses the same public hosts, timeouts, redirects,
// license checks and cache as the reader. No database or API keys required.
internal static class SoundSourceProbe
{
    internal static async Task<int> RunAsync(bool commonsOnly)
    {
        var services = new ServiceCollection();
        var trace = new ProbeHandler();
        OpenSoundLibrary.RegisterClient(services).AddHttpMessageHandler(()=>trace);
        await using var container = services.BuildServiceProvider();
        var factory = container.GetRequiredService<IHttpClientFactory>();
        using var library = new OpenSoundLibrary(factory,freesound:!commonsOnly);
        LibraryCue[] cues=commonsOnly ? [new("door knocking","effect")] :
            [new("clock ticking","ambient"),new("door knocking","effect")];
        foreach (var cue in cues)
        {
            var ids = await library.FindAsync(cue,default);
            if (ids.Count>0 && library.Get(ids[0]) is { } hit)
            {
                Console.WriteLine($"PASS  Validated {hit.Audio.Length:N0} bytes of CC0 audio from {hit.Credit.SourcePage} " +
                    $"by {hit.Credit.Creator} ({hit.Credit.DurationMs} ms) as {OpenSoundLibrary.PreviewUrl(hit.Credit.Id)}");
                return 0;
            }
            if (!trace.SearchOk) break;
        }
        Console.WriteLine(!trace.SearchOk ? "No search succeeded. See the connection status above." :
            trace.PreviewAttempted ? "No downloaded preview passed validation." :
            "Search succeeded, but no eligible preview was returned.");
        return trace.SearchOk ? 2 : 1;
    }

    private sealed class ProbeHandler : DelegatingHandler
    {
        public bool SearchOk { get; private set; }
        public bool PreviewAttempted { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var host = request.RequestUri!.Host;
            var search = host is "api.openverse.org" or "commons.wikimedia.org";
            if (!search && request.Method==HttpMethod.Get) PreviewAttempted = true;
            try
            {
                var response = await base.SendAsync(request,token);
                Console.WriteLine($"{request.Method} {host}  HTTP {(int)response.StatusCode}");
                if (search) SearchOk |= response.IsSuccessStatusCode;
                return response;
            }
            catch (HttpRequestException ex)
            {
                Console.WriteLine($"{host}  {ex.HttpRequestError} ({ex.GetBaseException().Message})");
                throw;
            }
            catch (OperationCanceledException)
            {
                Console.WriteLine($"{host}  Request timed out or cancelled.");
                throw;
            }
        }
    }
}
