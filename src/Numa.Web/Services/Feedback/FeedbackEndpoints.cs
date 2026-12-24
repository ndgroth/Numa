using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;

namespace Numa.Web.Services;

internal static class FeedbackEndpoints
{
    internal static void MapExperienceFeedback(this WebApplication app) =>
        app.MapPost("/feedback", SaveAsync).RequireRateLimiting("feedback");

    private static async Task<IResult> SaveAsync(HttpContext context, IAntiforgery antiforgery, PostgresReadingStore store,
        CancellationToken token)
    {
        const int limit = 64 * 1024;
        if (!context.Request.HasFormContentType || context.Request.ContentLength > limit) return Results.BadRequest();
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = limit;
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            var form = await context.Request.ReadFormAsync(token);
            var feedback = ExperienceFeedback.Parse(form["id"].ToString(), form["category"].ToString(),
                form["rating"].ToString(), form["message"].ToString(), form["replyEmail"].ToString(),
                form["importTopic"].ToString());
            if (feedback is null) return Results.BadRequest();
            await store.SaveExperienceFeedbackAsync(feedback, token);
            return Results.NoContent();
        }
        catch (Exception ex) when (ex is AntiforgeryValidationException or InvalidDataException or BadHttpRequestException)
        {
            return Results.BadRequest();
        }
    }
}
