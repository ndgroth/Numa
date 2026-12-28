using System.Globalization;
using System.Security.Claims;

namespace Numa.Web.Services;

public sealed record ReaderAccount(string Id, string Name, string Email, string Country, DateTimeOffset Created,
    string PasswordHash, int FailedAttempts, DateTimeOffset? LockedUntil, int PasswordVersion = 0);

public static class ReaderSession
{
    private const string VersionClaim = "numa.password_version";

    public static Claim PasswordVersionClaim(int version) =>
        new(VersionClaim, version.ToString(CultureInfo.InvariantCulture));

    public static int PasswordVersion(ClaimsPrincipal user)
    {
        // Sessions issued before password resets were introduced belong to version zero.
        if (user.FindFirstValue(VersionClaim) is not { } value) return 0;
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : -1;
    }

    // An open Blazor circuit can keep its principal after the browser cookie expires.
    public static async Task<string?> ActiveAccountIdAsync(ClaimsPrincipal user, IReadingStore store,
        CancellationToken cancellationToken = default)
    {
        if (!user.HasClaim("numa.account", "true") || user.FindFirstValue(ClaimTypes.NameIdentifier) is not { } id)
            return null;
        return await store.IsAccountActiveAsync(id, PasswordVersion(user), cancellationToken) ? id : null;
    }
}

public sealed record SampleBookPrice(string BookId, string Title, int PriceCents, string Currency);
public sealed record BookPurchase(string BookId, string Title, int PriceCents, string Currency, DateTimeOffset PurchasedAt);
