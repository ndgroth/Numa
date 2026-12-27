using System.Net.Mail;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using Numa.BookStudio;

namespace Numa.Web.Services;

public static partial class AccountEndpoints
{
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Default;
    private static string E(string value) => Encoder.Encode(value);
    private static readonly string DummyHash = new PasswordHasher<string>().HashPassword("dummy", "Numa-unused-password-1");

    public static void MapAccountEndpoints(this WebApplication app)
    {
        app.MapGet("/account/{action}", (string action, HttpContext ctx, IAntiforgery anti) =>
            action is "sign-in" or "register" or "sign-out" or "delete" ? Page(ctx, anti, action) : Results.NotFound());
        app.MapPost("/account/{action}", HandleAsync).RequireRateLimiting("account");
    }

    private static async Task<IResult> HandleAsync(string action, HttpContext ctx, IAntiforgery anti,
        PostgresReadingStore store, IPasswordHasher<string> hasher, ReaderLibrary library, IWebHostEnvironment environment)
    {
        if (action is not ("sign-in" or "register" or "sign-out" or "delete" or "pick" or "forget")) return Results.NotFound();
        try { await anti.ValidateRequestAsync(ctx); }
        catch (AntiforgeryValidationException) { return Results.BadRequest("The form expired. Reload the page and try again."); }
        var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
        var destination = Destination(ctx);
        var profiles = ctx.RequestServices.GetService<DeviceProfiles>();
        if (action is "pick" or "forget")
            return profiles is null ? Results.NotFound() :
                await ChooseAsync(ctx, profiles, store, environment, form, action == "forget");
        if (action == "sign-out")
        {
            return await SignOutAsync(ctx, profiles);
        }
        if (action == "delete")
        {
            var id = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!ctx.User.HasClaim("numa.account", "true") || id is null) return Results.Unauthorized();
            var account = await store.AccountAsync(id, cancellationToken: ctx.RequestAborted);
            if (account is null || account.LockedUntil > DateTimeOffset.UtcNow)
                return Page(ctx, anti, action, "Account confirmation is temporarily unavailable. Please try again later.");
            if (form["confirm"] != "DELETE") return Page(ctx, anti, action, "Enter your password and type DELETE to confirm.");
            var suppliedPassword = form["password"].ToString();
            if (suppliedPassword.Length > 128 || hasher.VerifyHashedPassword(id, account.PasswordHash, suppliedPassword) == PasswordVerificationResult.Failed)
            {
                await store.RecordAccountLoginAsync(id, false);
                return Page(ctx, anti, action, "Enter your password and type DELETE to confirm.");
            }
            var uploads = await store.MyUploadsAsync(id);
            await store.DeleteAccountAsync(id);
            var workspace = ctx.RequestServices.GetRequiredService<StudioWorkspace>();
            foreach (var upload in uploads)
            {
                try { await workspace.DeletePersonalProjectAsync(upload.Id); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    ctx.RequestServices.GetRequiredService<ILogger<StudioWorkspace>>()
                        .LogWarning(ex, "Unable to remove private workspace for {UploadId}.",upload.Id);
                }
            }
            return await SignOutAsync(ctx, profiles);
        }
        var email = form["email"].ToString().Trim().ToLowerInvariant();
        var password = form["password"].ToString();
        var profileForm = profiles is not null && ProfileForm(ctx);
        var username = profileForm && !email.Contains('@');
        if (email.Length is 0 or > 254 || !(username ? ValidUsername(email) : ValidEmail(email)) || password.Length is < 12 or > 128)
        {
            if (profileForm) return Page(ctx, anti, action, "Use a username of 2 to 32 letters, digits, dots, underscores or hyphens, or an email address. Passwords must have 12 to 128 characters.");
            return Page(ctx, anti, action, action == "register" ? "Enter a valid email and a password of 12 to 128 characters." : "Email or password is incorrect, or the account is temporarily locked.");
        }
        if (action == "register")
        {
            var signedIn = ctx.User.HasClaim("numa.account", "true");
            if (signedIn && !profileForm) return Results.LocalRedirect("/bookshelf");
            var name = profileForm ? form["email"].ToString().Trim().Split('@')[0] : form["name"].ToString().Trim();
            var country = form["country"].ToString();
            if (!ReaderCountries.All.Any(c => c.Code == country) || name.Length is 0 or > 80 ||
                !profileForm && (name.Length < 3 || !name.Contains(' ')))
                return Page(ctx, anti, action, "Enter your first and last name and select your country.");
            if (password != form["confirmPassword"].ToString()) return Page(ctx, anti, action, "The passwords do not match.");
            var guestId = signedIn ? null : ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var id = Guid.NewGuid().ToString("N");
            try { await store.CreateAccountAsync(id, name, email, country, hasher.HashPassword(id, password), guestId, library.Books().Select(b => b.Id).ToArray()); }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            { return Page(ctx, anti, action, "An account with these details already exists. Please sign in."); }
            profiles?.Remember(ctx, id, name, registered: guestId is not null);
            await SignIn(ctx, id, name, country);
            return Results.LocalRedirect(form["seller"] == "on" && ctx.RequestServices.GetRequiredService<StripeMarketplace>().Enabled
                ? "/uploads?payout=setup" : destination);
        }
        var found = await store.AccountAsync(email, byEmail: true, cancellationToken: ctx.RequestAborted);
        var verification = hasher.VerifyHashedPassword(found?.Id ?? "dummy", found?.PasswordHash ?? DummyHash, password);
        var correct = verification != PasswordVerificationResult.Failed;
        if (found is null || !AllowsAccount(found.Id, environment) ||
            !await store.RecordAccountLoginAsync(found.Id, correct) || !correct)
            return Page(ctx, anti, action, "Email or password is incorrect, or the account is temporarily locked.");
        if (profiles is not null && !await store.IsAdministratorAsync(found.Id, ctx.RequestAborted))
            profiles.Remember(ctx, found.Id, found.Name, registered: false);
        await SignIn(ctx, found.Id, found.Name, found.Country);
        return Results.LocalRedirect(destination);
    }

    internal static bool AllowsAccount(string id, IWebHostEnvironment environment) =>
        environment.IsDevelopment() || !id.StartsWith("numa-demo-reader-", StringComparison.Ordinal);

    private static string Destination(HttpContext context) => context.Request.Query["next"].ToString() switch
    {
        "catalogue" => "/catalogue", "uploads" => "/uploads", "home" => "/?open=1", "tv" => "/?tv=1&open=1", _ => "/bookshelf"
    };

    private static bool ValidEmail(string email)
    {
        try { return new MailAddress(email).Address.Equals(email, StringComparison.OrdinalIgnoreCase); }
        catch (FormatException) { return false; }
    }

    private static Task SignIn(HttpContext ctx, string id, string name, string country)
    {
        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Name, name),
            new Claim(ClaimTypes.Country, country), new Claim("numa.account", "true") };
        return ctx.SignInAsync(ReaderSetup.Scheme, new ClaimsPrincipal(new ClaimsIdentity(claims, ReaderSetup.Scheme)),
            new AuthenticationProperties { IsPersistent = true, AllowRefresh = true });
    }

    private static IResult Page(HttpContext ctx, IAntiforgery anti, string action, string? error = null)
    {
        if ((action is "sign-out" or "delete") && !ctx.User.HasClaim("numa.account", "true")) return Results.LocalRedirect("/bookshelf");
        var token = anti.GetAndStoreTokens(ctx);
        var tokenField = $"<input type=\"hidden\" name=\"{E(token.FormFieldName)}\" value=\"{E(token.RequestToken ?? "")}\">";
        var title = action switch { "register" => "Create your account", "sign-in" => "Sign in", "sign-out" => "Sign out", _ => "Delete your account" };
        var errorHtml = error is null ? "" : $"<p class=\"feedback\" role=\"alert\">{E(error)}</p>";
        var name = action == "register" ? "<label>First and last name<input name=\"name\" autocomplete=\"name\" required maxlength=\"80\"></label>" : "";
        var email = action is "register" or "sign-in" ? "<label>Email<input name=\"email\" type=\"email\" autocomplete=\"email\" required maxlength=\"254\"></label>" : "";
        var password = action is "register" or "sign-in" or "delete" ? $"<label>Password<input name=\"password\" type=\"password\" autocomplete=\"{(action == "register" ? "new-password" : "current-password")}\" required minlength=\"12\" maxlength=\"128\"></label>" : "";
        var confirm = action == "register" ? "<label>Confirm password<input name=\"confirmPassword\" type=\"password\" autocomplete=\"new-password\" required minlength=\"12\" maxlength=\"128\"></label>" : "";
        var seller = action == "register" && ctx.RequestServices.GetRequiredService<StripeMarketplace>().Enabled
            ? "<label class=\"account-seller\"><input type=\"checkbox\" name=\"seller\"> Set up author payouts after registration</label>" : "";
        var countries = action == "register" ? "<label>Country<select name=\"country\" required><option value=\"\">Choose your country</option>" +
            string.Concat(ReaderCountries.All.Select(c => $"<option value=\"{E(c.Code)}\"{(c.Code == "FR" ? " selected" : "")}>{E(c.Name)}</option>")) + "</select></label>" : "";
        var warning = action == "delete" ? "<p>Deleting your account permanently removes your readings, favourites, ratings, reviews and private uploads. Approved books stay in the catalogue with their published author credit.</p><label>Type DELETE to confirm<input name=\"confirm\" required autocomplete=\"off\"></label>" : "";
        var target = ctx.Request.Query["next"].ToString();
        var next = target is "catalogue" or "uploads" or "home" or "tv" or "library" ? $"?next={target}" : "";
        var links = action switch { "sign-in" => $"<a href=\"/account/register{next}\">Create an account</a>", "register" => $"<a href=\"/account/sign-in{next}\">Already registered? Sign in</a>", _ => "" };
        if (action is "sign-in" or "register" && ProfileForm(ctx) && ctx.RequestServices.GetService<DeviceProfiles>() is not null)
            return ProfileFormPage(action, next, tokenField, password, confirm, countries, errorHtml, links);
        return Results.Content($"""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="theme-color" content="#F7F9FC"><title>{E(title)} · Numa</title>
            <script src="/reader-text-size.js"></script><link rel="stylesheet" href="/app.css">
            <link rel="stylesheet" href="/navigation.css"><script type="module" src="/navigation.js"></script>
            <link rel="stylesheet" href="/backdrop.css"><script defer src="/teaser-video.js"></script><script type="module" src="/backdrop.js"></script></head>
            <body><main class="account-page"><a href="/bookshelf" data-remote-back>← Back to Numa</a><h1>{E(title)}</h1>{errorHtml}
            <form method="post" action="/account/{E(action)}{next}" class="account-form">{tokenField}{name}{email}{countries}{password}{confirm}{seller}{warning}
            <button type="submit" class="button button-primary">{E(title)}</button></form>{links}</main><numa-backdrop></numa-backdrop></body></html>
            """, "text/html; charset=utf-8");
    }
}
