using Stripe;
using Stripe.Checkout;

namespace Numa.Web.Services;

internal sealed class CheckoutChangedException() : InvalidOperationException("The selected sale changed.");
internal sealed class CheckoutPendingException() : InvalidOperationException("The payment is being confirmed.");

public sealed class StripeMarketplace(IConfiguration configuration, IWebHostEnvironment environment, PostgresReadingStore store,
    BookCatalog catalog, TimeProvider clock)
{
    private readonly Uri? origin = PublicOrigin(configuration["Numa:Stripe:PublicBaseUrl"] ?? (environment.IsDevelopment() ? "http://127.0.0.1:5088" : ""));
    private readonly string? webhookSecret = configuration["Numa:Stripe:WebhookSecret"];
    private readonly StripeClient? stripe = CreateClient(configuration["Numa:Stripe:SecretKey"], environment.IsDevelopment());

    public bool TestMode => environment.IsDevelopment();
    public bool Enabled => stripe is not null && origin is not null && CheckoutEnabled(configuration, TestMode) &&
        (TestMode ? store.SupportsTestPayments : environment.IsProduction() && store.SupportsLivePayments &&
            ValidWebhookSecret(webhookSecret) && IsLiveOrigin(origin));
    internal bool WebhookEnabled => Enabled && ValidWebhookSecret(webhookSecret);
    public bool CreditsEnabled => Enabled && (TestMode
        ? origin!.IsLoopback && configuration.GetValue("Numa:Credits:AllowTestPayments", false)
        : configuration.GetValue("Numa:Credits:AllowLivePayments", false));

    private StripeClient Client() => Enabled ? stripe! : throw new InvalidOperationException("Payments are unavailable.");

    private static bool CheckoutEnabled(IConfiguration configuration, bool testMode) =>
        configuration["Numa:Stripe:Enabled"] is { } value ? bool.TryParse(value, out var enabled) && enabled : testMode;

    internal static bool LiveConfiguration(IConfiguration configuration) =>
        CheckoutEnabled(configuration, false) && ValidKey(configuration["Numa:Stripe:SecretKey"], false) &&
        ValidWebhookSecret(configuration["Numa:Stripe:WebhookSecret"]) &&
        IsLiveOrigin(PublicOrigin(configuration["Numa:Stripe:PublicBaseUrl"] ?? ""));

    private static bool IsLiveOrigin(Uri? url) => url is { Scheme: "https", IsLoopback: false } &&
        url.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6;

    private static bool ValidWebhookSecret(string? value) => value is { Length: > 6 } &&
        value.StartsWith("whsec_", StringComparison.Ordinal) && !value.Any(char.IsWhiteSpace);

    private static StripeClient? CreateClient(string? key, bool testMode) =>
        ValidKey(key, testMode) ? new StripeClient(key!) : null;

    private static bool ValidKey(string? key, bool testMode)
    {
        var mode = testMode ? "test" : "live";
        return key is { Length: > 8 } && !key.Any(char.IsWhiteSpace) &&
            (key.StartsWith($"sk_{mode}_", StringComparison.Ordinal) || key.StartsWith($"rk_{mode}_", StringComparison.Ordinal));
    }

    public async Task<bool> PayoutsReadyAsync(string owner, CancellationToken token = default) =>
        Enabled && await store.StripeSellerAsync(owner, token) is { } account && await ReadyAsync(account, token);

    private async Task<bool> ReadyAsync(string account, CancellationToken token)
    {
        var seller = await new AccountService(Client()).GetAsync(account, cancellationToken: token);
        return seller.DetailsSubmitted && seller.PayoutsEnabled && seller.Capabilities?.Transfers == "active";
    }

    internal async Task<Uri> OnboardAsync(ReaderAccount author, CancellationToken token)
    {
        var client = Client();
        var account = await store.StripeSellerAsync(author.Id, token);
        if (account is null)
        {
            var seller = await new AccountService(client).CreateAsync(new AccountCreateOptions
            {
                Type = "express", Country = author.Country, Email = author.Email.Contains('@') ? author.Email : null,
                Capabilities = new AccountCapabilitiesOptions { Transfers = new AccountCapabilitiesTransfersOptions { Requested = true } }
            }, new RequestOptions { IdempotencyKey = $"numa-seller-{author.Id}" }, token);
            account = await store.SaveStripeSellerAsync(author.Id, seller.Id, token);
        }
        var link = await new AccountLinkService(client).CreateAsync(new AccountLinkCreateOptions
        {
            Account = account, Type = "account_onboarding",
            RefreshUrl = Url("/uploads?payout=retry"), ReturnUrl = Url("/uploads?payout=return")
        }, cancellationToken: token);
        return HostedUrl(link.Url, "connect.stripe.com");
    }

    internal async Task<Uri> SellerDashboardAsync(string owner, CancellationToken token)
    {
        var account = await store.StripeSellerAsync(owner, token) ?? throw new InvalidOperationException("Set up payouts first.");
        var link = await new AccountLoginLinkService(Client()).CreateAsync(account, cancellationToken: token);
        return HostedUrl(link.Url, "connect.stripe.com");
    }

    internal async Task<Uri?> StartCheckoutAsync(string buyer, string bookId, string edition, int cents,
        string currency, CancellationToken token)
    {
        var book = catalog.Current(bookId);
        if (!book.Metadata.RequiresPurchase || book.Book.Edition != edition ||
            book.Metadata.PriceCents != cents || book.Metadata.Currency != currency ||
            await store.CurrentSaleAsync(bookId, edition, token) is not { } sale ||
            sale.AmountCents != cents || sale.Currency != currency)
            throw new CheckoutChangedException();
        sale = sale with { Currency = currency.ToUpperInvariant() };
        _ = StripeAmount(sale.AmountCents, sale.Currency);
        if (sale.AuthorAccount is { } author && !await ReadyAsync(author, token))
            throw new InvalidOperationException("Author payouts are unavailable.");
        return await StartOrderAsync(() => store.PrepareCheckoutAsync(buyer, bookId, book.Book.Title, sale, token), sale, token);
    }

    internal Task<Uri?> StartCreditCheckoutAsync(string buyer, int cents, CancellationToken token)
    {
        if (!CreditsEnabled || !AiCreditAccess.Packs.Contains(cents))
            throw new InvalidOperationException("This credit pack is unavailable.");
        return StartOrderAsync(async () => await store.PrepareCreditCheckoutAsync(buyer,cents,token)
            ?? throw new AiCreditsException("Credit purchases are unavailable for this account."), new(cents, "EUR", null), token);
    }

    internal static bool MatchesSale(CheckoutOrder order, BookSale sale) =>
        order.AmountCents == sale.AmountCents && order.Currency == sale.Currency &&
        order.AuthorAccount == sale.AuthorAccount && order.NumaCents == sale.NumaCents;

    private async Task<Uri?> StartOrderAsync(Func<Task<CheckoutOrder?>> prepare, BookSale sale, CancellationToken token)
    {
        var sessions = new SessionService(Client());
        // A pending session may belong to a superseded price or payout account.
        // Confirm its terminal state with Stripe before offering a replacement.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var order = await prepare();
            if (order is null || order.Status == "paid") return null;
            var current = MatchesSale(order, sale);
            Session session;
            if (order.SessionId is { } existing)
                session = await sessions.GetAsync(existing, cancellationToken: token);
            else
            {
                if (!current) throw new CheckoutChangedException();
                // Never reissue an unresolved creation after the idempotency window.
                if (clock.GetUtcNow() - order.Created >= TimeSpan.FromHours(23))
                    throw new CheckoutPendingException();
                session = await sessions.CreateAsync(CheckoutOptions(order),
                    new RequestOptions { IdempotencyKey = $"numa-checkout-{order.Id:N}" }, token);
            }
            var status = await RecordAsync(order, session, token);
            if (status == "paid") return null;
            if (status == "expired") continue;
            if (session.Status != "open") throw new CheckoutPendingException();
            if (current) return HostedUrl(session.Url, "checkout.stripe.com");
            var expired = await sessions.ExpireAsync(session.Id, cancellationToken: token);
            if (await RecordAsync(order, expired, token) != "expired") throw new CheckoutPendingException();
        }
        throw new CheckoutChangedException();
    }

    // Catalogue and purchase history store hundredths of the displayed unit.
    // Stripe uses whole units for these currencies, while ISK and UGX retain
    // the two-digit API representation but prohibit fractions.
    internal static int StripeAmount(int cents, string currency)
    {
        if (cents <= 0 || currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))
            throw new InvalidDataException("This catalogue price is invalid.");
        var wholeUnits = currency is "BIF" or "CLP" or "DJF" or "GNF" or "JPY" or "KMF" or "KRW" or "MGA" or
            "PYG" or "RWF" or "VND" or "VUV" or "XAF" or "XOF" or "XPF";
        if ((wholeUnits || currency is "ISK" or "UGX") && cents % 100 != 0)
            throw new InvalidDataException("This currency requires a whole-unit price.");
        return wholeUnits ? cents / 100 : cents;
    }

    private SessionCreateOptions CheckoutOptions(CheckoutOrder order) => new()
    {
        Mode = "payment", AllowedPaymentMethodTypes = ["card"], ClientReferenceId = order.Id.ToString("N"),
        AdaptivePricing = new SessionAdaptivePricingOptions { Enabled = false },
        ManagedPayments = new SessionManagedPaymentsOptions { Enabled = false },
        SuccessUrl = Url("/payments/complete") + "?session_id={CHECKOUT_SESSION_ID}",
        CancelUrl = Url(order.AiCreditPack ? "/credits?payment=cancelled" : "/catalogue?payment=cancelled"),
        LineItems = [new SessionLineItemOptions
        {
            Quantity = 1,
            PriceData = new SessionLineItemPriceDataOptions
            {
                Currency = order.Currency.ToLowerInvariant(), UnitAmount = StripeAmount(order.AmountCents, order.Currency),
                ProductData = new SessionLineItemPriceDataProductDataOptions { Name = order.Title }
            }
        }],
        PaymentIntentData = order.AuthorAccount is null ? null : new SessionPaymentIntentDataOptions
        {
            ApplicationFeeAmount = StripeAmount(order.NumaCents, order.Currency),
            TransferData = new SessionPaymentIntentDataTransferDataOptions { Destination = order.AuthorAccount }
        }
    };

    internal static bool IsSessionId(string? sessionId, bool testMode)
    {
        var prefix = testMode ? "cs_test_" : "cs_live_";
        return sessionId is { Length: <= 240 } && sessionId.Length > prefix.Length &&
            sessionId.StartsWith(prefix, StringComparison.Ordinal) && sessionId.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
    }

    internal async Task<(string Status, bool Credits)?> ReconcileAsync(string sessionId, string? buyer,
        CancellationToken token, bool asyncFailure = false)
    {
        if (!IsSessionId(sessionId, TestMode)) return null;
        // The buyer can return only after we have stored the redirect session.
        // A signed webhook can arrive first and uses the order reference instead.
        var order = buyer == null ? null : await store.BuyerCheckoutAsync(buyer, sessionId, token);
        if (buyer != null && order == null) return null;
        var session = await new SessionService(Client()).GetAsync(sessionId, cancellationToken: token);
        if (session.Id != sessionId || !Guid.TryParseExact(session.ClientReferenceId, "N", out var orderId))
            return null;
        order ??= await store.CheckoutAsync(orderId, token);
        if (order == null || order.Id != orderId) return null;
        return (await RecordAsync(order, session, token, asyncFailure),order.AiCreditPack);
    }

    internal static string SessionStatus(CheckoutOrder order, Session session, bool testMode, bool asyncFailure = false)
    {
        if (!IsSessionId(session.Id, testMode) || session.Livemode == testMode ||
            session.Mode != "payment" || session.ClientReferenceId != order.Id.ToString("N") ||
            session.AmountTotal != StripeAmount(order.AmountCents, order.Currency) ||
            !string.Equals(session.Currency, order.Currency, StringComparison.OrdinalIgnoreCase) ||
            (order.SessionId is not null && order.SessionId != session.Id))
            throw new InvalidDataException("The Stripe session does not match the recorded order.");
        return (session.Status, session.PaymentStatus) switch
        {
            ("complete", "paid") when !string.IsNullOrWhiteSpace(session.PaymentIntentId) => "paid",
            ("complete", "unpaid") when asyncFailure => "expired",
            ("expired", "unpaid") => "expired",
            ("complete" or "open", "unpaid") => "pending",
            _ => throw new InvalidDataException("The Stripe session has an unexpected payment state.")
        };
    }

    private Task<string> RecordAsync(CheckoutOrder order, Session session, CancellationToken token, bool asyncFailure = false)
    {
        var status = SessionStatus(order, session, TestMode, asyncFailure);
        return order.AiCreditPack
            ? store.RecordCreditCheckoutAsync(order.Id, session.Id, status, session.PaymentIntentId, token)
            : store.RecordCheckoutSessionAsync(order.Id, session.Id, status, token, session.PaymentIntentId);
    }

    internal Event ParseWebhook(string body, string signature) => EventUtility.ConstructEvent(body, signature, webhookSecret,
        throwOnApiVersionMismatch: false);

    private string Url(string path) => new Uri(origin!, path).AbsoluteUri;

    private static Uri? PublicOrigin(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == "https" || uri.IsLoopback && uri.Scheme == "http") && uri.AbsolutePath == "/" &&
        string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment) ? uri : null;

    private static Uri HostedUrl(string? value, string host) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.Host == host && string.IsNullOrEmpty(uri.UserInfo) && uri.IsDefaultPort
        ? uri : throw new InvalidDataException("Stripe did not return a valid hosted page.");
}
