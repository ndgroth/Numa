using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.Configuration;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PublishedReaderChecks
{
    internal static async Task RunAsync()
    {
        var root = NumaLocalConnection.SolutionRoot(Environment.CurrentDirectory);
        var directory = Path.Combine(root, "src", "Numa.Web", "bin", "Release", "net11.0", "publish");
        if (!File.Exists(Path.Combine(directory, "Numa.Web.dll")))
            throw new FileNotFoundException("Publish Numa.Web in Release before checking the reader package.");
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        // Kestrel chooses an unused loopback port. Never inherit live service
        // configuration or send requests to an operator's running instance.
        foreach (var key in info.Environment.Keys.ToArray())
            if (new[] { "Numa", "ASPNETCORE_", "Kestrel", "AllowedHosts", "Logging__" }
                .Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                info.Environment.Remove(key);
        info.Environment["DOTNET_ENVIRONMENT"] = "Staging";
        info.Environment["Numa__Database__ConnectionString"] = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(), root);
        info.Environment["Numa__Uploads__WorkerEnabled"] = "false";
        info.Environment["Numa__Stripe__Enabled"] = "false";
        info.Environment["Numa__FeedbackMail__Host"] = "";
        info.Environment["Numa__Ai__Enabled"] = "false";
        info.Environment["Logging__LogLevel__Microsoft.Hosting.Lifetime"] = "Information";
        info.ArgumentList.Add("Numa.Web.dll");
        info.ArgumentList.Add("--urls");
        info.ArgumentList.Add("http://127.0.0.1:0");

        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = limit.Token;
        using var host = Process.Start(info) ?? throw new InvalidOperationException("The published reader did not start.");
        var errors = host.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false };
            using var client = new HttpClient(handler) { BaseAddress = await AddressAsync(host, token), Timeout = TimeSpan.FromSeconds(15) };
            var output = host.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
            while (true)
            {
                using var live = await client.GetAsync("/health/live", token);
                Check.That(live.StatusCode == HttpStatusCode.OK, "the published reader is live");
                using var probe = await client.GetAsync("/health/ready", token);
                Check.That(probe.Headers.CacheControl?.NoStore == true && (await probe.Content.ReadAsByteArrayAsync(token)).Length == 0,
                    "readiness is an empty uncached response");
                if (probe.StatusCode == HttpStatusCode.OK) break;
                Check.That(probe.StatusCode == HttpStatusCode.ServiceUnavailable, "starting reader signals unavailable");
                await Task.Delay(150, token);
            }
            using var session = await client.GetAsync("/_numa/session", token);
            Check.That(session.StatusCode == HttpStatusCode.OK && session.Headers.GetValues("Set-Cookie").Any(cookie =>
                cookie.StartsWith("numa.reader=", StringComparison.Ordinal) && cookie.Contains("; secure", StringComparison.OrdinalIgnoreCase) &&
                cookie.Contains("; httponly", StringComparison.OrdinalIgnoreCase)), "the reader issues a protected session");
            string[] pages = ["/bookshelf", "/catalogue", "/account/sign-in", "/credits", "/uploads", "/health/ready"];
            await Parallel.ForEachAsync(Enumerable.Range(0, 120), new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 12 },
                async (index, ct) =>
                {
                    var page = pages[index % pages.Length];
                    using var response = await client.GetAsync(page, ct);
                    Check.That(response.StatusCode == HttpStatusCode.OK &&
                        (page == "/health/ready" || response.Content.Headers.ContentType?.MediaType == "text/html"),
                        $"published page {page} loads during parallel requests");
                });
            using var hook = await client.PostAsync("/payments/stripe-webhook", null, token);
            Check.That(hook.StatusCode == HttpStatusCode.NotFound, "payment webhooks are disabled");
            for (var i = 0; i <= 30; i++)
            {
                using var disabled = await client.PostAsync("/payments/checkout", null, token);
                Check.That(i == 30 ? disabled.StatusCode == HttpStatusCode.TooManyRequests :
                    disabled.StatusCode == HttpStatusCode.Found && disabled.Headers.Location?.OriginalString == "/catalogue?payment=unavailable",
                    "disabled checkout stays local and excess requests are throttled");
            }
            Check.That(!output.IsFaulted && !errors.IsFaulted && !host.HasExited, "published host is still running");
            Console.WriteLine("Passed published reader startup, secure session, 120 parallel HTTP requests, disabled payments and throttling.");
        }
        finally
        {
            if (!host.HasExited) host.Kill();
            await host.WaitForExitAsync();
        }
    }

    private static async Task<Uri> AddressAsync(Process host, CancellationToken token)
    {
        const string prefix = "Now listening on: ";
        while (await host.StandardOutput.ReadLineAsync(token) is { } line)
        {
            var text = line.Trim();
            if (text.StartsWith(prefix, StringComparison.Ordinal) && Uri.TryCreate(text[prefix.Length..], UriKind.Absolute, out var address) &&
                address.Scheme == "http" && address.Host == "127.0.0.1" && address.Port > 0) return address;
        }
        throw new InvalidOperationException("The published reader did not bind its loopback endpoint.");
    }
}
