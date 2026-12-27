using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;

namespace Numa.Web.Services;

public static partial class AccountEndpoints
{
    private static bool ValidUsername(string name) =>
        name.Length is >= 2 and <= 32 && char.IsLetterOrDigit(name[0]) &&
        name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.');

    private static bool ProfileForm(HttpContext ctx) =>
        ctx.Request.Query["next"].ToString() is "tv" or "home" or "library" or "uploads";

    internal static IResult Profiles(HttpContext ctx, DeviceProfiles profiles)
    {
        ctx.Response.Headers.CacheControl = "private, no-store";
        var token = ctx.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(ctx);
        var state = profiles.Read(ctx);
        var fields = $"""
            <input type="hidden" name="{E(token.FormFieldName)}" value="{E(token.RequestToken ?? "")}">
            <input type="hidden" name="version" value="{state.Version:D}">
            """;
        var error = ctx.Request.Query["status"] == "expired" ? "Sign in again to add this profile." : null;
        var shortcut = HomeReader.TrustedTvAddress(ctx.RequestServices.GetRequiredService<IConfiguration>(), ctx.Request.Host.Host);
        return ProfilePicker.Show(state.Profiles.Select(p => p.Name).ToArray(), fields, DeviceProfiles.Target(ctx.Request),
            ctx.Request.Query["manage"] == "1", error, shortcut);
    }

    private static async Task<IResult> ChooseAsync(HttpContext ctx, DeviceProfiles profiles, PostgresReadingStore store,
        IWebHostEnvironment environment, IFormCollection form, bool forget)
    {
        var state = profiles.Read(ctx);
        var picker = "/profiles?next=" + DeviceProfiles.Target(ctx.Request);
        if (!Guid.TryParseExact(form["version"], "D", out var version) || version != state.Version ||
            !int.TryParse(form["profile"], out var index) || index < 0 || index >= state.Profiles.Length)
            return Results.LocalRedirect(picker);

        var selected = state.Profiles[index];
        if (forget)
        {
            profiles.Forget(ctx, selected.Id);
            if (ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) == selected.Id)
                await DeviceProfiles.SetGuestAsync(ctx, state.Guest);
            return Results.LocalRedirect(picker + (state.Profiles.Length > 1 ? "&manage=1" : ""));
        }

        // Validate the actual account on every switch. Device grants never
        // select deleted, locked, disallowed or administrator accounts.
        if (!profiles.Current(selected) || !AllowsAccount(selected.Id, environment) ||
            await store.AccountAsync(selected.Id, cancellationToken: ctx.RequestAborted) is not { } account ||
            account.LockedUntil > DateTimeOffset.UtcNow || await store.IsAdministratorAsync(selected.Id, ctx.RequestAborted))
        {
            profiles.Forget(ctx, selected.Id);
            return Results.LocalRedirect(picker + "&status=expired");
        }
        await SignIn(ctx, account.Id, account.Name, account.Country);
        return Results.LocalRedirect(Destination(ctx));
    }

    private static async Task<IResult> SignOutAsync(HttpContext ctx, DeviceProfiles? profiles)
    {
        if (profiles is not null && ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } id)
        {
            var state = profiles.Read(ctx);
            profiles.Forget(ctx, id);
            await DeviceProfiles.SetGuestAsync(ctx, state.Guest);
            return Results.LocalRedirect("/profiles");
        }
        await ctx.SignOutAsync(ReaderSetup.Scheme);
        return Results.LocalRedirect("/bookshelf");
    }

    private static IResult ProfileFormPage(string action, string next, string token, string password, string confirm,
        string countries, string error, string links)
    {
        var create = action == "register";
        var title = create ? "Add profile" : "Sign in";
        var intro = create ? "Choose a username and a password of at least 12 characters." :
            "Use your Numa username or email. This device will remember your profile.";
        return Results.Content($"""
            <!doctype html>
            <html lang="en"><head>
              <meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
              <meta name="theme-color" content="#000000"><title>{title} · Numa</title>
              <script src="/reader-text-size.js"></script>
              <link rel="stylesheet" href="/startup.css">
              <link rel="stylesheet" href="/app.css"><link rel="stylesheet" href="/navigation.css">
              <link rel="stylesheet" href="/startup-login.css"><script type="module" src="/navigation.js"></script>
            </head><body class="startup-login">
              <main>
                <dialog class="login-dialog" open closedby="none" aria-labelledby="account-title">
                  <header class="startup-brand">
                    <img class="brand-symbol" src="/images/corporate/numa-symbol.svg#on-dark" alt="" width="240" height="272">
                    <img class="brand-wordmark" src="/images/corporate/numa-wordmark.svg" alt="Numa" width="645" height="92">
                  </header>
                  <h1 id="account-title">{title}</h1>
                  <p class="login-intro">{intro}</p>
                  {error}
                  <form method="post" action="/account/{action}{next}" class="account-form">
                    {token}
                    <label>Username or email<input name="email" type="text" data-remote-start autocomplete="username" autocapitalize="none" spellcheck="false" maxlength="254" required></label>
                    {password}{confirm}{countries}
                    <button class="button button-primary" type="submit">{(create ? "Create profile" : "Sign in")}</button>
                  </form>
                  <footer class="login-links"><a href="/profiles{next}" data-remote-back>Profiles</a>{links}</footer>
                </dialog>
              </main>
            </body></html>
            """, "text/html; charset=utf-8");
    }
}
