using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;

namespace Numa.Web.Services;

internal static class ReadingDiagnostics
{
    private const int BodyLimit = 12 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal const string Endpoint = "/_local/reading-diagnostics";
    private static readonly HashSet<string> Routes =
        ["shelf", "read", "together", "catalogue", "settings", "credits", "uploads", "administration", "account", "other"];
    private static readonly HashSet<string> Surfaces =
        ["read", "act", "explore", "journal", "opening", "menu", "appearance", "live-ai", "account-menu", "weather",
         "notes", "notebook", "people", "places", "possessions", "correspondence", "calendar", "discoveries",
         "gallery", "recap", "viewpoint", "review", "sharing", "dialog"];
    private static readonly HashSet<string> Controls =
        ["read", "act", "explore", "journal", "shelf", "catalogue", "settings", "credits", "uploads", "administration", "account",
         "together", "appearance", "live-ai", "account-menu", "weather", "notes", "notebook", "gallery", "recap", "viewpoint",
         "people", "places", "possessions", "correspondence", "calendar", "discoveries", "previous-page", "next-page", "reread",
         "choice-1", "choice-2", "choice-3", "choice-4", "viewpoint-choice", "story-request", "submit", "book-cover",
         "start-reading", "resume-reading", "alternate-start", "reading-list", "delete-reading", "confirm-delete",
         "book-details", "alternate-starts", "favorite",
         "bookmark", "reconsider", "resume-draft", "menu", "close", "focus", "fullscreen", "audio", "sound", "listen",
         "mode", "layout", "appearance-setting", "journal-timeline", "journal-bookmarks", "journal-paths", "journal-entry",
         "note-search", "note-save", "export", "sharing", "link", "expand", "button", "setting", "passage-reference"];
    private static readonly Dictionary<string, HashSet<string>> Targets = new()
    {
        ["click"] = Controls,
        ["change"] = Controls,
        ["view"] = Surfaces,
        ["open"] = Surfaces,
        ["close"] = Surfaces,
        ["route"] = Routes,
        ["navigation"] = ["initial", "reload", "back-forward", "interactive"],
        ["page"] = ["manual", "auto", "reread"],
        ["wait"] = ["ready", "turn-complete", "turn-interrupted", "long-task"],
        ["fault"] = ["script", "promise", "image", "media", "stylesheet", "script-load", "offline", "reconnect",
            "disconnected", "circuit", "startup-timeout"],
        ["lifecycle"] = ["online", "visible", "hidden", "pagehide", "recovered"]
    };

    internal static bool IsLocal(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address) &&
        context.Request.Host.Host is "127.0.0.1" or "localhost" or "[::1]" or "::1";

    private sealed record Observation(Guid Visit, Guid Document, int Seq, long At, string Route, Guid? Reading, int? Revision,
        string? Surface, string Kind, string Target, int? Ms, int? Line, int? Column);

    internal static void MapReadingDiagnostics(this WebApplication app, ReadingJournalLog journal)
    {
        app.MapPost(Endpoint, async (HttpContext context) =>
        {
            if (!IsLocal(context) || context.User.Identity?.IsAuthenticated != true ||
                context.Request.Headers["X-Numa-Diagnostics"] != "1") return Results.NotFound();
            var origin = context.Request.Headers.Origin.ToString();
            if (origin != $"{context.Request.Scheme}://{context.Request.Host}" ||
                !context.Request.HasJsonContentType()) return Results.BadRequest();
            if (context.Request.ContentLength is > BodyLimit) return Results.StatusCode(413);
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = BodyLimit;

            var token = context.RequestAborted;
            Observation[]? rows;
            try { rows = await JsonSerializer.DeserializeAsync<Observation[]>(context.Request.Body, Json, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // A navigation can cancel the last diagnostic batch from the old page.
                return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
            }
            catch (JsonException) { return Results.BadRequest(); }
            catch (BadHttpRequestException ex) { return Results.StatusCode(ex.StatusCode); }
            catch (IOException)
            {
                // A reset can interrupt the request body before RequestAborted is signalled.
                // Only discard the incomplete diagnostic batch.
                return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
            }
            if (rows is not { Length: > 0 and <= 32 } || rows.Any(row => !Valid(row))) return Results.BadRequest();
            return journal.WriteBatch("browser", rows) ? Results.NoContent() : Results.StatusCode(503);
        }).RequireRateLimiting("reading-diagnostics");

        static bool Valid(Observation? row) =>
            row is { Visit: var visit, Document: var document, Seq: > 0, At: > 0 and < 4_102_444_800_000,
                Revision: null or >= 0, Ms: null or >= 0 and <= 3_600_000, Line: null or >= 0, Column: null or >= 0,
                Kind: not null, Target: not null } &&
            visit != Guid.Empty && document != Guid.Empty && Routes.Contains(row.Route) &&
            (row.Surface is null || Surfaces.Contains(row.Surface)) &&
            Targets.TryGetValue(row.Kind, out var targets) && targets.Contains(row.Target);
    }

    internal static void UseReadingDiagnostics(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint() is not RouteEndpoint endpoint || !IsLocal(context) ||
                endpoint.RoutePattern.RawText is not { } route || route == Endpoint ||
                route == "/_blazor" || context.Request.Path.StartsWithSegments("/_framework"))
            {
                await next();
                return;
            }

            var started = Stopwatch.GetTimestamp();
            Guid? reading = Guid.TryParse(context.Request.RouteValues["id"]?.ToString(), out var id) ? id : null;
            using var activity = StoryMetrics.Start("http")?.SetTag("route", route).SetTag("reading", reading);
            if (int.TryParse(context.Request.RouteValues["revision"]?.ToString(), out var revision))
                activity?.SetTag("revision", revision);
            try
            {
                await next();
                var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (context.Response.StatusCode >= 400 || elapsed >= 250 ||
                    route is "/" or "/bookshelf" or "/read/{Id:guid}" or "/readings/{id:guid}/sound/{revision:int}")
                    activity?.SetTag("status", context.Response.StatusCode);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                activity?.SetTag("outcome", "disconnected");
                throw;
            }
            catch (Exception ex)
            {
                StoryMetrics.Fail(activity, ex);
                throw;
            }
        });
    }
}
