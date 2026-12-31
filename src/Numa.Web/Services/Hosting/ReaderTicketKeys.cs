using Microsoft.AspNetCore.DataProtection;

namespace Numa.Web.Services;

// Both hosts must use the same application discriminator and key store to read a reader ticket.
internal static class ReaderTicketKeys
{
    internal const string KeyDirectory = "Numa:Hosting:KeyRingPath";
    internal const string ApplicationName = "Numa:ReaderCookieApplication";
    internal const string Certificate = "Numa:Hosting:KeyCertificateThumbprint";

    internal static IDataProtectionBuilder ConfigureReaderTickets(this WebApplicationBuilder builder, string? defaultName)
    {
        var config = builder.Configuration;
        var protection = builder.Services.AddDataProtection();
        if (!string.IsNullOrWhiteSpace(config[ApplicationName])) protection.SetApplicationName(config[ApplicationName]!);
        else if (defaultName is not null) protection.SetApplicationName(defaultName);
        if (!string.IsNullOrWhiteSpace(config[KeyDirectory]))
        {
            var folder = KeyFolder(config[KeyDirectory]!, builder.Environment.ContentRootPath);
            if (string.IsNullOrWhiteSpace(config[ApplicationName]))
                throw new InvalidOperationException("Set Numa:ReaderCookieApplication for the shared reader key ring.");
            var thumbprint = config[Certificate];
            if (builder.Environment.IsProduction() && string.IsNullOrWhiteSpace(thumbprint))
                throw new InvalidOperationException("Configure the certificate protecting the shared production key ring.");
            protection.PersistKeysToFileSystem(folder);
            if (!string.IsNullOrWhiteSpace(thumbprint)) protection.ProtectKeysWithCertificate(thumbprint);
        }
        return protection;
    }

    internal static DirectoryInfo KeyFolder(string path, string contentRoot)
    {
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path))
            throw new InvalidOperationException("Set Numa:Hosting:KeyRingPath to an existing absolute directory.");
        var relative = Path.GetRelativePath(contentRoot, path);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("The shared reader key directory must be outside the application.");
        return new DirectoryInfo(path);
    }
}
