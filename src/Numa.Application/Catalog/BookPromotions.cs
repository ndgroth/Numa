using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

// Only registered readers can redeem a publisher's configured code. The
// catalogue exposes availability, never the configured value.
public sealed class BookPromotions(IConfiguration configuration)
{
    private string? CodeFor(PublishedBook? book)
    {
        if (book is not { UploadStatus: null, Metadata.RequiresPurchase: true }) return null;
        var code = configuration[$"Numa:Promotions:{book.Book.Id}"]?.Trim();
        return code is { Length: > 0 and <= 64 } ? code : null;
    }

    internal bool Available(PublishedBook? book) => CodeFor(book) != null;

    internal bool Matches(PublishedBook book, string input) =>
        input is { Length: > 0 and <= 64 } && CodeFor(book) is { } code &&
        string.Equals(input.Trim(), code, StringComparison.OrdinalIgnoreCase);
}
