using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace Numa.Web.Services;

public static partial class AccountEndpoints
{
    private static async Task<IResult> HandleResetAsync(string action, HttpContext ctx, IAntiforgery anti,
        IFormCollection form, PostgresReadingStore store, IPasswordHasher<string> hasher, IWebHostEnvironment environment)
    {
        var delivery = ctx.RequestServices.GetRequiredService<PasswordResetDelivery>();
        if (!delivery.Available) return ResetPage(ctx, anti);
        var login = form["email"].ToString().Trim().ToLowerInvariant();
        var username = delivery.Local && ProfileForm(ctx) && ctx.RequestServices.GetService<DeviceProfiles>() is not null;
        if (!ValidLogin(login, username) || !delivery.Local && !PasswordResetDelivery.CanEmail(login))
            return ResetPage(ctx, anti, error: username ? "Enter your username or email." : "Enter your email address.");

        var worker = ctx.RequestServices.GetRequiredService<PasswordResetWorker>();
        if (action == "forgot-password")
            return worker.Request(login) ? ResetPage(ctx, anti, login) :
                ResetPage(ctx, anti, error: "Numa is busy. Please try again in a minute.");

        var password = form["password"].ToString();
        if (!ValidPassword(password))
            return ResetPage(ctx, anti, login, "Use a password of 12 to 128 characters.");
        if (password != form["confirmPassword"].ToString())
            return ResetPage(ctx, anti, login, "The passwords do not match.");
        var code = form["code"].ToString().Trim().ToUpperInvariant();
        const string invalid = "This code is incorrect or has expired. Check it or request a new one.";
        if (code.Length != 16) return ResetPage(ctx, anti, login, invalid);

        var account = await store.AccountAsync(login, byEmail: true, cancellationToken: ctx.RequestAborted);
        var hash = hasher.HashPassword(account?.Id ?? "dummy", password);
        if (account is null || !AllowsAccount(account.Id, environment) ||
            !await store.ResetPasswordAsync(account, code, hash, ctx.RequestAborted))
            return ResetPage(ctx, anti, login, invalid);

        ctx.RequestServices.GetService<DeviceProfiles>()?.Forget(ctx, account.Id);
        if (ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) == account.Id)
            await ctx.SignOutAsync(ReaderSetup.Scheme);
        await worker.NotifyAsync(account.Email);
        var next = NextQuery(ctx);
        return Results.LocalRedirect("/account/sign-in" + (next.Length == 0 ? "?" : next + "&") + "status=reset");
    }

    private static IResult ResetPage(HttpContext ctx, IAntiforgery anti, string? login = null, string? error = null)
    {
        ctx.Response.Headers.CacheControl = "private, no-store";
        var delivery = ctx.RequestServices.GetRequiredService<PasswordResetDelivery>();
        var profile = ProfileForm(ctx) && ctx.RequestServices.GetService<DeviceProfiles>() is not null;
        var next = NextQuery(ctx);
        var links = $"<a href=\"/account/sign-in{next}\" data-remote-back>Back to sign in</a>";
        const string title = "Reset password";
        string intro;
        var body = "";
        if (!delivery.Available)
        {
            intro = "Password recovery is unavailable. Contact your Numa administrator for help.";
        }
        else if (login is null)
        {
            intro = delivery.Local
                ? "You’ll find your one-time code on the PC running Numa."
                : "We’ll send a one-time code to your account email.";
            if (profile && !delivery.Local) intro += " If you only have a username, contact your Numa administrator.";
            body = Form(ctx, anti, "forgot-password", LoginField(profile && delivery.Local), "Get reset code", error);
        }
        else
        {
            intro = delivery.Local
                ? @"If the account exists, look in Numa’s local\credentials folder on the PC. The code expires in 15 minutes."
                : "If the account exists, check your email for a code. It expires in 15 minutes.";
            var fields = $"""
                <input type="hidden" name="email" autocomplete="username" value="{E(login)}">
                <label>Reset code<input name="code" data-remote-start autocomplete="one-time-code" spellcheck="false" autocapitalize="characters" maxlength="16" required></label>
                {PasswordField(true, "New password (12–128 characters)")}{ConfirmField}
                """;
            if (delivery.Local) body = $"""<code class="reset-file">{E(PasswordResetDelivery.FileName(login))}</code>""";
            body += Form(ctx, anti, "reset-password", fields, "Reset password", error);
            links += $"<a href=\"/account/forgot-password{next}\">Request a new code</a>";
        }
        return profile ? ProfileFormPage(ctx, title, intro, body, links) :
            AccountPage(ctx, title, $"<p class=\"reset-intro\">{E(intro)}</p>{body}", $"<div class=\"reset-links\">{links}</div>");
    }
}
