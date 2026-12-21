using System.Globalization;

namespace Numa.Web.Services;

public sealed record BookSale(int AmountCents, string Currency, string? AuthorAccount)
{
    public int NumaCents => AuthorAccount is null ? AmountCents : (int)((AmountCents * 30L + 50) / 100);
    public int AuthorCents => AmountCents - NumaCents;

    public static bool TryUploadPrice(string input, out int cents)
    {
        cents = 0;
        if (string.IsNullOrWhiteSpace(input)) return true;
        if (!decimal.TryParse(input, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var euros) ||
            euros > 999999.99m || (euros != 0 && euros < 0.50m) || euros * 100 != decimal.Truncate(euros * 100))
            return false;
        cents = (int)(euros * 100);
        return true;
    }
}

public sealed record CheckoutOrder(Guid Id, string? Buyer, string BookId, string Title, int AmountCents, string Currency,
    int NumaCents, string? AuthorAccount, string? SessionId, string Status, DateTimeOffset Created, bool AiCreditPack = false);
