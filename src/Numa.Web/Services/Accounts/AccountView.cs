using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;

namespace Numa.Web.Services;

public sealed record AccountSummary(string Name, string Email, string Country, DateTimeOffset Created,
    IReadOnlyList<BookCard> AvailableBooks, IReadOnlyList<BookPurchase> Purchases, bool TestPurchases);

public sealed class AccountView(AuthenticationStateProvider identity, PostgresReadingStore store, ReaderLibrary library, IJSRuntime js)
{
    public event Action<string>? CountryChanged;

    private async Task<ReaderAccount?> CurrentAccountAsync(ClaimsPrincipal user)
    {
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var account = id is null ? null : await store.AccountAsync(id);
        return account?.PasswordVersion == ReaderSession.PasswordVersion(user) ? account : null;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at each operation boundary; no authentication state is cached.")]
    public async Task<string?> CountryAsync()
    {
        var user = (await identity.GetAuthenticationStateAsync()).User;
        if (!user.HasClaim("numa.account", "true"))
        {
            try { return await js.InvokeAsync<string?>("localStorage.getItem", "numa.country"); }
            catch (JSDisconnectedException) { return null; }
        }
        return (await CurrentAccountAsync(user))?.Country;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at each operation boundary; no authentication state is cached.")]
    public async Task<bool> SetCountryAsync(string country)
    {
        var user = (await identity.GetAuthenticationStateAsync()).User;
        var signedIn = user.HasClaim("numa.account", "true");
        if ((signedIn || country.Length > 0) && !ReaderCountries.All.Any(c => c.Code == country))
            throw new ArgumentException("Choose a country.");
        if (signedIn)
        {
            var id = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Account is unavailable.");
            await store.UpdateAccountCountryAsync(id, country, ReaderSession.PasswordVersion(user));
        }
        else
        {
            try { await js.InvokeVoidAsync("localStorage.setItem", "numa.country", country); }
            catch (JSDisconnectedException ex) { throw new OperationCanceledException("The reader disconnected before saving the country.", ex); }
        }
        CountryChanged?.Invoke(country);
        return signedIn;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Read the current principal at the operation boundary; no authentication state is cached.")]
    public async Task<AccountSummary?> GetAsync()
    {
        var user = (await identity.GetAuthenticationStateAsync()).User;
        if (!user.HasClaim("numa.account", "true")) return null;
        var account = await CurrentAccountAsync(user);
        return account is null ? null : new(account.Name, account.Email, account.Country, account.Created,
            await library.BooksForReaderAsync(), await store.PurchasesAsync(account.Id), store.SupportsTestPayments);
    }
}
