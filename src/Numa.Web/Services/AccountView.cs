using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace Numa.Web.Services;

public sealed record AccountSummary(string Name, string Email, string Country, DateTimeOffset Created,
    IReadOnlyList<BookCard> AvailableBooks, IReadOnlyList<BookPurchase> Purchases, bool TestPurchases);

public sealed class AccountView(AuthenticationStateProvider identity, PostgresReadingStore store, ReaderLibrary library)
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at each operation boundary; no authentication state is cached.")]
    public async Task<string?> CountryAsync()
    {
        var user = (await identity.GetAuthenticationStateAsync()).User;
        if (!user.HasClaim("numa.account", "true")) return null;
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        return id is null ? null : (await store.AccountAsync(id))?.Country;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at each operation boundary; no authentication state is cached.")]
    public async Task<bool> SetCountryAsync(string country)
    {
        var user = (await identity.GetAuthenticationStateAsync()).User;
        if (!user.HasClaim("numa.account", "true")) return false;
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Account is unavailable.");
        if (!ReaderCountries.All.Any(c => c.Code == country)) throw new ArgumentException("Choose a country.");
        await store.UpdateAccountCountryAsync(id, country);
        return true;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at each operation boundary; no authentication state is cached.")]
    public async Task<bool> SetThemeAsync(string theme, CancellationToken cancellationToken = default)
    {
        var user = (await identity.GetAuthenticationStateAsync()).User;
        if (!user.HasClaim("numa.account", "true")) return false;
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Account is unavailable.");
        await store.UpdateAccountThemeAsync(id, theme, cancellationToken);
        return true;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at the operation boundary; no authentication state is cached.")]
    public async Task<AccountSummary?> GetAsync()
    {
        var user = (await identity.GetAuthenticationStateAsync()).User;
        if (!user.HasClaim("numa.account", "true")) return null;
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var account = id is null ? null : await store.AccountAsync(id);
        return account is null ? null : new(account.Name, account.Email, account.Country, account.Created,
            await library.BooksForReaderAsync(), await store.PurchasesAsync(account.Id), store.SupportsTestPayments);
    }
}
