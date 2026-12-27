using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

namespace Numa.Web.Services;

internal static class ReaderHosting
{
    private const string KeyDirectory = "Numa:Hosting:KeyRingPath";
    private const string ApplicationName = "Numa:ReaderCookieApplication";
    private const string Certificate = "Numa:Hosting:KeyCertificateThumbprint";

    internal static void ConfigureReaderHost(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        var production = builder.Environment.IsProduction();
        var home = builder.Environment.IsEnvironment(HomeReader.EnvironmentName);
        if (home)
        {
            // The home launcher runs from the standard reader build, with its asset manifest.
            builder.WebHost.UseStaticWebAssets();
            builder.Services.AddSingleton<HomeReader>();
        }
        if (production || home)
        {
            // Request URLs can contain media tickets and checkout references.
            builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
            builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);
        }

        var protection = builder.Services.AddDataProtection();
        if (!string.IsNullOrWhiteSpace(config[ApplicationName])) protection.SetApplicationName(config[ApplicationName]!);
        else if (home) protection.SetApplicationName("Numa.Home");
        if (!string.IsNullOrWhiteSpace(config[KeyDirectory]))
        {
            var folder = KeyFolder(config[KeyDirectory]!, builder.Environment.ContentRootPath);
            if (string.IsNullOrWhiteSpace(config[ApplicationName]))
                throw new InvalidOperationException("Set Numa:ReaderCookieApplication for the shared reader key ring.");
            var thumbprint = config[Certificate];
            if (production && string.IsNullOrWhiteSpace(thumbprint))
                throw new InvalidOperationException("Configure the certificate protecting the shared production key ring.");
            protection.PersistKeysToFileSystem(folder);
            if (!string.IsNullOrWhiteSpace(thumbprint)) protection.ProtectKeysWithCertificate(thumbprint);
        }
    }

    private static DirectoryInfo KeyFolder(string path, string contentRoot)
    {
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path))
            throw new InvalidOperationException("Set Numa:Hosting:KeyRingPath to an existing absolute directory.");
        var relative = Path.GetRelativePath(contentRoot, path);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("The shared reader key directory must be outside the application.");
        return new DirectoryInfo(path);
    }

    internal static ForwardedHeadersOptions? ProxyOptions(IConfiguration config)
    {
        var addresses = config.GetSection("Numa:Hosting:KnownProxies").Get<string[]>() ?? [];
        if (addresses.Length == 0) return null;
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1,
            RequireHeaderSymmetry = true
        };
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var address in addresses)
        {
            if (!IPAddress.TryParse(address, out var proxy) || proxy.Equals(IPAddress.Any) || proxy.Equals(IPAddress.IPv6Any))
                throw new InvalidOperationException("Each Numa:Hosting:KnownProxies entry must be an individual proxy IP address.");
            options.KnownProxies.Add(proxy);
        }
        return options;
    }

    internal static void UseReaderHost(this WebApplication app)
    {
        var home = app.Environment.IsEnvironment(HomeReader.EnvironmentName);
        if (!home && ProxyOptions(app.Configuration) is { } forwarding) app.UseForwardedHeaders(forwarding);
        if (!home && !app.Environment.IsProduction()) return;
        if (!home) app.UseHsts();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "same-origin";
            context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
            if (!context.Request.IsHttps && !IsProbe(context.Request.Path))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            await next(context);
        });
        if (home)
        {
            var reader = app.Services.GetRequiredService<HomeReader>();
            app.Use(reader.ServeAsync);
            // Static file endpoints short-circuit during routing. Always pair before reaching them.
            app.UseRouting();
        }
    }

    internal static bool IsProbe(PathString path) => path == "/health/live" || path == "/health/ready";

    internal static bool TryAllowedHosts(IConfiguration config, out string[] hosts)
    {
        hosts = (config["AllowedHosts"] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return hosts.Length > 0 && hosts.All(host => Uri.CheckHostName(host) != UriHostNameType.Unknown);
    }

    // Validate settings before connecting to the database or accepting traffic.
    internal static IReadOnlyList<string> Problems(IConfiguration config, IWebHostEnvironment environment, bool replicas, bool sales)
    {
        var findings = new List<string>();
        if (!environment.IsProduction()) findings.Add("Select the Production environment.");
        if (!TryAllowedHosts(config, out var hosts))
            findings.Add("Set AllowedHosts to the reader host names.");
        if (Enabled("ForwardedHeaders_Enabled"))
            findings.Add("Use Numa:Hosting:KnownProxies for the trusted proxy addresses and disable automatic header forwarding.");
        try { _ = ProxyOptions(config); }
        catch (InvalidOperationException) { findings.Add("Check the trusted proxy IP addresses."); }
        if (replicas || Enabled("Numa:Hosting:Replicated") || !string.IsNullOrWhiteSpace(config[KeyDirectory]) ||
            !string.IsNullOrWhiteSpace(config[Certificate]))
        {
            if (string.IsNullOrWhiteSpace(config[ApplicationName])) findings.Add("Set a common Numa:ReaderCookieApplication.");
            if (string.IsNullOrWhiteSpace(config[Certificate])) findings.Add("Set Numa:Hosting:KeyCertificateThumbprint.");
            try { _ = KeyFolder(config[KeyDirectory] ?? "", environment.ContentRootPath); }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException)
            { findings.Add("Set Numa:Hosting:KeyRingPath to an existing external directory shared across replicas."); }
        }
        findings.AddRange(PostgresReadingStore.ProductionConfigurationProblems(config["Numa:Database:ConnectionString"]));
        var checkout = Enabled("Numa:Stripe:Enabled");
        var packs = Enabled("Numa:Credits:AllowLivePayments");
        if (sales || checkout || packs)
        {
            if (!StripeMarketplace.LiveConfiguration(config))
                findings.Add("Configure enabled live Stripe checkout, an HTTPS origin and webhook signing secret.");
            else if (!hosts.Contains(new Uri(config["Numa:Stripe:PublicBaseUrl"]!).Host, StringComparer.OrdinalIgnoreCase))
                findings.Add("Include the Stripe return host in AllowedHosts.");
        }
        return findings;

        bool Enabled(string key)
        {
            if (config[key] is not { } raw) return false;
            if (bool.TryParse(raw, out var value)) return value;
            findings.Add($"Set {key} to true or false.");
            return false;
        }
    }
}
