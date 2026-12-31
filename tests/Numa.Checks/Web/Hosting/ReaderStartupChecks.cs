using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Numa.Web.Components;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReaderStartupChecks
{
    private sealed class Clock : TimeProvider
    {
        internal TimeSpan Elapsed { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
    }

    private sealed class TabClock : TimeProvider
    {
        internal sealed class Alarm(Action fire) : ITimer
        {
            public bool Cancelled { get; private set; }
            public void Fire() => fire(); // A cancelled callback may already be queued.
            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
            public void Dispose() => Cancelled = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }

        internal List<Alarm> Alarms { get; } = [];
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Check.That(dueTime == TimeSpan.FromSeconds(30) && period == Timeout.InfiniteTimeSpan,
                "local shutdown waits for a full reconnect window");
            Alarms.Add(new(() => callback(state)));
            return Alarms[^1];
        }
    }

    private static async Task LocalTabsAsync()
    {
        static WebApplication Host(TabClock clock, string environment, string urls, bool enabled = true)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
            builder.Logging.ClearProviders();
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection();
            builder.Configuration["urls"] = urls;
            builder.Configuration["Numa:StopAfterLastTab"] = enabled.ToString();
            builder.Services.AddSingleton<TimeProvider>(clock);
            LocalReaderLifetime.Register(builder);
            return builder.Build();
        }

        const string loopback = "http://127.0.0.1:5088";
        var clock = new TabClock();
        await using var production = Host(clock, Environments.Production, loopback);
        await using var shared = Host(clock, Environments.Development, loopback + ";http://0.0.0.0:5091");
        await using var manual = Host(clock, Environments.Development, loopback, false);
        Check.That(new[] { production, shared, manual }.All(h => h.Services.GetService<LocalReaderLifetime>() is null),
            "only explicitly configured local development readers follow browser lifetime");

        await using var app = Host(clock, Environments.Development, "https://localhost:54179;http://localhost:54180");
        var tabs = app.Services.GetRequiredService<LocalReaderLifetime>();
        Check.That(ReferenceEquals(tabs, app.Services.GetRequiredService<CircuitHandler>()), "all tabs share one lifetime");
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Host = new HostString("localhost");
        context.Request.Method = "GET";
        context.Request.Path = "/bookshelf";
        tabs.ObserveBrowser(context);
        Check.That(clock.Alarms.Count == 0, "a launcher readiness probe cannot close a reader waiting for its first tab");
        context.Request.Headers["Sec-Fetch-Dest"] = "document";
        tabs.ObserveBrowser(context);
        var splash = clock.Alarms.Single();
        tabs.Connected("one");
        tabs.Connected("two");
        tabs.Disconnected("one");
        splash.Fire();
        Check.That(splash.Cancelled && clock.Alarms.Count == 1 && !app.Lifetime.ApplicationStopping.IsCancellationRequested,
            "the first connection cancels splash shutdown and another tab keeps the reader open");
        tabs.Disconnected("two");
        tabs.Disconnected("two");
        Check.That(clock.Alarms.Count == 2, "circuit disposal after disconnect cannot arm a second shutdown");
        var disconnect = clock.Alarms[^1];
        tabs.Connected("two");
        tabs.Disconnected("two");
        disconnect.Fire();
        Check.That(disconnect.Cancelled && !app.Lifetime.ApplicationStopping.IsCancellationRequested,
            "a stale callback cannot shorten a new grace period after reconnect");

        var stopping = app.Lifetime.ApplicationStopping;
        var polls = 0;
        Task Poll() { polls++; return Task.CompletedTask; }
        var interval = TimeSpan.FromHours(1);
        var queue = ReaderPolling.RunAsync(interval, stopping, Poll, immediately: true);
        var heartbeat = ReaderPolling.RunAsync(interval, stopping, Poll, immediately: false);
        Check.That(polls == 1 && !queue.IsCompleted && !heartbeat.IsCompleted,
            "queues check immediately while heartbeats wait for the first tick");
        clock.Alarms[^1].Fire();
        Check.That(stopping.IsCancellationRequested, "closing the final tab stops the reader host");
        await Task.WhenAll(queue, heartbeat).WaitAsync(TimeSpan.FromSeconds(5));
        await ReaderPolling.RunAsync(interval, stopping, Poll, immediately: true).WaitAsync(TimeSpan.FromSeconds(5));
        Check.That(polls == 1, "idle polls finish normally and a late worker cannot start new work during shutdown");

        await Check.ThrowsAsync<InvalidOperationException>(() => ReaderPolling.RunAsync(interval, CancellationToken.None,
            () => throw new InvalidOperationException("poll failed"), immediately: true),
            "a failed poll remains visible to the host");
        await Check.ThrowsAsync<OperationCanceledException>(() => ReaderPolling.RunAsync(interval, CancellationToken.None,
            () => Task.FromCanceled(new CancellationToken(true)), immediately: true),
            "a cancellation unrelated to shutdown remains visible to the host");
    }

    private static async Task StopWorkersAsync(WebApplication app)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        var services = builder.Services;
        // The upload worker is still waiting for startup. Run the other two
        // services directly so their idle waits also see the host stop.
        services.AddSingleton(app.Services.GetRequiredService<ReaderStartup>());
        services.AddReaderWorker<UploadProcessor>();
        services.AddSingleton(app.Environment);
        services.AddSingleton(_ => new PostgresReadingStore("Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app"));
        services.AddSingleton<IModelTaskSettings>(sp => sp.GetRequiredService<PostgresReadingStore>());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(new BookCatalog());
        services.AddHostedService<CatalogRefreshService>();
        services.AddHostedService<ReaderImages>();
        using var host = builder.Build();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await host.StartAsync(limit.Token);
        await host.StopAsync(limit.Token);
        var workers = host.Services.GetServices<IHostedService>().OfType<BackgroundService>().ToArray();
        Check.That(workers.Length == 3 && workers.All(worker => worker.ExecuteTask is { IsCompletedSuccessfully: true }),
            "workers awaiting startup, a catalogue tick or an image job finish normally when the host stops");
    }

    private static async Task HostingAsync()
    {
        var clock = new Clock();
        var health = new CatalogHeartbeat(clock);
        Check.That(!health.Fresh, "a replica needs a verified catalogue before receiving traffic");
        health.MarkCurrent();
        clock.Elapsed += CatalogHeartbeat.Interval * 2;
        Check.That(health.Fresh, "a single slow poll does not pull the replica from service");
        clock.Elapsed += CatalogHeartbeat.Interval;
        Check.That(!health.Fresh, "a stale replica cannot continue passing readiness");
        health.MarkCurrent();
        Check.That(health.Fresh, "a successful poll restores readiness");

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Logging.ClearProviders();
        builder.Configuration.Sources.Clear();
        var config = builder.Configuration;
        config.AddInMemoryCollection();
        const string connection = "Numa:Database:ConnectionString";
        const string proxy = "Numa:Hosting:KnownProxies:0";
        IReadOnlyList<string> Problems(bool replicas = false, bool sales = false) =>
            ReaderHosting.Problems(config, builder.Environment, replicas, sales);

        config["AllowedHosts"] = "*";
        config[connection] = "Host=db.example.test;Database=numa_reader_dev;Username=numa_reader_app;MaxPoolSize=1";
        config[proxy] = "0.0.0.0";
        Check.That(Problems().Count >= 5, "production rejects broad hosts, invalid proxies, a development database, weak TLS and pool starvation");
        config["AllowedHosts"] = "reader.example.test";
        config[connection] = "Host=db.example.test;Database=numa_reader_prod;Username=numa_reader_app;SSL Mode=VerifyFull";
        config[proxy] = "192.0.2.1";
        Check.That(Problems().Count == 0 && Problems(replicas:true).Count >= 3 && Problems(sales:true).Count > 0,
            "replicated hosts need protected shared keys and sales need configured live checkout");
        config["ForwardedHeaders_Enabled"] = "true";
        Check.That(Problems().Count > 0, "automatic proxy trust is rejected");
        config["ForwardedHeaders_Enabled"] = "false";
        config["Numa:Stripe:Enabled"] = "invalid";
        Check.That(Problems().Count > 0, "deployment reports invalid settings without echoing their values");
        config["Numa:Stripe:Enabled"] = "false";
        var db = config[connection];
        config[connection] = db + ";Include Error Detail=true;Log Parameters=true";
        Check.That(Problems().Count > 0, "production database diagnostics cannot log sensitive values");
        config[connection] = db;
        builder.ConfigureReaderHost();
        await using var app = builder.Build();
        app.UseReaderHost();
        app.Run(ctx => { ctx.Response.StatusCode = 204; return Task.CompletedTask; });
        var pipeline = ((IApplicationBuilder)app).Build();
        async Task<HttpContext> Forward(string peer, bool includeClient = true)
        {
            var ctx = new DefaultHttpContext { RequestServices = app.Services };
            ctx.Connection.RemoteIpAddress = IPAddress.Parse(peer);
            ctx.Request.Scheme = "http";
            ctx.Request.Host = new HostString("reader.example.test");
            ctx.Request.Path = "/bookshelf";
            ctx.Request.Headers["X-Forwarded-Proto"] = "https";
            if (includeClient) ctx.Request.Headers["X-Forwarded-For"] = "198.51.100.10";
            await pipeline(ctx);
            return ctx;
        }
        var trusted = await Forward("192.0.2.1");
        Check.That(trusted.Response.StatusCode == 204 && trusted.Request.IsHttps &&
            trusted.Connection.RemoteIpAddress!.Equals(IPAddress.Parse("198.51.100.10")) &&
            trusted.Response.Headers.ContainsKey("Strict-Transport-Security"), "trusted TLS termination preserves the client IP for throttling");
        Check.That((await Forward("192.0.2.2")).Response.StatusCode == 400 &&
            (await Forward("192.0.2.1", false)).Response.StatusCode == 400, "unknown or incomplete forwarding cannot impersonate HTTPS");
    }

    private static async Task ReplicatedKeysAsync()
    {
        var directory = Directory.CreateTempSubdirectory("numa-keyring-check-");
        WebApplication Replica(string name, bool studio = false)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = studio ? Environments.Development : Environments.Staging });
            builder.Logging.ClearProviders();
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection();
            builder.Configuration["Numa:Hosting:KeyRingPath"] = directory.FullName;
            builder.Configuration["Numa:ReaderCookieApplication"] = name;
            if (studio)
            {
                builder.Configuration["Numa:Studio:LocalProfile"] = "true";
                Numa.BookStudio.StudioPublication.ConfigureReaderKeys(builder, directory.FullName);
            }
            else builder.ConfigureReaderHost();
            return builder.Build();
        }

        static IDataProtector Ticket(WebApplication app) =>
            app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("fixture-reader-ticket");

        try
        {
            await using var first = Replica("reader-fixture");
            var ticket = Ticket(first).Protect("fixture");
            await using var second = Replica("reader-fixture");
            Check.That(Ticket(second).Unprotect(ticket) == "fixture", "a new replica can open an existing reader ticket");
            await using var studio = Replica("reader-fixture", studio: true);
            Check.That(Ticket(studio).Unprotect(ticket) == "fixture", "Studio uses the configured reader key ring");
            await using var distinct = Replica("other-fixture", studio: true);
            Check.Throws<System.Security.Cryptography.CryptographicException>(() => Ticket(distinct).Unprotect(ticket),
                "tickets remain scoped to the configured reader application");
        }
        finally { directory.Delete(recursive: true); }
    }

    private sealed class InterruptedAccount(CancellationTokenSource? abort) : MemoryStore, IReadingStore
    {
        public int Reads { get; private set; }

        Task<bool> IReadingStore.IsAccountActiveAsync(string id, int passwordVersion, CancellationToken token)
        {
            Reads++;
            abort?.Cancel();
            return Task.FromException<bool>(new TaskCanceledException("account validation"));
        }
    }

    private static async Task AccountDisconnectAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        var identity = await new TestIdentity("reviewer", registered: true).GetAuthenticationStateAsync();
        foreach (var scenario in new[] { "before", "during", "unrelated" })
        {
            using var abort = new CancellationTokenSource();
            var account = new InterruptedAccount(scenario == "during" ? abort : null);
            await using var services = new ServiceCollection().AddSingleton<IReadingStore>(account).BuildServiceProvider();
            if (scenario == "before") abort.Cancel();
            var http = new DefaultHttpContext { RequestServices = services, RequestAborted = abort.Token };
            var ticket = new AuthenticationTicket(identity.User, ReaderSetup.Scheme);
            var context = new CookieValidatePrincipalContext(http,
                new AuthenticationScheme(ReaderSetup.Scheme, null, typeof(CookieAuthenticationHandler)),
                new CookieAuthenticationOptions(), ticket);
            try
            {
                await ReaderSetup.ValidateAccountAsync(context, builder.Environment);
                Check.That(scenario != "unrelated" && context.Principal == null && account.Reads == (scenario == "before" ? 0 : 1),
                    "A disconnected request cannot validate an account or sign out the next request.");
            }
            catch (TaskCanceledException) when (scenario == "unrelated" && !abort.IsCancellationRequested) { }
        }
    }

    private static async Task StudioAccessAsync()
    {
        var store = new MemoryStore();
        async Task<bool> Allowed(TestIdentity reader) =>
            await Numa.BookStudio.StudioPublication.CanPublishAsync((await reader.GetAuthenticationStateAsync()).User, store);

        var admin = new TestIdentity("reviewer", registered: true, passwordVersion: 0);
        Check.That(await Allowed(admin) && !await Allowed(new("reviewer")) && !await Allowed(new("author", registered: true)),
            "only a signed-in administrator may review a Studio publication");
        store.PasswordVersion++;
        Check.That(!await Allowed(admin) && await Allowed(new("reviewer", registered: true, passwordVersion: 1)),
            "a password reset invalidates the old Studio publishing session");
    }

    private static async Task ColdReaderWorkersAsync(WebApplication app)
    {
        // The host constructs every IHostedService before ReaderStartup gets
        // to run the local database launcher. Exercise the real registrations
        // with no connection string, without starting a database in this test.
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(app.Services.GetRequiredService<ReaderStartup>());
        services.AddNumaReader(config, app.Environment);
        await using var provider = services.BuildServiceProvider();
        var workers = provider.GetServices<IHostedService>().ToArray();
        Check.That(workers.Length > 0 && !workers.OfType<FoleyRefinement>().Any() &&
            provider.GetRequiredService<IServiceProviderIsService>().IsService(typeof(FoleyRefinement)),
            "reader workers can be constructed before PostgreSQL configuration while sound refinement stays registered");
    }

    private static async Task ProfileLaunchAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-startup-music-");
        try
        {
            var file = Path.Combine(root.CreateSubdirectory("brand").FullName, "browsing-music.mp3");
            await File.WriteAllBytesAsync(file, [1, 2, 3, 4]);
            await ProfileLaunchAsync(new BrowsingMusic(root.FullName));
        }
        finally { root.Delete(recursive: true); }
    }

    private static async Task ProfileLaunchAsync(BrowsingMusic music)
    {
        var local = Path.Combine(Path.GetTempPath(), "Profile check");
        var home = new Uri("https://localhost:54179/");
        var window = ReaderStartupExtensions.FullscreenWindow("msedge.exe", local, home);
        Check.That(!window.UseShellExecute && window.ArgumentList.Contains("--start-fullscreen") &&
            window.ArgumentList.Contains("--autoplay-policy=no-user-gesture-required") &&
            window.ArgumentList.Contains("--new-window") && window.ArgumentList[^1] == home.AbsoluteUri &&
            window.ArgumentList.Contains("--user-data-dir=" + Path.Combine(local, "Numa", "Reader")),
            "the desktop launch keeps one dedicated browser profile and full screen through sign-in");

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddAuthentication(ReaderSetup.Scheme).AddCookie(ReaderSetup.Scheme);
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<DeviceProfiles>();
        builder.Services.AddSingleton(music);
        builder.Services.AddSingleton<ReaderStartup>();
        await using var app = builder.Build();
        await ColdReaderWorkersAsync(app);
        app.UseReaderStartup();
        app.UseNumaReader();
        app.Run(context =>
        {
            context.Response.StatusCode = 204;
            return Task.CompletedTask;
        });
        var pipeline = ((IApplicationBuilder)app).Build();
        var startup = app.Services.GetRequiredService<ReaderStartup>();

        async Task<(int Code, string Body)> Request(string path, bool signedIn = false, string method = "GET",
            IPAddress? peer = null)
        {
            await using var scope = app.Services.CreateAsyncScope();
            using var body = new MemoryStream();
            var ctx = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            ctx.Request.Scheme = "https";
            ctx.Request.Host = new HostString("localhost");
            ctx.Request.Method = method;
            ctx.Request.Path = path;
            ctx.Request.Headers.Accept = "text/html";
            ctx.Connection.RemoteIpAddress = peer;
            ctx.Response.Body = body;
            if (path is "/" or "/bookshelf")
                ctx.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new ComponentTypeMetadata(typeof(App))), "reader"));
            if (signedIn)
                ctx.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("numa.account", "true"),
                    new Claim(ClaimTypes.NameIdentifier, "reader")], ReaderSetup.Scheme));
            await pipeline(ctx).WaitAsync(TimeSpan.FromSeconds(5));
            return (ctx.Response.StatusCode, Encoding.UTF8.GetString(body.ToArray()));
        }

        var desktop = await Request("/_numa/desktop", peer: IPAddress.Loopback);
        Check.That(desktop.Code == 200 && desktop.Body.Contains("audio data-browsing-track") &&
            desktop.Body.Contains("iframe data-numa-reader") && !desktop.Body.Contains("data-blazor") &&
            (await Request("/_numa/desktop", peer: IPAddress.Parse("192.0.2.1"))).Code == 503,
            "only a local desktop can start the persistent player before database setup");
        foreach (var path in new[] { "/", "/profiles", "/account/sign-in" })
        {
            var cold = await Request(path);
            var source = cold.Body.IndexOf($"data-src=\"{music.Source}\"", StringComparison.Ordinal);
            Check.That(cold.Code == 200 && cold.Body.Contains("data-starting=\"profiles\"") &&
                source >= 0 && source < cold.Body.IndexOf("startup-splash", StringComparison.Ordinal) &&
                !cold.Body.Contains("data-blazor=") && !cold.Body.Contains("<!--Blazor:") && !cold.Body.Contains("MudBlazor"),
                $"cold {path} immediately shows progress without waiting for a database");
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var waiting = startup.OpenProfilesAsync(timeout.Token);
        var status = await Request("/_numa/startup");
        Check.That(JsonSerializer.Deserialize<StartupProgress>(status.Body, JsonSerializerOptions.Web)
            is { AccountsReady: true, Ready: false, Failed: false } && startup.AccountsReady.IsCompletedSuccessfully &&
            (await Request("/health/ready")).Code == 503 && (await Request("/_numa/session")).Code == 503 &&
            (await Request("/_blazor/negotiate", method: "POST")).Code == 503,
            "password recovery can run before books load while health and circuits still wait for the full reader");
        var picker = await Request("/", signedIn: true);
        Check.That(picker.Body.Contains("profile-picker") && picker.Body.Contains("/fullscreen.js") &&
            picker.Body.Contains($"data-src=\"{music.Source}\"") && picker.Body.Contains("data-startup-music") &&
            picker.Body.Contains("data-fullscreen-toggle") &&
            (await Request("/bookshelf")).Body.Contains("profile-picker") &&
            (await Request("/account/sign-in")).Code == 204 && (await Request("/account/pick", method: "POST")).Code == 204 &&
            !waiting.IsCompleted, "the profile chooser, account requests and a guest document cannot start loading books");
        var loadingPage = await Request("/bookshelf", signedIn: true);
        await waiting;
        Check.That(loadingPage.Code == 200 && loadingPage.Body.Contains("data-starting=\"true\"") &&
            !loadingPage.Body.Contains("profile-picker") && !startup.Ready.IsCompleted,
            "a verified document starts the library and shows progress without connecting Blazor early");
    }

    internal static async Task RunAsync()
    {
        await LocalTabsAsync();
        await ProfileLaunchAsync();
        await HostingAsync();
        await HomeReaderChecks.RunAsync();
        await ReplicatedKeysAsync();
        await StudioAccessAsync();
        await AccountDisconnectAsync();
        // Production mode prevents the test from starting a local cluster.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddSingleton<ReaderStartup>();
        builder.Services.AddSingleton<PostgresReadingStore>(_ => throw new InvalidOperationException("private diagnostic"));
        await using var app = builder.Build();
        app.UseReaderStartup();
        app.Run(_ => throw new InvalidOperationException("A request reached the reader before initialization."));
        var pipeline = ((IApplicationBuilder)app).Build();

        async Task<(int Code, string Body)> Request(string method, string path, bool page = false,
            CancellationToken aborted = default, RequestDelegate? handler = null)
        {
            await using var scope = app.Services.CreateAsyncScope();
            using var body = new MemoryStream();
            var ctx = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            ctx.Request.Scheme = "https";
            ctx.Request.Host = new HostString("localhost");
            ctx.Request.Method = method;
            ctx.Request.Path = path;
            ctx.RequestAborted = aborted;
            ctx.Response.Body = body;
            if (page)
                ctx.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new ComponentTypeMetadata(typeof(App))), "reader"));
            await (handler ?? pipeline)(ctx);
            if (ctx.Response.StatusCode != 204)
                Check.That(ctx.Response.GetTypedHeaders().CacheControl?.NoStore == true, "startup responses cannot outlive this host");
            if (ctx.Response.StatusCode == 503 && !ReaderHosting.IsProbe(path))
                Check.That(ctx.Response.Headers.RetryAfter == "2", $"a blocked request to {path} includes the retry interval");
            if (ctx.Response.StatusCode == 503 && ctx.Request.Path.StartsWithSegments("/_numa/session"))
                Check.That(ctx.Response.Headers.SetCookie.Count == 0, "a blocked session never issues a cookie");
            return (ctx.Response.StatusCode, Encoding.UTF8.GetString(body.ToArray()));
        }

        Check.That(await Request("GET", "/health/live") == (200, "") && await Request("HEAD", "/health/ready") == (503, "") &&
            (await Request("POST", "/health/live")).Code == 405, "cold probes distinguish process health from reader readiness");
        var cold = await Request("GET", "/bookshelf", page: true);
        Check.That(cold.Code == 200 && cold.Body.Contains("<progress") && cold.Body.Contains("data-starting=\"true\"") &&
            cold.Body.Contains("data-blazor=") && cold.Body.Contains("<!--Blazor:") && !cold.Body.Contains("src=\"/_framework/blazor.web.js"),
            "the first document shows real startup progress without opening a circuit");
        Check.That(cold.Body.Contains("fullscreen.js\"") && cold.Body.Contains("data-fullscreen-toggle"),
            "the startup screen requests full screen and offers a manual toggle before the database is ready");
        Check.That((await Request("POST", "/readings")).Code == 503, "writes wait for a ready reader");
        Check.That((await Request("GET", "/_numa/session")).Code == 503, "reader sessions wait for the database");
        await Request("GET", "/_numa/startup", aborted: new CancellationToken(canceled: true));
        var poll = await Request("GET", "/_numa/startup");
        Check.That(poll.Code == 200 && JsonSerializer.Deserialize<StartupProgress>(poll.Body, JsonSerializerOptions.Web) is { Failed: false },
            "an abandoned progress request leaves the next poll available");
        var startup = app.Services.GetRequiredService<ReaderStartup>();
        var initialized = startup.Current with { Ready = true, Step = 9, Message = "Opening the reader" };
        var clock = new Clock();
        var heartbeat = new CatalogHeartbeat(clock);
        static Task Next(HttpContext context)
        {
            context.Response.StatusCode = 204;
            return Task.CompletedTask;
        }

        Task<(int Code, string Body)> Initialized(string method, string path, bool page = false, bool stopping = false) =>
            Request(method, path, page, handler: context =>
                ReaderStartupExtensions.ServeAsync(context, Next, initialized, heartbeat.Fresh, stopping));

        async Task CheckWaiting(bool stopping)
        {
            Check.That(await Initialized("GET", "/health/live", stopping: stopping) == (200, "") &&
                await Initialized("HEAD", "/health/ready", stopping: stopping) == (503, ""),
                "an initialized reader stays live but unavailable when stale or draining");
            var response = await Initialized("GET", "/_numa/startup", stopping: stopping);
            var progress = JsonSerializer.Deserialize<StartupProgress>(response.Body, JsonSerializerOptions.Web)!;
            Check.That(response.Code == 200 && progress is { Ready: false, Failed: false, Step: 8 } &&
                progress.Instance == initialized.Instance && progress.Message.Contains(stopping ? "available" : "reconnect"),
                "the same host reports a temporary wait with a distinct reason for shutdown");
            Check.That(await Initialized("GET", "/_numa/session", stopping: stopping) == (503, "") &&
                await Initialized("GET", "/_numa/session/", stopping: stopping) == (503, ""),
                "neither session path may issue a new reader cookie while waiting");
            var shell = await Initialized("GET", "/bookshelf", page: true, stopping: stopping);
            Check.That(shell.Code == 503 && shell.Body.Contains("data-starting=\"true\"") &&
                shell.Body.Contains(progress.Message) && shell.Body.Contains(initialized.Instance),
                "an unavailable document renders the waiting shell for this host");
            Check.That(await Initialized("POST", "/payments/stripe-webhook", stopping: stopping) == (204, "") &&
                await Initialized("GET", "/_blazor", stopping: stopping) == (204, "") &&
                await Initialized("POST", "/_blazor/negotiate", stopping: stopping) == (204, "") &&
                await Initialized("GET", "/readings/00000000-0000-0000-0000-000000000001/media/0/image", stopping: stopping) == (204, ""),
                "payment callbacks, circuit transport and reading media reach their handlers while stale or draining");
        }

        heartbeat.MarkCurrent();
        clock.Elapsed += CatalogHeartbeat.Interval * 3;
        await CheckWaiting(stopping: false);
        heartbeat.MarkCurrent();
        var resumed = await Initialized("GET", "/_numa/startup");
        Check.That(resumed.Code == 200 && JsonSerializer.Deserialize<StartupProgress>(resumed.Body, JsonSerializerOptions.Web) == initialized &&
            await Initialized("GET", "/health/ready") == (200, "") &&
            await Initialized("GET", "/_numa/session") == (204, "") && await Initialized("GET", "/bookshelf", page: true) == (204, ""),
            "a successful catalogue poll restores readiness, sessions and pages on the original instance");
        await CheckWaiting(stopping: true);

        await startup.StartAsync(default);
        await startup.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        var failed = await Request("GET", "/_numa/startup");
        var state = JsonSerializer.Deserialize<StartupProgress>(failed.Body, JsonSerializerOptions.Web)!;
        Check.That(state.Failed && !state.Ready && !startup.Ready.IsCompleted && !failed.Body.Contains("private diagnostic"),
            "a failed database check keeps workers blocked and only publishes the failed step");
        await StopWorkersAsync(app);
        Check.That(await Request("GET", "/health/live") == (503, "") && await Request("GET", "/health/ready") == (503, ""),
            "unrecoverable startup failures fail both probes without diagnostics");
        Console.WriteLine("Passed production settings, proxy trust, health, startup failure, catalogue recovery and worker shutdown checks.");
    }
}
