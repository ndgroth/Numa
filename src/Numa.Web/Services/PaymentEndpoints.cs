using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Stripe;
using Stripe.Checkout;

namespace Numa.Web.Services;

internal static class PaymentEndpoints
{
    internal static void MapPayments(this WebApplication app)
    {
        app.MapPost("/payments/checkout", CheckoutAsync).RequireRateLimiting("account");
        app.MapPost("/payments/credits", CreditCheckoutAsync).RequireRateLimiting("account");
        app.MapPost("/payments/seller/{operation}", SellerAsync).RequireRateLimiting("account");
        app.MapGet("/payments/complete", CompleteAsync).RequireRateLimiting("account");
        app.MapPost("/payments/stripe-webhook", WebhookAsync);
    }

    private static string? AccountId(HttpContext context) => context.User.HasClaim("numa.account", "true")
        ? context.User.FindFirstValue(ClaimTypes.NameIdentifier) : null;

    private static async Task<IResult> CreditCheckoutAsync(HttpContext context, IAntiforgery antiforgery, StripeMarketplace payments,
        ILogger<StripeMarketplace> log, CancellationToken token)
    {
        if (!payments.CreditsEnabled) return Results.LocalRedirect("/credits?payment=unavailable");
        if (AccountId(context) is not { } buyer) return Results.LocalRedirect("/account/sign-in");
        if (payments.TestMode && context.Connection.RemoteIpAddress is { } address && !System.Net.IPAddress.IsLoopback(address))
            return Results.NotFound();
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            var form = await context.Request.ReadFormAsync(token);
            if (!int.TryParse(form["cents"], out var cents)) return Results.BadRequest("Choose a credit pack.");
            var url = await payments.StartCreditCheckoutAsync(buyer,cents,token);
            return url is null ? Results.LocalRedirect("/credits?payment=complete") : Results.Redirect(url.AbsoluteUri);
        }
        catch (AntiforgeryValidationException) { return Results.BadRequest("Reload AI credits and try again."); }
        catch (Exception ex) when (ex is StripeException or InvalidOperationException or InvalidDataException or AiCreditsException)
        {
            LogUnavailable(log,"credit checkout",ex);
            return Results.LocalRedirect("/credits?payment=unavailable");
        }
    }

    private static async Task<IResult> CheckoutAsync(HttpContext context, IAntiforgery antiforgery, StripeMarketplace payments,
        ILogger<StripeMarketplace> log, CancellationToken token)
    {
        if (!payments.Enabled) return Results.LocalRedirect("/catalogue?payment=unavailable");
        if (AccountId(context) is not { } buyer) return Results.LocalRedirect("/account/sign-in?next=catalogue");
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            var book = (await context.Request.ReadFormAsync(token))["book"].ToString();
            var checkout = await payments.StartCheckoutAsync(buyer, book, token);
            return checkout is null ? Results.LocalRedirect("/bookshelf") : Results.Redirect(checkout.AbsoluteUri);
        }
        catch (AntiforgeryValidationException) { return Results.BadRequest("Reload the catalogue and try again."); }
        catch (Exception ex) when (ex is StripeException or InvalidOperationException or InvalidDataException or KeyNotFoundException)
        {
            LogUnavailable(log, "checkout", ex);
            return Results.LocalRedirect("/catalogue?payment=unavailable");
        }
    }

    private static async Task<IResult> SellerAsync(string operation, HttpContext context, IAntiforgery antiforgery,
        StripeMarketplace payments, PostgresReadingStore store, ILogger<StripeMarketplace> log, CancellationToken token)
    {
        if (operation is not ("setup" or "dashboard")) return Results.NotFound();
        if (!payments.Enabled) return Results.LocalRedirect("/uploads?payout=unavailable");
        if (AccountId(context) is not { } owner || await store.AccountAsync(owner) is not { } author)
            return Results.LocalRedirect("/account/sign-in?next=uploads");
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            var url = operation == "setup" ? await payments.OnboardAsync(author, token) : await payments.SellerDashboardAsync(owner, token);
            return Results.Redirect(url.AbsoluteUri);
        }
        catch (AntiforgeryValidationException) { return Results.BadRequest("Reload My uploads and try again."); }
        catch (Exception ex) when (ex is StripeException or InvalidOperationException or InvalidDataException)
        {
            LogUnavailable(log, "seller setup", ex);
            return Results.LocalRedirect("/uploads?payout=unavailable");
        }
    }

    private static async Task<IResult> CompleteAsync(string session_id, HttpContext context, StripeMarketplace payments,
        ILogger<StripeMarketplace> log, CancellationToken token)
    {
        if (!payments.Enabled) return Results.LocalRedirect("/catalogue?payment=unavailable");
        if (AccountId(context) is not { } buyer) return Results.LocalRedirect("/account/sign-in?next=catalogue");
        try
        {
            var result = await payments.ReconcileAsync(session_id,buyer,token);
            var page = result?.Credits == true ? "/credits" : "/catalogue";
            var status = result?.Status switch { "paid" => "complete", "pending" => "pending", _ => "unavailable" };
            return Results.LocalRedirect($"{page}?payment={status}");
        }
        catch (Exception ex) when (ex is StripeException or InvalidDataException)
        {
            LogUnavailable(log, "checkout confirmation", ex);
            return Results.LocalRedirect("/catalogue?payment=unavailable");
        }
    }

    private static async Task<IResult> WebhookAsync(HttpContext context, StripeMarketplace payments, PostgresReadingStore store,
        CancellationToken token)
    {
        if (!payments.WebhookEnabled) return Results.NotFound();
        const int limit = 256 * 1024;
        if (context.Request.ContentLength > limit) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = limit;
        using var body = new StreamReader(context.Request.Body);
        Stripe.Event delivery;
        try { delivery = payments.ParseWebhook(await body.ReadToEndAsync(token), context.Request.Headers["Stripe-Signature"].ToString()); }
        catch (StripeException) { return Results.BadRequest(); }
        if (delivery.Livemode == payments.TestMode || delivery.Account is not null) return Results.Ok();
        if (delivery.Data.Object is Session session && delivery.Type is "checkout.session.completed" or "checkout.session.expired")
            await payments.ReconcileAsync(session.Id, buyer: null, token);
        switch (delivery.Type, delivery.Data.Object)
        {
            case ("charge.refunded", Charge { PaymentIntentId: { Length: > 0 } payment } charge):
                await store.RecordCreditReversalAsync(payment,charge.AmountRefunded,disputed:false,token);
                break;
            case ("charge.dispute.created", Dispute { PaymentIntentId: { Length: > 0 } payment }):
                await store.RecordCreditReversalAsync(payment,0,disputed:true,token);
                break;
        }
        return Results.Ok();
    }

    private static void LogUnavailable(ILogger<StripeMarketplace> log, string operation, Exception error) =>
        log.LogWarning("Stripe {Operation} unavailable ({ErrorType}, {ProviderCode}).", operation, error.GetType().Name,
            (error as StripeException)?.StripeError?.Code);
}
