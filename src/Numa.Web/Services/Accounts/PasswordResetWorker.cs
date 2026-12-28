using System.Security.Cryptography;
using System.Threading.Channels;

namespace Numa.Web.Services;

internal sealed class PasswordResetWorker(PostgresReadingStore store, PasswordResetDelivery delivery,
    IWebHostEnvironment environment, ILogger<PasswordResetWorker> logger) : BackgroundService
{
    // Queue before looking up the account so neither the reply nor its timing
    // tells the caller whether a login exists or a mail server accepted it.
    private readonly Channel<string> requests = Channel.CreateBounded<string>(64);
    internal bool Request(string login) => requests.Writer.TryWrite(login);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var login in requests.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                var account = await store.AccountAsync(login, byEmail: true, cancellationToken: timeout.Token);
                if (account is null || !AccountEndpoints.AllowsAccount(account.Id, environment)) continue;
                var code = RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 16);
                if (await store.RequestPasswordResetAsync(account, code, timeout.Token))
                    await delivery.SendAsync(account.Email, code, timeout.Token);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Password reset delivery failed ({ErrorType}).", ex.GetType().Name);
            }
        }
    }

    internal async Task NotifyAsync(string login)
    {
        // Password replacement is already committed, independent of delivery.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await delivery.NotifyAsync(login, timeout.Token); }
        catch (Exception ex)
        {
            logger.LogWarning("Password change notification failed ({ErrorType}).", ex.GetType().Name);
        }
    }
}
