using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class HomeReaderChecks
{
    private static void CheckProfiles()
    {
        var protection = new EphemeralDataProtectionProvider();
        var saved = new DeviceProfiles(protection, TimeProvider.System);
        static DefaultHttpContext Client(string? cookie = null, string host = "tv.example.com")
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Host = new HostString(host, 5443);
            ctx.Request.Scheme = "https";
            if (cookie != null) ctx.Request.Headers.Cookie = cookie;
            return ctx;
        }
        static string Grant(HttpContext ctx) => ctx.Response.Headers.SetCookie.ToString().Split(';')[0];

        var legacy = protection.CreateProtector("Numa.DeviceProfiles.v1", "tv.example.com:5443").ToTimeLimitedDataProtector()
            .Protect(JsonSerializer.Serialize(new
            {
                Guest = (string?)null,
                Profiles = new[] { new { Id = "legacy", Name = "Existing reader", Until = DateTimeOffset.UtcNow.AddDays(1) } },
                Version = Guid.NewGuid()
            }), TimeSpan.FromDays(1));
        Check.That(saved.Read(Client("__Host-numa.profiles=" + legacy)).Profiles is [{ Id: "legacy", PasswordVersion: 0 }],
            "a protected profile saved before password resets belongs to the initial password version");

        var first = Client();
        saved.Remember(first, "one", "Test reader", true);
        var header = first.Response.Headers.SetCookie.ToString();
        var cookie = Grant(first);
        Check.That(header.Contains("__Host-numa.profiles=") && header.Contains("httponly", StringComparison.OrdinalIgnoreCase) &&
            header.Contains("secure", StringComparison.OrdinalIgnoreCase) && !header.Contains("Test reader") &&
            saved.Read(Client(cookie)).Profiles is [{ Id:"one" }] &&
            saved.Read(Client(cookie, "other.example.com")).Profiles.Length == 0 &&
            saved.Read(Client(cookie[..^8]+"broken")).Profiles.Length == 0,
            "saved profiles are protected and scoped to the paired address");
        var second = Client(cookie);
        var before = saved.Read(second);
        saved.Remember(second, "two", "Second reader", true, passwordVersion: 2);
        var both = Client(Grant(second));
        Check.That(saved.Read(both).Profiles.Length == 2 && before.Version != saved.Read(both).Version,
            "adding a profile invalidates an older selection form");
        saved.Forget(both, "one");
        Check.That(saved.Read(Client(Grant(both))).Profiles is [{ Id:"two", PasswordVersion: 2 }],
            "forgetting one local profile preserves the other profile's password version");
    }

    internal static async Task RunAsync()
    {
        CheckProfiles();
        const string host = "192.168.10.2";
        const string origin = "https://" + host + ":5443";
        const string code = "01234567";
        var path = Path.GetTempFileName();
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Home" });
            builder.Logging.ClearProviders();
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection();
            const string trusted = "tv.example.com";
            const string shortcut = "https://tv.example.com:5443/tv";
            builder.Configuration["AllowedHosts"] = host + ";127.0.0.1;" + trusted;
            builder.Configuration["Kestrel:Endpoints:Reader:Url"] = origin;
            Check.That(HomeReader.TrustedTvAddress(builder.Configuration, host) is null,
                "an allowed name without a configured certificate is not a trusted TV link");
            builder.Configuration[$"Kestrel:Endpoints:Reader:Sni:{trusted}:Certificate:Path"] = "fixture.pfx";
            Check.That(HomeReader.TrustedTvAddress(builder.Configuration, host) == shortcut &&
                HomeReader.TrustedTvAddress(builder.Configuration, trusted) is null &&
                HomeReader.TrustedTvAddress(builder.Configuration, "127.0.0.1") is null,
                "only the bound private IP has a shortcut to the approved HTTPS endpoint");
            builder.Configuration["Numa:Home:PairingFile"] = path;
            builder.ConfigureReaderHost();
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            await using var app = builder.Build();
            app.UseReaderHost();
            app.MapGet("/app.css", () => "protected").ShortCircuit();
            app.Run(ctx => { ctx.Response.StatusCode = 204; return Task.CompletedTask; });
            var pipeline = ((IApplicationBuilder)app).Build();

            async Task<(int Status, string Cookie, string Location, string Body)> Request(string url,
                string? pin = null, string? cookie = null, string address = "192.168.10.3", string server = host,
                string? from = null, string scheme = "https")
            {
                await using var scope = app.Services.CreateAsyncScope();
                var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
                context.Connection.RemoteIpAddress = IPAddress.Parse(address);
                var request = context.Request;
                request.Host = new HostString(server, 5443);
                request.Scheme = scheme;
                request.Path = url;
                request.Method = pin == null ? "GET" : "POST";
                if (url == "/_blazor") request.Headers.Upgrade = "websocket";
                if (from != null) request.Headers.Origin = from;
                if (cookie != null) request.Headers.Cookie = cookie;
                using var input = new MemoryStream(Encoding.ASCII.GetBytes("code=" + pin));
                if (pin != null)
                {
                    request.Body = input;
                    request.ContentLength = input.Length;
                    request.ContentType = "application/x-www-form-urlencoded";
                }
                using var output = new MemoryStream();
                var response = context.Response;
                response.Body = output;
                await pipeline(context);
                return (response.StatusCode, response.Headers.SetCookie.ToString(), response.Headers.Location.ToString(),
                    Encoding.UTF8.GetString(output.ToArray()));
            }

            await File.WriteAllTextAsync(path, code);
            var landing = await Request("/tv");
            var named = await Request("/tv", server: trusted);
            Check.That(landing.Body.Contains($"href=\"{shortcut}\"") && named.Status == 200 &&
                !named.Body.Contains(shortcut) && named.Body.Contains("Connect this TV") && File.Exists(path),
                "opening the trusted address does not redirect back to the IP or claim the pairing code");
            Check.That(landing.Status == 200 && landing.Cookie == "" && landing.Body.Contains("inputmode=\"numeric\"") &&
                !landing.Body.Contains(code) && (await Request("/app.css")).Status == 401 &&
                (await Request("/_numa/session")).Status == 401 && (await Request("/_blazor", from: origin)).Status == 401,
                "pairing protects pages, short-circuit assets, sessions and interactive circuits without disclosing the code");
            Check.That((await Request("/tv", address: "203.0.113.1")).Status == 403 &&
                (await Request("/tv", address: "172.32.0.1")).Status == 403 &&
                (await Request("/tv", server: "other.example")).Status == 403 &&
                (await Request("/tv", scheme: "http")).Status == 400 &&
                (await Request("/health/ready")).Status == 403 &&
                (await Request("/health/ready", address: "127.0.0.1", server: "127.0.0.1", scheme: "http")).Status == 204,
                "the home reader requires local peers, exact hosts and HTTPS except for loopback probes");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-91));
            Check.That((await Request("/pair", code, from: origin)).Status == 401, "a stale code cannot pair a TV");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            Check.That((await Request("/pair", code)).Status == 403 &&
                (await Request("/pair", code, from: "https://other.example")).Status == 403 &&
                (await Request("/pair", "00000000", from: origin)).Status == 401, "pairing requires both the code and same origin");
            var replies = await Task.WhenAll(Request("/pair", code, from: origin), Request("/pair", code, from: origin));
            var success = replies.Single(response => response.Status == 302);
            Check.That(success.Location == "/?tv=1" && replies.Count(r => r.Status == 401) == 1 && !File.Exists(path) &&
                new[] { "__Host-numa.device=", "secure", "httponly", "samesite=strict", "max-age=" }.All(
                    value => success.Cookie.Contains(value, StringComparison.OrdinalIgnoreCase)),
                "only one device can claim the durable pairing cookie and the launcher code is consumed");
            var cookie = success.Cookie.Split(';')[0];
            Check.That((await Request("/tv", cookie: cookie)).Location == "/?tv=1" &&
                (await Request("/bookshelf", cookie: cookie, address: "::ffff:10.1.1.2")).Status == 204 &&
                (await Request("/_blazor", cookie: cookie, from: origin)).Status == 204 &&
                (await Request("/_blazor", cookie: cookie, from: "https://other.example")).Status == 403 &&
                (await Request("/bookshelf", cookie: cookie, server: "127.0.0.1")).Status == 401 &&
                (await Request("/bookshelf", cookie: "__Host-numa.device=invalid")).Status == 401,
                "paired devices retain access only on the correct host and with same-origin WebSockets");
            for (var i = 0; i < 4; i++) await Request("/pair", code, from: origin);
            Check.That((await Request("/pair", code, from: origin)).Status == 429,
                "a bounded number of pairing attempts is accepted per minute");
        }
        finally { File.Delete(path); }
        Console.WriteLine("Passed home reader pairing, access boundaries, WebSocket origin and rate limiting.");
    }
}
