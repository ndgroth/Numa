using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;

namespace Numa.Web.Services;

// Pairing admits a browser to the home reader. It never authenticates a reader account
// or grants access to another browser's library, media or saved progress.
internal sealed class HomeReader : IDisposable
{
    internal const string EnvironmentName = NumaLocalConnection.HomeEnvironmentName;
    private const string Cookie = "__Host-numa.device";
    private const string Landing = "/?tv=1";
    private static readonly TimeSpan DeviceLifetime = TimeSpan.FromDays(90);
    private readonly string[] hosts;
    private readonly string pairingFile;
    private readonly ITimeLimitedDataProtector tickets;
    private readonly SemaphoreSlim redeem = new(1, 1);
    private readonly FixedWindowRateLimiter attempts;

    public HomeReader(IConfiguration config, IDataProtectionProvider protection)
    {
        if (!ReaderHosting.TryAllowedHosts(config, out hosts) ||
            config.GetValue<bool>("ForwardedHeaders_Enabled") || ReaderHosting.ProxyOptions(config) is not null)
            throw new InvalidOperationException("Set exact home reader host names and connect directly without forwarded headers.");
        pairingFile = config["Numa:Home:PairingFile"] ?? "";
        if (!Path.IsPathFullyQualified(pairingFile))
            throw new InvalidOperationException("Set Numa:Home:PairingFile to a private absolute file path.");
        tickets = protection.CreateProtector("Numa.Home.Device.v1").ToTimeLimitedDataProtector();
        attempts = new(new() { PermitLimit = 8, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
    }

    private static bool IsPrivate(IPAddress? peer)
    {
        if (peer is null) return false;
        if (peer.IsIPv4MappedToIPv6) peer = peer.MapToIPv4();
        return IPAddress.IsLoopback(peer) ||
            peer.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];
    }

    // Let an existing IP bookmark reach the named TLS endpoint without
    // copying a reading, cookie or pairing token to a different origin.
    internal static string? TrustedTvAddress(IConfiguration config, string currentHost)
    {
        var endpoint = config.GetSection("Kestrel:Endpoints:Reader");
        if (!IPAddress.TryParse(currentHost, out var address) || !IsPrivate(address) ||
            !Uri.TryCreate(endpoint["Url"], UriKind.Absolute, out var listener) ||
            listener.Scheme != Uri.UriSchemeHttps || listener.Host != currentHost ||
            !ReaderHosting.TryAllowedHosts(config, out var hosts)) return null;

        foreach (var host in hosts)
            if (Uri.CheckHostName(host) == UriHostNameType.Dns &&
                !string.IsNullOrWhiteSpace(endpoint[$"Sni:{host}:Certificate:Path"]))
                return new UriBuilder(Uri.UriSchemeHttps, host, listener.Port, "/tv").Uri.AbsoluteUri;
        return null;
    }

    internal async Task ServeAsync(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        var response = context.Response;
        var peer = context.Connection.RemoteIpAddress;
        var probe = ReaderHosting.IsProbe(request.Path);
        if (peer is null || !IsPrivate(peer) || !hosts.Contains(request.Host.Host, StringComparer.OrdinalIgnoreCase) ||
            (probe && !IPAddress.IsLoopback(peer)))
        {
            response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        var get = HttpMethods.IsGet(request.Method);
        var origin = request.Headers.Origin;
        if ((origin.Count != 0 || (!get && !HttpMethods.IsHead(request.Method)) ||
             request.Headers.Upgrade.ToString().Equals("websocket", StringComparison.OrdinalIgnoreCase)) &&
            !string.Equals(origin, "https://" + request.Host, StringComparison.OrdinalIgnoreCase))
        {
            response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (probe || Paired(request))
        {
            if (!probe) SoundAssetEndpoints.AllowPairedPlayback(context);
            if (get && (request.Path == "/tv" || request.Path == "/pair")) response.Redirect(Landing);
            else await next(context);
            return;
        }

        response.Headers.CacheControl = "no-store";
        if (get && (request.Path == "/" || request.Path == "/tv" || request.Path == "/pair"))
            await HomePairingPage.ShowAsync(context);
        else if (HttpMethods.IsPost(request.Method) && request.Path == "/pair")
            await PairAsync(context);
        else if (get && request.GetTypedHeaders().Accept?.Any(value => value.MediaType == "text/html") == true)
            response.Redirect("/tv");
        else response.StatusCode = StatusCodes.Status401Unauthorized;
    }

    private bool Paired(HttpRequest request)
    {
        if (request.Cookies[Cookie] is not { Length: > 0 and < 1024 } ticket) return false;
        try { return tickets.Unprotect(ticket, out _) == request.Host.ToUriComponent(); }
        catch (CryptographicException) { return false; }
    }

    private async Task PairAsync(HttpContext context)
    {
        var request = context.Request;
        var response = context.Response;
        using var lease = attempts.AttemptAcquire();
        if (!lease.IsAcquired)
        {
            response.StatusCode = StatusCodes.Status429TooManyRequests;
            response.Headers.RetryAfter = "60";
            await HomePairingPage.ShowAsync(context, "Too many attempts. Try again in one minute.");
            return;
        }
        if (request.ContentLength is not (> 0 and <= 128) ||
            !string.Equals(request.ContentType, "application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        var form = await request.ReadFormAsync(context.RequestAborted);
        var code = form["code"].ToString();
        if (code.Length != 8 || !code.All(char.IsAsciiDigit) || !await RedeemAsync(code, context.RequestAborted))
        {
            response.StatusCode = StatusCodes.Status401Unauthorized;
            await HomePairingPage.ShowAsync(context, "Check the code or generate a new one on your computer.");
            return;
        }
        response.Cookies.Append(Cookie, tickets.Protect(request.Host.ToUriComponent(), DeviceLifetime), new CookieOptions
        {
            HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, IsEssential = true,
            MaxAge = DeviceLifetime, Path = "/"
        });
        response.Redirect(Landing);
    }

    private async Task<bool> RedeemAsync(string code, CancellationToken token)
    {
        // The launcher can supply a fresh code without interrupting already-paired readers.
        await redeem.WaitAsync(token);
        try
        {
            var file = new FileInfo(pairingFile);
            if (!file.Exists || file.Length is < 8 or > 16 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            var age = DateTime.UtcNow - file.LastWriteTimeUtc;
            if (age < TimeSpan.Zero || age >= TimeSpan.FromMinutes(90)) return false;
            var expected = (await File.ReadAllTextAsync(pairingFile, token)).Trim();
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code), Encoding.UTF8.GetBytes(expected))) return false;
            file.Delete();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
        finally { redeem.Release(); }
    }

    public void Dispose()
    {
        attempts.Dispose();
        redeem.Dispose();
    }
}
