using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Numa.Web.Services;

internal sealed class MailRelay(string host, int port, SecureSocketOptions security, MailboxAddress sender,
    string? username, string? password)
{
    internal static MailRelay? Read(IConfiguration settings)
    {
        var host = settings["Host"];
        var from = settings["From"];
        var username = settings["Username"];
        var password = settings["Password"];
        if (string.IsNullOrWhiteSpace(host) || !int.TryParse(settings["Port"] ?? "587", out var port) || port is < 1 or > 65535 ||
            string.IsNullOrWhiteSpace(from) || !MailboxAddress.TryParse(from, out var sender) ||
            string.IsNullOrWhiteSpace(username) != string.IsNullOrEmpty(password))
            return null;

        var implicitTls = port == 465;
        if (settings["ImplicitTls"] is { } tls && !bool.TryParse(tls, out implicitTls)) return null;
        var security = implicitTls ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        return new(host, port, security, sender, username, password);
    }

    internal async Task SendAsync(MailboxAddress recipient, string subject, string body, CancellationToken token,
        string? replyTo = null, string? messageId = null)
    {
        using var message = new MimeMessage();
        message.From.Add(sender);
        message.To.Add(recipient);
        if (replyTo is not null) message.ReplyTo.Add(MailboxAddress.Parse(replyTo));
        if (messageId is not null) message.MessageId = $"{messageId}@{sender.Domain}";
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        using var client = new SmtpClient();
        await client.ConnectAsync(host, port, security, token);
        if (!string.IsNullOrWhiteSpace(username) && password is not null)
            await client.AuthenticateAsync(username, password, token);
        await client.SendAsync(FormatOptions.Default, new SmtpSendRequest(message), token);
    }
}
