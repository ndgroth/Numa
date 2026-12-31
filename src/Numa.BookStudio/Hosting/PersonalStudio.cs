using System.Security.Claims;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Set only by the reader after verifying the signed-in author and the project or catalogue grant.
public sealed record PersonalStudio(Guid? Id, string BookId, string Edition, bool LocalLifetime)
{
    public string RouteId => Id?.ToString("D") ?? BookId;
}

internal static class StudioAccess
{
    internal static async Task<bool> CanPublishAsync(ClaimsPrincipal user, IReadingStore store) =>
        store is IUploadAccess access && await ReaderSession.ActiveAccountIdAsync(user, store) is { } account &&
        await access.IsAdministratorAsync(account);
}
