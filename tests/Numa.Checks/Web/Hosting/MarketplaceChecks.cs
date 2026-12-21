using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Numa.Web.Services;
using Stripe.Checkout;

namespace Numa.Checks;

internal static class MarketplaceChecks
{
    internal static void Run()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Numa:Stripe:PublicBaseUrl"] = "https://bookshop.example";
        config["Numa:Stripe:WebhookSecret"] = "whsec_fixture";
        config["Numa:Stripe:SecretKey"] = "rk_live_fixture";
        Check.That(!StripeMarketplace.LiveConfiguration(config), "live payments require explicit enablement");
        config["Numa:Stripe:Enabled"] = "true";
        Check.That(StripeMarketplace.LiveConfiguration(config), "configured public HTTPS checkout can run the live preflight");
        config["Numa:Stripe:SecretKey"] = "sk_test_fixture";
        Check.That(!StripeMarketplace.LiveConfiguration(config), "development credentials fail production preflight");
        config["Numa:Stripe:SecretKey"] = "sk_live_fixture";
        foreach (var address in new[] { "https://127.0.0.1", "http://bookshop.example", "https://name@bookshop.example", "https://bookshop.example/cart" })
        {
            config["Numa:Stripe:PublicBaseUrl"] = address;
            Check.That(!StripeMarketplace.LiveConfiguration(config), "live checkout requires a public HTTPS origin");
        }
        config["Numa:Stripe:PublicBaseUrl"] = "https://bookshop.example";
        config["Numa:Stripe:WebhookSecret"] = "";
        Check.That(!StripeMarketplace.LiveConfiguration(config), "live checkout requires its own webhook secret");

        var sale = new BookSale(999, "EUR", "acct_author");
        var order = new CheckoutOrder(Guid.NewGuid(), "buyer", "play", "The winter crossing", sale.AmountCents,
            sale.Currency, sale.NumaCents, sale.AuthorAccount, "cs_test_book", "pending", DateTimeOffset.UtcNow);
        Check.That(StripeMarketplace.MatchesSale(order, sale) &&
            !StripeMarketplace.MatchesSale(order, sale with { AmountCents = 1000 }) &&
            !StripeMarketplace.MatchesSale(order, sale with { Currency = "USD" }) &&
            !StripeMarketplace.MatchesSale(order, sale with { AuthorAccount = "acct_other" }) &&
            !StripeMarketplace.MatchesSale(order with { NumaCents = 1 }, sale),
            "reusing a payment session requires the same price, currency, seller and split");

