using System.Data.Common;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Numa.Web.Services;

internal sealed class FeedbackMailWorker(PostgresReadingStore store, IConfiguration configuration, ILogger<FeedbackMailWorker> log)
    : BackgroundService
{
    private sealed record MailSettings(string Host, int Port, SecureSocketOptions Security, MailboxAddress Sender,
        MailboxAddress Recipient, string? Username, string? Password)
    {
        public static MailSettings? Read(IConfiguration settings)
        {
            var host = settings["Host"];
            var from = settings["From"];
            var to = settings["Recipient"];
            var username = settings["Username"];
            var password = settings["Password"];
            if (string.IsNullOrWhiteSpace(host) || !int.TryParse(settings["Port"] ?? "587", out var port) || port is < 1 or > 65535 ||
                string.IsNullOrWhiteSpace(from) || !MailboxAddress.TryParse(from, out var sender) ||
                string.IsNullOrWhiteSpace(to) || !MailboxAddress.TryParse(to, out var recipient) ||
                string.IsNullOrWhiteSpace(username) != string.IsNullOrEmpty(password))
                return null;

            var implicitTls = port == 465;
            if (settings["ImplicitTls"] is { } tls && !bool.TryParse(tls, out implicitTls)) return null;
            var security = implicitTls ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
            return new(host, port, security, sender, recipient, username, password);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var mail = MailSettings.Read(configuration.GetSection("Numa:FeedbackMail"));
        if (mail is null)
        {
            log.LogInformation("Feedback email is not configured. Questions and complaints will remain queued.");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        do
        {
            try
            {
                for (var index = 0; index < 5 && !stoppingToken.IsCancellationRequested; index++)
                {
                    var delivery = await store.ClaimFeedbackDeliveryAsync(stoppingToken);
                    if (delivery is null) break;
                    await DeliverAsync(mail, delivery, stoppingToken);
                }
            }
            catch (Exception ex) when (ex is DbException or IOException or TimeoutException ||
                ex is OperationCanceledException && !stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Feedback email queue is unavailable ({ErrorType}).", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task DeliverAsync(MailSettings mail, FeedbackDelivery delivery, CancellationToken stoppingToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var sent = false;
        try
        {
            await SendAsync(mail, delivery.Feedback, timeout.Token);
            sent = true;
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            log.LogWarning("Feedback email {FeedbackId} will be retried after attempt {Attempt} ({ErrorType}).",
                delivery.Feedback.Id, delivery.Attempt, ex.GetType().Name);
        }
        // Give an accepted message a chance to record delivery during shutdown.
        using var recordTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await store.FinishFeedbackDeliveryAsync(delivery, sent, recordTimeout.Token);
    }

    private static async Task SendAsync(MailSettings settings, ExperienceFeedback feedback, CancellationToken token)
    {
        using var message = new MimeMessage();
        message.From.Add(settings.Sender);
        message.To.Add(settings.Recipient);
        if (feedback.ReplyEmail is { } email) message.ReplyTo.Add(MailboxAddress.Parse(email));
        message.Subject = $"Numa {feedback.Category.ToString().ToLowerInvariant()}";
        message.MessageId = $"numa-feedback-{feedback.Id:N}@{settings.Sender.Domain}";
        var rating = feedback.Rating is int stars ? $"\nRating {stars}/5" : "";
        message.Body = new TextPart("plain") { Text = $"Feedback reference {feedback.Id:N}{rating}\n\n{feedback.Message}" };

        using var client = new SmtpClient();
        await client.ConnectAsync(settings.Host, settings.Port, settings.Security, token);
        if (!string.IsNullOrWhiteSpace(settings.Username) && settings.Password is { } password)
            await client.AuthenticateAsync(settings.Username, password, token);
        await client.SendAsync(FormatOptions.Default, new SmtpSendRequest(message), token);
    }
}
