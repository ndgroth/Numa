using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Numa.Web.Services;

// One instance per local reader. A disconnected circuit can be retained for
// reconnection long after its tab closes, so count live connections only.
internal sealed class LocalReaderLifetime(TimeProvider clock, IHostApplicationLifetime host,
    ILogger<LocalReaderLifetime> logger) : CircuitHandler, IDisposable
{
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);
    private readonly HashSet<string> connected = new(StringComparer.Ordinal);
    private readonly Lock gate = new();
    private ITimer? pending;
    private long generation;
    private bool finished;

    internal static void Register(WebApplicationBuilder builder)
    {
        if (!builder.Environment.IsDevelopment() || !builder.Configuration.GetValue<bool>("Numa:StopAfterLastTab"))
            return;

        var addresses = builder.Configuration["urls"]?.Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (addresses is not { Length: > 0 } || addresses.Any(value =>
            !Uri.TryCreate(value, UriKind.Absolute, out var address) || !address.IsLoopback))
            return;

        builder.Services.AddSingleton<LocalReaderLifetime>();
        builder.Services.AddSingleton<CircuitHandler>(services => services.GetRequiredService<LocalReaderLifetime>());
    }

    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        Connected(circuit.Id);
        return Task.CompletedTask;
    }

    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        Disconnected(circuit.Id);
        return Task.CompletedTask;
    }

    public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken) =>
        OnConnectionDownAsync(circuit, cancellationToken);

    internal void Connected(string id)
    {
        lock (gate)
        {
            if (finished) return;
            if (connected.Add(id) && connected.Count == 1)
                logger.LogInformation("Numa tab connected. The local reader will stay open.");
            CancelShutdown();
        }
    }

    internal void Disconnected(string id)
    {
        lock (gate)
            if (connected.Remove(id)) ScheduleIfEmpty(disconnected: true);
    }

    // Cover a tab closed on the startup splash, before its first circuit.
    // The launcher's HTTP readiness checks and ordinary probes never arm this.
    internal void ObserveBrowser(HttpContext context)
    {
        var request = context.Request;
        if (!HttpMethods.IsGet(request.Method) || !ReadingDiagnostics.IsLocal(context) ||
            !(request.Headers["Sec-Fetch-Dest"] == "document" ||
              request.Path == "/_numa/startup" && request.Headers["Sec-Fetch-Site"] == "same-origin"))
            return;
        lock (gate) ScheduleIfEmpty();
    }

    private void ScheduleIfEmpty(bool disconnected = false)
    {
        if (finished || connected.Count != 0) return;
        CancelShutdown();
        var expected = generation;
        pending = clock.CreateTimer(_ =>
        {
            lock (gate)
            {
                // Disposing a timer does not retract a callback already queued.
                if (finished || generation != expected || connected.Count != 0) return;
                finished = true;
            }
            host.StopApplication();
        }, null, Grace, Timeout.InfiniteTimeSpan);
        if (disconnected)
            logger.LogInformation("Last Numa tab disconnected. The reader will stop in {Seconds} seconds unless a tab reconnects. PostgreSQL will keep running.",
                Grace.TotalSeconds);
    }

    private void CancelShutdown()
    {
        generation++;
        pending?.Dispose();
        pending = null;
    }

    public void Dispose()
    {
        lock (gate)
        {
            finished = true;
            CancelShutdown();
        }
    }
}
