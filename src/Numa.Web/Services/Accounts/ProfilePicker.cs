using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using Numa.Web.Icons;

namespace Numa.Web.Services;

internal static class ProfilePicker
{
    internal static string MusicScript(HttpContext context) => BrowsingMusic.ForPage(context) is { } source
        ? $"""<script src="/browsing-music.js" data-src="{HtmlEncoder.Default.Encode(source)}" fetchpriority="high"></script>"""
        : "";

    // Profile and account pages are served without the interactive reader.
    internal static readonly string Fullscreen = $"""
        <script type="module" src="/fullscreen.js"></script>
        <button type="button" class="fullscreen-toggle" data-fullscreen-toggle hidden
                aria-label="Enter full screen" aria-pressed="false" title="Enter full screen">
          <span data-fullscreen-enter>{Icon(ReaderIconName.Fullscreen)}</span>
          <span data-fullscreen-exit hidden>{Icon(ReaderIconName.ExitFullscreen)}</span>
        </button>
        <span class="fullscreen-status" data-fullscreen-status role="status"></span>
        """;

    private static string Icon(ReaderIconName name)
    {
        var asset = ReaderIcons.Get(name);
        return $"""<svg aria-hidden="true" viewBox="{asset.ViewBox}" width="1em" height="1em">{asset.Markup}</svg>""";
    }

    internal static IResult Show(HttpContext context, IReadOnlyList<string> names, string tokenField, string next,
        bool manage = false, string? error = null, string? trusted = null)
    {
        var destination = HtmlEncoder.Default.Encode(next);
        var title = manage ? "Manage profiles" : "Who’s reading?";
        var intro = manage
            ? """<p class="profile-intro">Choose a profile to remove it from this device. The account and saved readings will stay intact.</p>"""
            : "";
        var feedback = string.IsNullOrEmpty(error) ? "" :
            $"""<p class="feedback" role="alert">{HtmlEncoder.Default.Encode(error)}</p>""";
        var action = manage ? "forget" : "pick";
        var tiles = new StringBuilder();
        for (var index = 0; index < names.Count; index++)
        {
            var name = HtmlEncoder.Default.Encode(names[index]);
            var initials = HtmlEncoder.Default.Encode(Initials(names[index]));
            var start = index == 0 ? " data-remote-start" : "";
            var remove = manage ? """<span class="profile-remove">Remove</span>""" : "";
            tiles.Append($"""
                <button class="profile-tile{(manage ? " profile-forget" : "")}" type="submit"
                        name="profile" value="{index.ToString(CultureInfo.InvariantCulture)}"{start}>
                    <span class="profile-avatar" aria-hidden="true">{initials}</span>
                    <bdi class="profile-name">{name}</bdi>{remove}
                </button>
                """);
        }
        if (!manage)
        {
            tiles.Append($"""
                <a class="profile-tile profile-add" href="/account/register?next={destination}"{(names.Count == 0 ? " data-remote-start" : "")}>
                    <span class="profile-avatar" aria-hidden="true">
                        <svg viewBox="0 0 48 48"><path d="M24 8v32M8 24h32"/></svg>
                    </span>
                    <span class="profile-name">Add profile</span>
                </a>
                """);
        }
        var controls = manage
            ? $"""<a class="profile-done" data-remote-back href="/profiles?next={destination}">Done</a>"""
            : $"""<a class="profile-sign-in" href="/account/sign-in?next={destination}">Sign in</a>""";
        if (!manage && names.Count > 0)
            controls += $"""<a class="profile-manage" href="/profiles?manage=1&amp;next={destination}">Manage profiles</a>""";
        if (!manage && trusted is not null)
            controls += $"""<a href="{HtmlEncoder.Default.Encode(trusted)}" rel="noreferrer">Open trusted TV address</a>""";
        return Results.Content($"""
            <!doctype html>
            <html lang="en"><head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <meta name="theme-color" content="#000000">
              <title>{title} · Numa</title>
              {MusicScript(context)}
              <script src="/reader-text-size.js"></script>
              <link rel="stylesheet" href="/startup.css">
              <link rel="stylesheet" href="/numa.css"><link rel="stylesheet" href="/app.css">
              <link rel="stylesheet" href="/navigation.css">
              <link rel="stylesheet" href="/reading-status.css">
              <link rel="stylesheet" href="/startup-login.css">
              <script type="module" src="/navigation.js"></script><script type="module" src="/button-progress.js"></script>
              <script type="module" src="/reading-status.js"></script>
            </head><body class="startup-login">
              {Fullscreen}
              <button type="button" data-startup-music hidden>Play music</button>
              <main class="profile-picker" aria-labelledby="profiles-heading">
                <header class="startup-brand">
                  <img class="brand-symbol" src="/images/corporate/numa-symbol.svg#on-dark" alt="" width="240" height="272">
                  <img class="brand-wordmark" src="/images/corporate/numa-wordmark.svg" alt="Numa" width="645" height="92">
                </header>
                <h1 id="profiles-heading">{title}</h1>
                {intro}{feedback}
                <form class="profile-grid" method="post" action="/account/{action}?next={destination}">
                  {tokenField}{tiles}
                  <numa-reading-status data-submit-stage="{(manage ? "Removing profile…" : "Opening profile…")}"></numa-reading-status>
                </form>
                <footer class="profile-controls">{controls}</footer>
              </main>
            </body></html>
            """, "text/html; charset=utf-8");
    }

    private static string Initials(string name)
    {
        var parts = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "•";
        var first = StringInfo.GetNextTextElement(parts[0]);
        var last = parts.Length > 1 ? StringInfo.GetNextTextElement(parts[^1]) : "";
        return (first + last).ToUpperInvariant();
    }
}
