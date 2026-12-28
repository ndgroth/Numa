using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

public sealed class ModelReservationException() : Exception("OpenRouter still has credits reserved by in-flight requests. Retry after those requests settle. Verified work has been saved.");

public sealed partial class OpenRouterRequestGate(TimeProvider? timeProvider = null)
{
    private const int MaximumErrorBytes = 8 * 1024;
    private const int ReservationRetries = 2;
    private static readonly JsonDocumentOptions JsonOptions = new() { AllowDuplicateProperties = false };
    private static readonly TimeSpan MaximumRetryDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ContentionCooldown = TimeSpan.FromSeconds(30);
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private long NowMilliseconds => (long)clock.GetElapsedTime(0).TotalMilliseconds;
    private readonly object sync = new();
    private readonly SemaphoreSlim serial = new(1, 1);
    private int parallelRequests;
    private int serialUsers;
    private bool serialize;
    private TaskCompletionSource? drained;
    private long notBefore;
    private long resumeParallelAt;

    public async Task<HttpResponseMessage> SendAsync(Func<int,CancellationToken,Task<HttpResponseMessage>> send,
        int maxTokens, int responseLimit, CancellationToken token, TimeSpan? requestTimeout = null,
        StoryTask? task = null, Activity? activity = null, bool fallback = false, bool retryPayment = true)
    {
        int limit = maxTokens, reservationRetries = 0, attempts = 0;
        double queueMs = 0;
        while (true)
        {
            var queuedAt = Stopwatch.GetTimestamp();
            var exclusive = await EnterAsync(token);
            var started = Stopwatch.GetTimestamp();
            HttpResponseMessage? response = null;
            int? status = null;
            string? error = null;
            try
            {
                // Queueing behind other authors' work must not consume this
                // request's generation time. The caller can still cancel its wait.
                using var admitted = requestTimeout.HasValue ? CancellationTokenSource.CreateLinkedTokenSource(token) : null;
                if (admitted != null) admitted.CancelAfter(requestTimeout!.Value);
                var activeToken = admitted?.Token ?? token;
                activeToken.ThrowIfCancellationRequested();
                if (task is { } operation)
                {
                    StoryMetrics.Dispatch(operation, fallback || attempts > 0);
                    attempts++;
                    queueMs += Stopwatch.GetElapsedTime(queuedAt, started).TotalMilliseconds;
                    activity?.SetTag("attempts", attempts).SetTag("fallback", fallback).SetTag("queueMs", queueMs);
                }
                response = await send(limit, activeToken);
                status = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                    await response.Content.LoadIntoBufferAsync(responseLimit, activeToken);
                else if (retryPayment && response.StatusCode == HttpStatusCode.PaymentRequired)
                {
                    var message = await ErrorMessageAsync(response.Content, activeToken);
                    if (InFlightReservation(message))
                    {
                        var wait = RetryDelay(response, reservationRetries);
                        StartSerialMode(wait);
                        if (++reservationRetries > ReservationRetries || wait > MaximumRetryDelay)
                            throw new ModelReservationException();
                        continue;
                    }
                    if (limit == maxTokens && maxTokens > 0 && AffordableLimit(message, limit) is int reduced)
                    {
                        limit = reduced;
                        continue;
                    }
                }
                var accepted = response;
                response = null; // Caller owns the final response.
                return accepted;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name;
                throw;
            }
            finally
            {
                response?.Dispose();
                Exit(exclusive);
                activity?.SetTag("httpStatus", status);
                if (task is { } operation && StoryMetrics.ProviderAttempt.Enabled)
                    StoryMetrics.ProviderAttempt.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                        new KeyValuePair<string, object?>("task", operation.ToString()), new("httpStatus", status),
                        new("error", error));
            }
        }
    }

    private async Task<bool> EnterAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Task pending;
        lock (sync)
        {
            if (serialize && serialUsers == 0 && parallelRequests == 0 && NowMilliseconds >= resumeParallelAt)
                serialize = false;
            if (!serialize)
            {
                if (parallelRequests++ == 0) drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
                return false;
            }
            serialUsers++;
            pending = drained?.Task ?? Task.CompletedTask;
        }
        bool acquired = false;
        try
        {
            await pending.WaitAsync(token);
            await serial.WaitAsync(token);
            acquired = true;
            var delay = Interlocked.Read(ref notBefore) - NowMilliseconds;
            if (delay > MaximumRetryDelay.TotalMilliseconds) throw new ModelReservationException();
            if (delay > 0) await Task.Delay(TimeSpan.FromMilliseconds(delay), clock, token);
            return true;
        }
        catch
        {
            if (acquired) serial.Release();
            lock (sync) serialUsers--;
            throw;
        }
    }

    private void StartSerialMode(TimeSpan delay)
    {
        lock (sync)
        {
            serialize = true;
            // A long Retry-After is surfaced to the caller. Subsequent requests
            // avoid resubmission during the server's specified cooldown.
            var milliseconds = (long)Math.Ceiling(delay.TotalMilliseconds);
            Interlocked.Exchange(ref notBefore, Math.Max(notBefore, NowMilliseconds + milliseconds));
            resumeParallelAt = notBefore + (long)ContentionCooldown.TotalMilliseconds;
        }
    }

    private void Exit(bool exclusive)
    {
        if (exclusive)
        {
            serial.Release();
            lock (sync) serialUsers--;
            return;
        }
        lock (sync)
        {
            if (--parallelRequests == 0)
            {
                drained?.TrySetResult();
                drained = null;
            }
        }
    }

    private TimeSpan RetryDelay(HttpResponseMessage response, int retries)
    {
        var after = response.Headers.RetryAfter;
        var delay = after?.Delta ?? (after?.Date - clock.GetUtcNow())
            ?? TimeSpan.FromSeconds(1 << retries);
        return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
    }

    private static bool InFlightReservation(string message) =>
        message.Contains("credits", StringComparison.OrdinalIgnoreCase) &&
        message.Contains("in-flight requests", StringComparison.OrdinalIgnoreCase) &&
        message.Contains("requests settle", StringComparison.OrdinalIgnoreCase);

    private static async Task<string> ErrorMessageAsync(HttpContent content, CancellationToken token)
    {
        if (content.Headers.ContentLength > MaximumErrorBytes) return "";
        try
        {
            await content.LoadIntoBufferAsync(MaximumErrorBytes, token);
            using var body = JsonDocument.Parse(await content.ReadAsByteArrayAsync(token), JsonOptions);
            if (body.RootElement.ValueKind == JsonValueKind.Object && body.RootElement.TryGetProperty("error", out var error) &&
                error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var message) &&
                message.ValueKind == JsonValueKind.String) return message.GetString()!;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException)
        {
            // Malformed and oversized bodies retain normal HTTP 402 handling.
        }
        return "";
    }

    private static int? AffordableLimit(string message, int requested)
    {
        var match = AffordableTokens().Match(message);
        return match.Success && int.TryParse(match.Groups["limit"].Value, NumberStyles.AllowThousands,
            CultureInfo.InvariantCulture, out var limit) && limit > 0 && limit < requested ? limit : null;
    }

    [GeneratedRegex(@"\b(?:requested up to [\d,]+ tokens?,? but (?:you )?can only afford (?<limit>[0-9]+(?:,[0-9]{3})*)(?: (?:output )?tokens?)?(?=\.(?:\s|$)|$)|can only afford (?<limit>[0-9]+(?:,[0-9]{3})*) (?:output )?tokens?\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AffordableTokens();
}
