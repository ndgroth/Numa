using Stripe;
using Stripe.Checkout;

namespace Numa.Web.Services;

public sealed class StripeMarketplace(IConfiguration configuration, IWebHostEnvironment environment, PostgresReadingStore store,
    BookCatalog catalog, TimeProvider clock)
{
    private readonly Uri? origin = PublicOrigin(configuration["Numa:Stripe:PublicBaseUrl"] ?? (environment.IsDevelopment() ? "http://127.0.0.1:5088" : ""));
    private readonly string? webhookSecret = configuration["Numa:Stripe:WebhookSecret"];
    private readonly StripeClient? stripe = CreateClient(configuration["Numa:Stripe:SecretKey"], environment.IsDevelopment());

    public bool TestMode => environment.IsDevelopment();
    public bool Enabled => configuration.GetValue("Numa:Stripe:Enabled", TestMode) && stripe is not null && origin is not null &&
        (TestMode ? store.SupportsTestPayments : environment.IsProduction() && store.SupportsLivePayments &&
            origin.Scheme == "https" && !origin.IsLoopback && !string.IsNullOrWhiteSpace(webhookSecret));
    internal bool WebhookEnabled => Enabled && !string.IsNullOrWhiteSpace(webhookSecret);
    public bool CreditsEnabled => Enabled && (TestMode
        ? origin!.IsLoopback && configuration.GetValue("Numa:Credits:AllowTestPayments", false)
        : configuration.GetValue("Numa:Credits:AllowLivePayments", false));

    private StripeClient Client() => Enabled ? stripe! : throw new InvalidOperationException("Payments are unavailable.");

    private static StripeClient? CreateClient(string? key, bool testMode)
    {
        var mode = testMode ? "test" : "live";
        return key is not null && (key.StartsWith($"sk_{mode}_", StringComparison.Ordinal) ||
            key.StartsWith($"rk_{mode}_", StringComparison.Ordinal)) ? new StripeClient(key) : null;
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
                Type = "express", Country = author.Country, Email = author.Email,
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

    internal async Task<Uri?> StartCheckoutAsync(string buyer, string bookId, CancellationToken token)
    {
        var book = catalog.Current(bookId);
        if (book.Metadata.PriceCents is not > 0 || !book.Metadata.CatalogueOnly || book.Metadata.IncludedWithAccount)
            throw new InvalidOperationException("This book cannot be purchased.");

        string? authorAccount = null;
        if (book.UploadStatus is not null)
        {
            authorAccount = await store.UploadSellerAsync(bookId, book.Book.Edition, book.Metadata.PriceCents.Value, token);
            if (authorAccount is null || !await ReadyAsync(authorAccount, token))
                throw new InvalidOperationException("Author payouts are unavailable.");
        }
        var sale = new BookSale(book.Metadata.PriceCents.Value, book.Metadata.Currency, authorAccount);
        return await StartOrderAsync(() => store.PrepareCheckoutAsync(buyer, bookId, book.Book.Title, sale, token),token);
    }

    internal Task<Uri?> StartCreditCheckoutAsync(string buyer, int cents, CancellationToken token)
    {
        if (!CreditsEnabled || !AiCreditAccess.Packs.Contains(cents))
            throw new InvalidOperationException("This credit pack is unavailable.");
        return StartOrderAsync(async () => await store.PrepareCreditCheckoutAsync(buyer,cents,token)
            ?? throw new AiCreditsException("Credit purchases are unavailable for this account."),token);
    }

    private async Task<Uri?> StartOrderAsync(Func<Task<CheckoutOrder?>> prepare, CancellationToken token)
    {
        var sessions = new SessionService(Client());
        var order = await prepare();
        if (order is null || order.Status == "paid") return null;
        if (order.SessionId is { } existing)
        {
            var session = await sessions.GetAsync(existing, cancellationToken: token);
            var status = await RecordAsync(order, session, token);
            if (status == "paid") return null;
            if (status == "pending") return HostedUrl(session.Url, "checkout.stripe.com");
            order = await prepare();
            if (order is null || order.Status == "paid") return null;
        }
        // Stripe keeps idempotency keys for at least 24 hours. An older unresolved
        // attempt must be reconciled using its webhook or in the Stripe dashboard.
        if (clock.GetUtcNow() - order.Created >= TimeSpan.FromHours(23))
            throw new InvalidOperationException("An earlier checkout is awaiting confirmation.");

        var created = await sessions.CreateAsync(CheckoutOptions(order),
            new RequestOptions { IdempotencyKey = $"numa-checkout-{order.Id:N}" }, token);
        await RecordAsync(order, created, token);
        return HostedUrl(created.Url, "checkout.stripe.com");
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
                Currency = order.Currency.ToLowerInvariant(), UnitAmount = order.AmountCents,
                ProductData = new SessionLineItemPriceDataProductDataOptions { Name = order.Title }
            }
        }],
        PaymentIntentData = order.AuthorAccount is null ? null : new SessionPaymentIntentDataOptions
        {
            ApplicationFeeAmount = order.NumaCents,
            TransferData = new SessionPaymentIntentDataTransferDataOptions { Destination = order.AuthorAccount }
        }
    };

    internal async Task<(string Status, bool Credits)?> ReconcileAsync(string sessionId, string? buyer, CancellationToken token)
    {
        var prefix = TestMode ? "cs_test_" : "cs_live_";
        if (sessionId.Length > 240 || !sessionId.StartsWith(prefix, StringComparison.Ordinal) || !sessionId.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            return null;
        var session = await new SessionService(Client()).GetAsync(sessionId, cancellationToken: token);
        if (!Guid.TryParseExact(session.ClientReferenceId, "N", out var orderId) ||
            await store.CheckoutAsync(orderId, token) is not { } order || (buyer is not null && buyer != order.Buyer))
            return null;
        return (await RecordAsync(order, session, token),order.AiCreditPack);
    }

    private async Task<string> RecordAsync(CheckoutOrder order, Session session, CancellationToken token)
    {
        if (session.Livemode == TestMode || session.Mode != "payment" || session.ClientReferenceId != order.Id.ToString("N") ||
            session.AmountTotal != order.AmountCents || !string.Equals(session.Currency, order.Currency, StringComparison.OrdinalIgnoreCase) ||
            (order.SessionId is not null && order.SessionId != session.Id))
            throw new InvalidDataException("The Stripe session does not match the recorded order.");
        var status = session is { Status: "complete", PaymentStatus: "paid" } ? "paid" :
            session is { Status: "expired", PaymentStatus: "unpaid" } ? "expired" : "pending";
        if (order.AiCreditPack)
            await store.RecordCreditCheckoutAsync(order.Id,session.Id,status,session.PaymentIntentId,token);
        else
            await store.RecordCheckoutSessionAsync(order.Id, session.Id, status, token);
        return status;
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
