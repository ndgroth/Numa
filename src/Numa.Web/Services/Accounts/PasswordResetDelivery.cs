using System.Security.Cryptography;
using System.Text;
using MimeKit;

namespace Numa.Web.Services;

internal sealed class PasswordResetDelivery
{
    private readonly MailRelay? relay;
    private readonly string? folder;

    public PasswordResetDelivery(IConfiguration configuration, IWebHostEnvironment environment, PostgresReadingStore store)
    {
        var settings = configuration.GetSection("Numa:FeedbackMail");
        relay = MailRelay.Read(settings);
        if (store.SupportsLocalRecovery && string.IsNullOrWhiteSpace(settings["Host"]) &&
            (environment.IsDevelopment() || environment.IsEnvironment(HomeReader.EnvironmentName)) &&
            NumaLocalConnection.FindSolutionRoot(environment.ContentRootPath) is { } root)
            folder = Path.Combine(root, "local", "credentials");
    }

    internal bool Local => folder is not null;
    internal bool Available => Local || relay is not null;

    internal static string FileName(string login)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(login.Trim().ToLowerInvariant()));
        return $"numa-reset-{Convert.ToHexStringLower(digest.AsSpan(0, 6))}.txt";
    }

    private static MailboxAddress? Recipient(string login) =>
        login.Length is >= 3 and <= 254 && login.Contains('@') && !login.Any(char.IsControl) &&
        MailboxAddress.TryParse(login, out var address) && !string.IsNullOrEmpty(address.Domain) &&
        address.Address.Equals(login, StringComparison.OrdinalIgnoreCase) ? address : null;

    internal static bool CanEmail(string login) => Recipient(login) is not null;

    internal Task SendAsync(string login, string code, CancellationToken token)
    {
        var body = $"Numa password reset code: {code}\n\n" +
            "Enter this code in Numa within 15 minutes. Keep it private. If you did not request a reset, ignore this message.";
        return folder is not null
            ? SaveCodeAsync(folder, FileName(login), body, token)
            : EmailAsync(login, "Reset your Numa password", body, token);
    }

    internal Task NotifyAsync(string login, CancellationToken token)
    {
        if (folder is null)
            return EmailAsync(login, "Your Numa password has changed",
                "Your Numa password was reset. If you did not make this change, contact your Numa administrator immediately.", token);

        File.Delete(Path.Combine(folder, FileName(login)));
        return Task.CompletedTask;
    }

    private Task EmailAsync(string login, string subject, string body, CancellationToken token)
    {
        if (relay is null || Recipient(login) is not { } address)
            throw new InvalidOperationException("Password reset email is unavailable.");
        return relay.SendAsync(address, subject, body, token);
    }

    private static async Task SaveCodeAsync(string folder, string name, string body, CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        var temporary = Path.Combine(folder, Path.GetRandomFileName());
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write,
            Share = FileShare.None, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        try
        {
            await using (var file = new FileStream(temporary, options))
                await file.WriteAsync(Encoding.UTF8.GetBytes(body), token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, Path.Combine(folder, name), overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