        Session Paid() => new()
        {
            Id = order.SessionId, Livemode = false, Mode = "payment", AmountTotal = 999, Currency = "eur",
            ClientReferenceId = order.Id.ToString("N"), PaymentIntentId = "pi_book", Status = "complete", PaymentStatus = "paid"
        };
        var session = Paid();
        var yen = Paid();
        yen.Currency = "jpy";
        yen.AmountTotal = 150;
        Check.That(StripeMarketplace.SessionStatus(order with { Currency = "JPY", AmountCents = 15000 }, yen, true) == "paid" &&
            StripeMarketplace.StripeAmount(15000, "JPY") == 150 && StripeMarketplace.StripeAmount(15000, "ISK") == 15000,
            "checkout and confirmation use the currency's correct payment units");
        Check.Throws<InvalidDataException>(() => StripeMarketplace.StripeAmount(999, "JPY"), "refuse a fractional yen price");
        Check.That(StripeMarketplace.SessionStatus(order, session, true) == "paid" &&
            StripeMarketplace.SessionStatus(order, session, true, asyncFailure: true) == "paid",
            "a stale failure event cannot overrule a confirmed payment");
        session.PaymentStatus = "unpaid";
        Check.That(StripeMarketplace.SessionStatus(order, session, true) == "pending" &&
            StripeMarketplace.SessionStatus(order, session, true, asyncFailure: true) == "expired",
            "a complete session needs payment confirmation or a verified payment failure");
        session.Status = "expired";
        Check.That(StripeMarketplace.SessionStatus(order, session, true) == "expired", "an unpaid expired checkout can be retried");
        session.Status = "open";
        Check.That(StripeMarketplace.SessionStatus(order, session, true) == "pending", "an open session remains pending");
        void Reject(Action<Session> change)
        {
            var invalid = Paid();
            change(invalid);
            Check.Throws<InvalidDataException>(() => StripeMarketplace.SessionStatus(order, invalid, true),
                "inconsistent checkout information cannot be used to settle an order");
        }
        Reject(s => s.PaymentIntentId = null);
        Reject(s => s.ClientReferenceId = Guid.NewGuid().ToString("N"));
        Reject(s => s.AmountTotal = 998);
        Reject(s => s.Currency = "usd");
        Reject(s => s.Livemode = true);
        Reject(s => s.Id = "cs_test_changed");
        Reject(s => s.Mode = "setup");
        Reject(s => s.PaymentStatus = "no_payment_required");
        Check.Throws<InvalidDataException>(() => StripeMarketplace.SessionStatus(order, Paid(), false),
            "live checkout cannot settle a test session");
        Check.That(!StripeMarketplace.IsSessionId("cs_test_", true) &&
            !StripeMarketplace.IsSessionId("cs_live_wrong", true) &&
            !StripeMarketplace.IsSessionId("cs_test_abc/def", true), "reject malformed return IDs before provider work");
        Console.WriteLine("Passed Stripe sale terms, pending and delayed payment states, mode isolation and session validation.");
    }

    internal static async Task SettlementAsync(PostgresReadingStore database, string connectionString)
    {
        if (!database.SupportsTestPayments) throw new InvalidOperationException("Run the checkout rehearsal on a Numa test database.");
        var owner = $"checkout-check-{Guid.NewGuid():N}";
        var book = $"{owner}-book";
        var payment = $"{owner}-payment";
        var session = $"{owner}-session";
        var sale = new BookSale(999, "EUR", "acct_fixture");
        await database.CreateAccountAsync(owner, "Checkout test", owner + "@example.invalid", "FR", "fixture", null, []);
        try
        {
            Task<CheckoutOrder?> Prepare() => database.PrepareCheckoutAsync(owner, book, "The winter crossing", sale, default);
            var pending = await Task.WhenAll(Prepare(), Prepare());
            Check.That(pending[0] != null && pending[0] == pending[1], "parallel checkouts reuse the pending book order");
            var expired = pending[0]!;
            await database.RecordCheckoutSessionAsync(expired.Id, session + "-old", "expired", default);
            var fresh = (await Prepare())!;
            Check.That(expired.Id != fresh.Id && (await database.OwnedBookIdsAsync(owner)).Count == 0,
                "expiration releases a pending order without delivering the book");
            Task<string> Record(string status) => database.RecordCheckoutSessionAsync(fresh.Id, session, status, default, payment);
            await Check.ThrowsAsync<InvalidDataException>(() =>
                database.RecordCheckoutSessionAsync(fresh.Id, session, "paid", default),
                "books require a payment reference before delivery");
            await Task.WhenAll(Record("paid"), Record("paid"), Record("pending"));
            Check.That((await database.BuyerCheckoutAsync(owner, session, default))?.Id == fresh.Id &&
                await database.BuyerCheckoutAsync(owner + "-stranger", session, default) == null,
                "checkout return sessions belong to their original buyer");
            Check.That(await Record("pending") == "paid" && await Prepare() == null &&
                (await database.OwnedBookIdsAsync(owner)).SequenceEqual([book]) &&
                (await database.PurchasesAsync(owner)) is [{ PriceCents: 999, Currency: "EUR" }],
                "concurrent confirmations and a stale open session deliver the same purchase exactly once");
            await Check.ThrowsAsync<InvalidDataException>(() =>
                database.RecordCheckoutSessionAsync(fresh.Id, session + "-other", "paid", default, payment),
                "a conflicting session cannot report a successful grant");
            await Check.ThrowsAsync<InvalidDataException>(() => Record("expired"), "an expired notification cannot undo delivery");
            var credits = (await database.PrepareCreditCheckoutAsync(owner, 500, default))!;
            Task<string> Fund(string status) =>
                database.RecordCreditCheckoutAsync(credits.Id, session + "-credit", status, payment + "-credit", default);
            await Task.WhenAll(Fund("paid"), Fund("pending"), Fund("paid"));
            Check.That(await Fund("pending") == "paid" && await database.AvailableAiCreditsAsync(owner) == 500 &&
                (await database.OwnedBookIdsAsync(owner)).SequenceEqual([book]),
                "account credit funding is idempotent and grants no book");
            await Check.ThrowsAsync<InvalidDataException>(() =>
                database.RecordCreditCheckoutAsync(credits.Id, session + "-credit", "paid", payment + "-other", default),
                "a conflicting payment intent cannot be accepted as a repeat");
            await CheckWebhooksAsync(database, owner, payment + "-credit");
        }
        finally { await RemoveFixtureAsync(database, connectionString, owner); }
        Console.WriteLine("Passed PostgreSQL concurrent book and credit settlement, expiration, delivery and conflict handling.");
    }

    internal static async Task RemoveFixtureAsync(PostgresReadingStore database, string connectionString, string owner)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var clean = new NpgsqlCommand("""
            WITH removed AS (
                DELETE FROM numa_reader.checkout_orders WHERE buyer=$1 RETURNING payment_intent
            )
            DELETE FROM numa_reader.ai_credit_payment_blocks WHERE payment_intent IN (SELECT payment_intent FROM removed)
            """, connection);
        clean.Parameters.AddWithValue(owner);
        await clean.ExecuteNonQueryAsync();
        await database.DeleteAccountAsync(owner);
    }

    private static async Task CheckWebhooksAsync(PostgresReadingStore database, string owner, string payment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Numa:Stripe:SecretKey"] = "sk_test_fixture";
        config["Numa:Stripe:WebhookSecret"] = "whsec_fixture";
        builder.Services.AddAntiforgery();
        builder.Services.AddSingleton(database);
        builder.Services.AddSingleton(new StripeMarketplace(config, builder.Environment, database, new(), TimeProvider.System));
        await using var app = builder.Build();
        app.MapPayments();
        var deliver = ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "/payments/stripe-webhook").RequestDelegate!;
        async Task<int> Post(byte[] payload, string? signature)
        {
            using var stream = new MemoryStream(payload);
            var context = new DefaultHttpContext { RequestServices = app.Services };
            context.Request.Method = "POST";
            context.Request.Body = stream;
            if (signature != null) context.Request.Headers["Stripe-Signature"] = signature;
            await deliver(context);
            return context.Response.StatusCode;
        }
        Check.That(await Post("{}"u8.ToArray(), null) == 400 && await Post("{}"u8.ToArray(), "t=1,v1=0000") == 400 &&
            await Post([0xff], "invalid") == 400 && await Post(new byte[256 * 1024 + 1], "invalid") == 413,
            "unsigned, invalid or oversized webhook deliveries stop before any payment lookup, including chunked requests");

        Task<int> Refund(bool live, string? account, long amount)
        {
            var body = JsonSerializer.Serialize(new
            {
                id = "evt_fixture", @object = "event", type = "charge.refunded", livemode = live, account,
                data = new { @object = new { @object = "charge", payment_intent = payment, amount_refunded = amount } }
            });
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var signature = HMACSHA256.HashData("whsec_fixture"u8, Encoding.UTF8.GetBytes($"{timestamp}.{body}"));
            return Post(Encoding.UTF8.GetBytes(body), $"t={timestamp},v1={Convert.ToHexStringLower(signature)}");
        }
        Check.That(await Refund(true, null, 500) == 200 && await Refund(false, "acct_elsewhere", 500) == 200 &&
            await database.AvailableAiCreditsAsync(owner) == 500, "signed events for another mode or account are ignored");
        Check.That(await Refund(false, null, 125) == 200 && await Refund(false, null, 125) == 200 &&
            await database.AvailableAiCreditsAsync(owner) == 375, "a repeated signed refund event debits the pack once");
    }
}
