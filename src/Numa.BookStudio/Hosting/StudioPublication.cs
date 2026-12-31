using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static class StudioPublication
{
    internal static void ConfigureReaderKeys(WebApplicationBuilder builder, string? solution)
    {
        var readerRoot = solution is null ? Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "Numa.Web"))
            : Path.Combine(solution, "src", "Numa.Web");
        var protection = builder.ConfigureReaderTickets(Path.TrimEndingDirectorySeparator(readerRoot) + Path.DirectorySeparatorChar);
        // Use the isolated Studio profile only when no shared reader directory was selected.
        if (OperatingSystem.IsWindows() && builder.Environment.IsDevelopment() && solution != null &&
            string.IsNullOrWhiteSpace(builder.Configuration[ReaderTicketKeys.KeyDirectory]) &&
            builder.Configuration.GetValue<bool>("Numa:Studio:LocalProfile"))
        {
            protection.PersistKeysToFileSystem(Directory.CreateDirectory(Path.Combine(solution, "local", "studio-profile")))
                .ProtectKeysWithDpapi();
        }
    }

    internal static Task<bool> CanPublishAsync(ClaimsPrincipal user, IReadingStore store) =>
        StudioAccess.CanPublishAsync(user, store);

    internal static string ReceiptPath(IWebHostEnvironment host) =>
        Path.Combine(NumaLocalConnection.FindSolutionRoot(host.ContentRootPath) ??
            NumaDataPaths.Root(host.ContentRootPath), "local", "edition-review.json");
}
