using System.Data.Common;
using MimeKit;

namespace Numa.Web.Services;

internal sealed class FeedbackMailWorker(PostgresReadingStore store, IConfiguration configuration, ILogger<FeedbackMailWorker> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = configuration.GetSection("Numa:FeedbackMail");
        var mail = MailRelay.Read(settings);
        var to = settings["Recipient"];
        if (mail is null || string.IsNullOrWhiteSpace(to) || !MailboxAddress.TryParse(to, out var recipient))
        {
            log.LogInformation("Feedback email is not configured. Questions and complaints will remain queued.");
            return;
        }

        await ReaderPolling.RunAsync(TimeSpan.FromSeconds(15), stoppingToken, async () =>
        {
            try
            {
                for (var index = 0; index < 5 && !stoppingToken.IsCancellationRequested; index++)
                {
                    var delivery = await store.ClaimFeedbackDeliveryAsync(stoppingToken);
                    if (delivery is null) break;
                    await DeliverAsync(mail, recipient, delivery, stoppingToken);
                }
            }
            catch (Exception ex) when (ex is DbException or IOException or TimeoutException ||
                ex is OperationCanceledException && !stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Feedback email queue is unavailable ({ErrorType}).", ex.GetType().Name);
            }
        }, immediately: true);
    }

    private async Task DeliverAsync(MailRelay mail, MailboxAddress recipient, FeedbackDelivery delivery, CancellationToken stoppingToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var sent = false;
        try
        {
            var feedback = delivery.Feedback;
            var rating = feedback.Rating is int stars ? $"\nRating {stars}/5" : "";
            await mail.SendAsync(recipient, $"Numa {feedback.Category.ToString().ToLowerInvariant()}",
                $"Feedback reference {feedback.Id:N}{rating}\n\n{feedback.Message}", timeout.Token,
                feedback.ReplyEmail, $"numa-feedback-{feedback.Id:N}");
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
}
