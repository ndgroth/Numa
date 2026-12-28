using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;

namespace Numa.Web.Services;

// Picking one of the device's protected grants starts the usual reader session.
internal sealed class DeviceProfiles(IDataProtectionProvider protection, TimeProvider clock)
{
    internal const string Setting = "Numa:DeviceProfiles";
    private const int Limit = 5;
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);
    internal sealed record Entry(string Id, string Name, DateTimeOffset Until, int PasswordVersion = 0);
    internal sealed record State(string? Guest, Entry[] Profiles, Guid Version);

    internal static bool IsEntry(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) && (request.Path == "/profiles" ||
            request.Path == "/" && request.Query["open"] != "1" &&
            request.GetTypedHeaders().Accept?.Any(a => a.MediaType == "text/html") == true);

    internal static string Target(HttpRequest request) =>
        request.Query["tv"] == "1" || request.Query["next"] == "tv" ? "tv" :
        request.Query["next"] == "library" ? "library" :
        request.Query["next"] == "uploads" || request.Path == "/uploads" ? "uploads" : "home";

    private static string Cookie(HttpContext context) => context.Request.IsHttps
        ? "__Host-numa.profiles" : "numa.profiles";

    private ITimeLimitedDataProtector Protector(HttpContext context) =>
        protection.CreateProtector("Numa.DeviceProfiles.v1", context.Request.Host.ToUriComponent()).ToTimeLimitedDataProtector();

    internal State Read(HttpContext context)
    {
        State? state = null;
        if (context.Request.Cookies[Cookie(context)] is { Length: > 0 and < 4096 } value)
        {
            try { state = JsonSerializer.Deserialize<State>(Protector(context).Unprotect(value, out _)); }
            catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException) { }
        }
        var guest = context.User.HasClaim("numa.account", "true") ? state?.Guest :
            context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? state?.Guest;
        return new(guest, state?.Profiles ?? [], state?.Version ?? Guid.Empty);
    }

    private void Save(HttpContext context, string? guest, IEnumerable<Entry> profiles)
    {
        var state = new State(guest, profiles.Where(Current).Take(Limit).ToArray(), Guid.NewGuid());
        context.Response.Cookies.Append(Cookie(context),
            Protector(context).Protect(JsonSerializer.Serialize(state), Lifetime), new CookieOptions
            {
                HttpOnly = true, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Lax,
                MaxAge = Lifetime, Path = "/", IsEssential = true
            });
    }

    internal void Remember(HttpContext context, string id, string name, bool registered, int passwordVersion = 0)
    {
        var state = Read(context);
        var label = string.Concat(name.EnumerateRunes().Take(32));
        Save(context, registered ? null : state.Guest,
            state.Profiles.Where(p => p.Id != id).Prepend(new Entry(id, label, clock.GetUtcNow() + Lifetime, passwordVersion)));
    }

    internal void Forget(HttpContext context, string id)
    {
        var state = Read(context);
        Save(context, state.Guest, state.Profiles.Where(p => p.Id != id));
    }

    internal bool Current(Entry entry) => entry.Until > clock.GetUtcNow();

    internal static Task SetGuestAsync(HttpContext context, string? guest = null)
    {
        var claim = new Claim(ClaimTypes.NameIdentifier, guest ?? Guid.NewGuid().ToString("N"));
        var user = new ClaimsPrincipal(new ClaimsIdentity([claim], ReaderSetup.Scheme));
        context.User = user;
        return context.SignInAsync(ReaderSetup.Scheme, user, new AuthenticationProperties { IsPersistent = true });
    }
}
