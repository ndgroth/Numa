using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReaderAccessChecks
{
    internal static async Task CheckLoginAsync(PostgresReadingStore database, string connectionString)
    {
        var owner = "access-check-" + Guid.NewGuid().ToString("N");
        await database.CreateAccountAsync(owner, "Account check", $"{owner}@example.invalid", "FR", "fixture", null,
            ["quay-check", "quay-check", "railway-check", $"upload-{Guid.NewGuid():N}"]);
        try
        {
            Check.That((await database.OwnedBookIdsAsync(owner)).SequenceEqual(["quay-check", "railway-check"]),
                "one account registration grants each starter title once and excludes inaccessible uploads");
            Check.That(await database.IsAccountActiveAsync(owner, 0),
                "session validation recognises a new account");
            var results = await Task.WhenAll(Enumerable.Range(0, 7).Select(_ => database.RecordAccountLoginAsync(owner, false, 0)));
            var locked = await database.AccountAsync(owner);
            Check.That(results.Count(recorded => recorded) == 5 && locked?.LockedUntil != null &&
                !await database.RecordAccountLoginAsync(owner, true, 0),
                "competing requests cannot advance a locked account or clear its lock early");
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var expire = new NpgsqlCommand("""
                UPDATE numa_reader.accounts SET locked_until = now() - interval '1 second'
                WHERE id=$1
                """, connection);
            expire.Parameters.AddWithValue(owner);
            await expire.ExecuteNonQueryAsync();
            Check.That(await database.RecordAccountLoginAsync(owner, false, 0) &&
                await database.AccountAsync(owner) is { FailedAttempts: 1, LockedUntil: null } &&
                await database.RecordAccountLoginAsync(owner, true, 0) &&
                await database.AccountAsync(owner) is { FailedAttempts: 0, LockedUntil: null },
                "an expired lock starts a fresh attempt counter and the next successful sign-in clears it");
            await CheckResetAsync(database, connection, owner);
            Check.That(!await database.IsAccountActiveAsync(owner, 0) && !await database.RecordAccountLoginAsync(owner, true, 0) &&
                !await database.RecordAccountLoginAsync(owner, false, 0) && !await database.DeleteAccountAsync(owner, 0) &&
                await database.AccountAsync(owner) is { PasswordVersion: 1, FailedAttempts: 0 } &&
                await database.IsAccountActiveAsync(owner, 1) && await database.RecordAccountLoginAsync(owner, true, 1),
                "changing a password invalidates old sessions and in-flight password checks");
        }
        finally { await database.DeleteAccountAsync(owner); }
        Check.That(!await database.IsAccountActiveAsync(owner, 1) && !await database.RecordAccountLoginAsync(owner, true, 1),
            "a deleted account cannot retain a session or finish a concurrent sign-in");
        Console.WriteLine("Passed concurrent PostgreSQL account lockout, reset, expiry, retry and deletion checks.");
    }

    private static async Task CheckResetAsync(PostgresReadingStore database, NpgsqlConnection connection, string owner)
    {
        var account = (await database.AccountAsync(owner))!;
        const string code = "U74HAC42F3VZ6B8G";
        const string replacement = "Y9PA83CFHKZ7SV6A";
        async Task ExpireAsync()
        {
            await using var expire = new NpgsqlCommand("""
                UPDATE numa_reader.accounts SET reset_requested_at=now()-interval '16 minutes' WHERE id=$1
                """, connection);
            expire.Parameters.AddWithValue(owner);
            await expire.ExecuteNonQueryAsync();
        }

        Check.That(await database.RequestPasswordResetAsync(account, code, default) &&
            !await database.RequestPasswordResetAsync(account, replacement, default),
            "a repeated request cannot replace a fresh code during the cooldown");
        for (var i = 0; i < 5; i++)
            Check.That(!await database.ResetPasswordAsync(account, replacement, "wrong", default), "incorrect reset code");
        Check.That(!await database.ResetPasswordAsync(account, code, "wrong", default) &&
            await database.AccountAsync(owner) == account, "exhausting a code does not lock or change the reader login");
        await ExpireAsync();
        Check.That(await database.RequestPasswordResetAsync(account, code, default), "a new code can be issued");
        await ExpireAsync();
        Check.That(!await database.ResetPasswordAsync(account, code, "wrong", default), "expired code rejected");
        for (var i = 0; i < 5; i++) await database.RecordAccountLoginAsync(owner, false, 0);
        Check.That(await database.RequestPasswordResetAsync(account, replacement, default) &&
            !await database.ResetPasswordAsync(account, code, "wrong", default) &&
            await database.AccountAsync(owner) is { LockedUntil: not null }, "requesting a reset leaves a login lock intact");
        var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
            database.ResetPasswordAsync(account, replacement, "changed", default)));
        var current = (await database.AccountAsync(owner))!;
        Check.That(results.Count(ok => ok) == 1 && current is
            { PasswordVersion: 1, PasswordHash: "changed", FailedAttempts: 0, LockedUntil: null } &&
            !await database.ResetPasswordAsync(current, replacement, "wrong", default) &&
            !await database.RequestPasswordResetAsync(account, code, default) &&
            (await database.OwnedBookIdsAsync(owner)).SequenceEqual(["quay-check", "railway-check"]),
            "only one reset wins, clears the lock and preserves the reader's library");
    }

    internal static async Task RunAsync()
    {
        await CheckResetDeliveryAsync();
        using var valid = new StringReader(new string('s', 128) + "\r\n");
        Check.That((await AdministratorSetup.ReadSecretAsync(valid)).Length == 128, "the deployed administrator setup accepts a piped secret");
        foreach (var value in new[] { "", "too-short", new string('s', 129), "one-password\nsecond-line" })
        {
            using var invalid = new StringReader(value);
            await Check.ThrowsAsync<InvalidOperationException>(() => AdministratorSetup.ReadSecretAsync(invalid),
                "administrator setup refuses invalid input before opening a database connection");
        }
        var root = Directory.CreateTempSubdirectory("numa-reader-access-");
        try
        {
            var source = CommunicationChecks.WriteCatalog(root.FullName);
            var row = CatalogStorageChecks.ReadPackages(root.FullName, source).Single();
            var priced = row with { Metadata = """{"priceCents":725}"""u8.ToArray() };
            var catalog = new BookCatalog();
            catalog.Replace([priced]);
            foreach (var invalid in new[] { "null", """{"priceCents":-1}""", """{"currency":"E2R"}""" })
                Check.Throws<InvalidDataException>(() => catalog.Replace([priced with { Metadata = Encoding.UTF8.GetBytes(invalid) }]),
                    "invalid stored listing terms cannot silently replace a paid edition with a free one");
            var asset = priced.Assets.First();
            Check.Throws<InvalidOperationException>(() => catalog.Replace([priced with { Assets = [] }]),
                "a catalogue refresh requires every referenced asset");
            Check.Throws<InvalidOperationException>(() => catalog.Replace([priced with { Assets = [..priced.Assets, asset] }]),
                "a catalogue refresh rejects duplicate asset names");
            Check.Throws<InvalidOperationException>(() => catalog.Replace([priced with { Assets = [asset with { Hash = [1] }] }]),
                "a catalogue refresh rejects a malformed asset digest");
            Check.That(catalog.Current(row.Id).Digest == row.Digest, "a rejected refresh preserves the active edition");
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, false);
            var sessions = new MemoryStore();
            var previous = new ReaderLibrary(catalog, sessions, new TestIdentity("member", registered: true), writer, menus);
            Check.That(await previous.OwnerAsync() == "member", "a legacy reader session starts at password version zero");
            sessions.PasswordVersion = 1;
            await Check.ThrowsAsync<InvalidOperationException>(() => previous.OwnerAsync(),
                "a password change ends access from an already open reader circuit");
            var refreshed = new ReaderLibrary(catalog, sessions,
                new TestIdentity("member", registered: true, passwordVersion: 1), writer, menus);
            Check.That(await refreshed.OwnerAsync() == "member", "the new reader session carries the current password version");
            var settings = new ConfigurationBuilder().AddInMemoryCollection().Build();
            var promotions = new BookPromotions(settings);
            var guest = new ReaderLibrary(catalog, store, new TestIdentity("guest"), writer, menus, promotions: promotions);
            var buyer = new ReaderLibrary(catalog, store, new TestIdentity("buyer", registered: true), writer, menus,
                promotions: promotions);
            var id = row.Id;
            Check.That(guest.Books().Count == 0 && (await guest.BooksForReaderAsync()).Count == 0 &&
                (await buyer.CatalogueForReaderAsync()).Single().CatalogueOnly,
                "a price without the catalogue flag cannot grant a guest or starter entitlement");
            await Check.ThrowsAsync<InvalidOperationException>(() => guest.StartAsync(id), "a guest needs an entitlement to start a paid title");
            const string trial = "station-test-pass";
            settings["Numa:Promotions:elsewhere"] = trial;
            Check.That(!buyer.AcceptsPromotion(id) && await buyer.RedeemPromotionAsync(id, trial) == PromotionRedemption.BookUnavailable,
                "promotions are disabled by default and cannot cross titles");
            var key = $"Numa:Promotions:{id}";
            settings[key] = trial;
            Check.That(buyer.AcceptsPromotion(id) && await guest.RedeemPromotionAsync(id, trial) == PromotionRedemption.AccountRequired &&
                await buyer.RedeemPromotionAsync(id, "wrong-code") == PromotionRedemption.InvalidCode &&
                (await store.OwnedBookIdsAsync("buyer")).Count == 0 &&
                !JsonSerializer.Serialize(buyer.Catalogue()).Contains(trial, StringComparison.OrdinalIgnoreCase),
                "only a configured code for this title can unlock it and catalogue data omits the code");
            catalog.Replace([priced with { UploadStatus = "approved", UploadPriceCents = 725 }]);
            Check.That(!buyer.AcceptsPromotion(id) && await buyer.RedeemPromotionAsync(id, trial) == PromotionRedemption.BookUnavailable,
                "a publisher promotion cannot redeem an author's upload");
            catalog.Replace([priced]);
            var active = buyer.WithProgress(_ => { });
            Check.That(await active.RedeemPromotionAsync(id, trial) == PromotionRedemption.Redeemed,
                "configured promotions work in the normal reading service");
            var reading = await buyer.StartAsync(id);
            settings[key] = "";
            Check.That(!buyer.AcceptsPromotion(id) && (await buyer.GetAsync(reading.Id)).Id == reading.Id,
                "removing a promotion leaves the original entitlement intact");
            await CheckAssetsAsync(catalog, store, buyer, reading, root);
            catalog.Replace([priced with { Metadata = """{"priceCents":725,"includedWithAccount":true}"""u8.ToArray() }]);
            Check.That(!catalog.Current(id).Metadata.RequiresPurchase && guest.Books().Single().Id == id,
                "explicit inclusion still works for a title with a list price");
        }
        finally { root.Delete(true); }
        Console.WriteLine("Passed paid shelf access, server-configured promotions, account boundaries and private journal exports.");
    }

    private static async Task CheckResetDeliveryAsync()
    {
        var settings = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var local = new LinkedProfileAuthorChecks.Host(Environment.CurrentDirectory);
        var hosted = new LinkedProfileAuthorChecks.Host(Environment.CurrentDirectory) { EnvironmentName = Environments.Production };
        await using var test = new PostgresReadingStore("Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app");
        await using var production = new PostgresReadingStore("Host=127.0.0.1;Port=1;Database=numa_reader_prod;Username=numa_reader_app");
        Check.That(new PasswordResetDelivery(settings, local, test).Local &&
            !new PasswordResetDelivery(settings, hosted, test).Available &&
            !new PasswordResetDelivery(settings, local, production).Available,
            "only a local reader with a local development or test database can deliver codes to disk");
        settings["Numa:FeedbackMail:Host"] = "relay.example.invalid";
        Check.That(!new PasswordResetDelivery(settings, local, test).Available,
            "a misconfigured relay never falls back to local delivery");
        settings["Numa:FeedbackMail:From"] = "sender@example.invalid";
        Check.That(new PasswordResetDelivery(settings, hosted, production) is { Available: true, Local: false } &&
            PasswordResetDelivery.CanEmail("reader@example.invalid") &&
            !PasswordResetDelivery.CanEmail("reader") && !PasswordResetDelivery.CanEmail("a@example.invalid,b@example.invalid"),
            "recovery requires one account mailbox and does not depend on the feedback recipient");
    }

    private static async Task CheckAssetsAsync(BookCatalog catalog, MemoryStore store, ReaderLibrary reader,
        ReadingView reading, DirectoryInfo root)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddSingleton<IReadingStore>(store);
        builder.Services.AddSingleton(reader);
        builder.Services.AddSingleton(catalog);
        builder.Services.AddSingleton(new BrowsingMusic(root.FullName));
        builder.Services.AddSingleton<ReaderMediaScope>();
        builder.Services.AddSingleton(_ => new PostgresReadingStore("Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app"));
        await using var app = builder.Build();
        Check.That(!AccountEndpoints.AllowsAccount("numa-demo-reader-01", app.Environment) &&
            AccountEndpoints.AllowsAccount("buyer", app.Environment),
            "production sign-in and cookie revalidation reject demonstration accounts");
        app.MapNumaAssets();
        await CheckBrowsingMusicAsync(app, root);
        var export = ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "/readings/{id:guid}/export").RequestDelegate!;
        async Task<(int Status, string Body)> Request(string owner)
        {
            using var body = new MemoryStream();
            var context = new DefaultHttpContext
            {
                RequestServices = app.Services,
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, owner)], "test"))
            };
            context.Request.RouteValues = new() { ["id"] = reading.Id.ToString() };
            context.Request.Method = "GET";
            context.Response.Body = body;
            await export(context);
            Check.That(context.Response.Headers.CacheControl == "private, no-store" &&
                context.Response.Headers.XContentTypeOptions == "nosniff", "a journal response is private");
            return (context.Response.StatusCode, Encoding.UTF8.GetString(body.ToArray()));
        }
        Check.That(await Request("stranger") == (404, "") &&
            await Request("buyer") is (200, { Length: > 0 }), "only the reading owner receives its journal");
    }

    private static async Task CheckBrowsingMusicAsync(WebApplication app, DirectoryInfo root)
    {
        Check.That(new[] { "/", "/Bookshelf/", "/catalogue", "/settings", "/uploads", "/credits", "/together/start/example" }.All(BrowsingMusic.IsBrowsing) &&
            !new[] { "/read/test", "/together/test", "/together/test/screen", "/administration" }.Any(BrowsingMusic.IsBrowsing),
            "only browsing pages can start the reader theme");
        var music = app.Services.GetRequiredService<BrowsingMusic>();
        // Simulate a cold reader where every request after the music gate is unavailable.
        var pipeline = new ApplicationBuilder(app.Services);
        pipeline.Use(BrowsingMusic.ServeAsync);
        pipeline.Run(context => Results.StatusCode(503).ExecuteAsync(context));
        var play = pipeline.Build();
        var file = Path.Combine(root.CreateSubdirectory("brand").FullName, "browsing-music.mp3");
        Check.That(music.Source is null, "an absent recording leaves browsing silent");
        await File.WriteAllBytesAsync(file, [1, 2, 3, 4]);
        var source = music.Source ?? throw new InvalidOperationException("Missing browsing recording");
        async Task<int> Request(string destination, string site = "same-origin", string method = "GET",
            string path = BrowsingMusic.Route, string? origin = null)
        {
            using var body = new MemoryStream();
            var context = new DefaultHttpContext { RequestServices = app.Services };
            context.Request.Method = method;
            context.Request.Path = path;
            context.Request.Scheme = "https";
            context.Request.Host = new HostString("localhost");
            context.Request.QueryString = new QueryString(new Uri("https://localhost" + source).Query);
            context.Request.Headers["Sec-Fetch-Site"] = site;
            context.Request.Headers["Sec-Fetch-Dest"] = destination;
            if (origin != null) context.Request.Headers.Origin = origin;
            context.Request.Headers.Range = "bytes=1-2";
            context.Response.Body = body;
            await play(context);
            if (context.Response.StatusCode == 206)
                Check.That(body.ToArray() is [2, 3] && context.Response.ContentType == "audio/mpeg" &&
                    context.Response.Headers.CacheControl == "private, no-store", "private browsing audio supports byte ranges");
            return context.Response.StatusCode;
        }

        Check.That(await Request("audio", origin: "https://localhost") == 206 && await Request("audio") == 206,
            "the splash and profile picker can play a recording before the session is established");
        Check.That(await Request("document") == 404 && await Request("empty") == 404 &&
            await Request("audio", site: "cross-site") == 404 && await Request("audio", method: "POST") == 404 &&
            await Request("audio", origin: "https://elsewhere.invalid") == 404,
            "only same-origin native playback can access the browsing theme");
        Check.That(await Request("audio", path: "/brand/private.mp3") == 503 &&
            await Request("audio", path: "/readings/private/audio/chapter.mp3") == 503,
            "unrelated requests still pass through the startup and session gates");
        await File.WriteAllBytesAsync(file, [5, 6, 7]);
        Check.That(music.Source is not null && music.Source != source && await Request("audio") == 404,
            "replacing the browsing theme invalidates its old URL");
        File.Delete(file);
        Check.That(music.Source is null && await Request("audio") == 404, "uninstalling the theme disables playback");
    }
}
