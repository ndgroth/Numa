namespace Numa.Web.Services;

public sealed record ReaderAccount(string Id, string Name, string Email, string Country, DateTimeOffset Created, string PasswordHash, int FailedAttempts, DateTimeOffset? LockedUntil)
{
    public string Theme { get; init; } = ReaderThemes.Default;
}

public sealed record SampleBookPrice(string BookId, string Title, int PriceCents, string Currency);
public sealed record BookPurchase(string BookId, string Title, int PriceCents, string Currency, DateTimeOffset PurchasedAt);
