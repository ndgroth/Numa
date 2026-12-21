using System.Net;
using System.Net.Http.Json;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SoundDiscoveryDataChecks
{
    internal static async Task RunAsync()
    {
        Check.That(LibraryCue.Parse("Telephone-ringing","effect")?.Query == "phone ringing" &&
            LibraryCue.Parse("clock ticks","ambient")?.Query == "clock ticking" &&
            LibraryCue.Parse("wooden hinge creaking","effect") is not null &&
            LibraryCue.Parse("wooden hinge","effect") is null &&
            LibraryCue.Parse("phone creaking","effect") is null,
            "An exact pair does not make its individual words eligible for arbitrary searches.");

        using var wire = new DiscoveryWire();
        using var disabled = new OpenSoundLibrary(wire,enabled:false);
        using var library = new OpenSoundLibrary(wire,commons:false);
        Check.That((await disabled.FindAsync(new("door knock","effect"),default)).Count == 0 &&
            (await library.FindAsync(new("Adela tapping","effect"),default)).Count == 0 &&
            (await library.FindAsync(new("switch click\n","effect"),default)).Count == 0 &&
            (await library.FindAsync(new("switch click","other"),default)).Count == 0 &&
            wire.Queries.Count == 0, "Disabled discovery and unapproved phrases never reach a provider.");

        var switches = await library.FindAsync(new("switch click","effect"),default);
        Check.That(switches.SequenceEqual([42L]) && wire.Queries.SequenceEqual(["switch clicking","switch click"]),
            "The 1,400 ms upper bound applies to each variant, including repaired terms.");
        var walking = await library.FindAsync(new("hurried footsteps on carpet","effect"),default);
        Check.That(walking.SequenceEqual([45L]) &&
            wire.Queries.Skip(2).SequenceEqual(["hurried carpet footsteps","fast footsteps carpet","walking on carpet"]) &&
            wire.Downloads == 2, "A repair keeps the original surface and pace exclusions.");
    }

    private sealed class DiscoveryWire : HttpMessageHandler, IHttpClientFactory
    {
        internal List<string> Queries { get; } = [];
        internal int Downloads { get; private set; }
        public HttpClient CreateClient(string name) => new(this,false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "cdn.freesound.org")
            {
                Downloads++;
                var audio = new StreamContent(SoundPlayback.OpenBundled("doorknock-1.mp3")!);
                audio.Headers.ContentType = new("audio/mpeg");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = audio });
            }

            var query = Uri.UnescapeDataString(uri.Query.Split('=').Last());
            Queries.Add(query);
            object[] results = query switch
            {
                "switch clicking" => [Hit(41,"switch click",1401)],
                "switch click" => [Hit(42,"switch click",1400)],
                "hurried carpet footsteps" => [Hit(43,"slow carpet footsteps",2000)],
                "fast footsteps carpet" => [Hit(44,"walking from wood to carpet",2000)],
                "walking on carpet" => [Hit(45,"walking on carpet",2000)],
                _ => []
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { results }) });
        }

        private static object Hit(int id,string title,int duration) => new
        {
            title, creator = "field", source = "freesound", provider = "freesound",
            license = "cc0", license_version = "1.0", license_url = "https://creativecommons.org/publicdomain/zero/1.0/",
            duration, filetype = "wav", filesize = 920000, mature = false,
            url = $"https://cdn.freesound.org/previews/0/{id}_9-hq.mp3",
            foreign_landing_url = $"https://freesound.org/people/field/sounds/{id}/"
        };
    }
}
