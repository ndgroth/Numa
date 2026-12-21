using System.Security.Claims;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static class StudioPublication
{
    internal static async Task<bool> CanPublishAsync(ClaimsPrincipal user, PostgresReadingStore store) =>
        user.HasClaim("numa.account", "true") && user.FindFirstValue(ClaimTypes.NameIdentifier) is { } account &&
        await store.IsAdministratorAsync(account);

    internal static string ReceiptPath(IWebHostEnvironment host) =>
        Path.Combine(NumaLocalConnection.FindSolutionRoot(host.ContentRootPath) ??
            NumaDataPaths.Root(host.ContentRootPath), "local", "edition-review.json");
}
