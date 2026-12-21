using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Numa.BookStudio;

namespace Numa.Web.Services;

internal static class UploadEndpoints
{
    private const long MultipartLimit = 513L * 1024 * 1024 + ApprovedArtwork.MaximumUploadBytes + CastPackage.MaximumUploadBytes;
    internal static void MapPersonalUploads(this WebApplication app)
    {
        app.MapPost("/uploads/pdf", ImportAsync).RequireRateLimiting("account");
        app.MapPost("/uploads/books/{provider}/{bookId}", ImportAsync).RequireRateLimiting("account");
    }

    private static async Task<IResult> ImportAsync(HttpContext context, IAntiforgery anti,
        PostgresReadingStore store, StudioWorkspace workspace, FreeBookCatalogue catalogue,
        ILogger<UploadProcessor> log, CancellationToken token)
    {
        var owner = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (owner is null || !context.User.HasClaim("numa.account","true") ||
            await store.AccountAsync(owner, cancellationToken: token) is not { } account)
            return Results.LocalRedirect("/account/sign-in");

        var online = context.Request.RouteValues.TryGetValue("provider", out var provider);
        var maxBytes = online ? 8192 : MultipartLimit;
        IResult Problem(string reason) => Results.LocalRedirect($"/uploads?result={reason}" + (online ? "&source=books" : ""));
        var size = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (size is { IsReadOnly:false }) size.MaxRequestBodySize = maxBytes;
        if (!context.Request.HasFormContentType || context.Request.ContentLength > maxBytes)
            return Problem(online ? "edition" : "invalid");
        try
        {
            var form = await context.Request.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = maxBytes },token);
            await anti.ValidateRequestAsync(context);
            if (!BookSale.TryUploadPrice(form["aiLimit"].ToString(),out var limit) ||
                limit is < 100 or > AiCreditAccess.MaximumImportLimitCents)
                return Problem("limit");
            if (await store.AvailableAiCreditsAsync(owner,token) == 0)
                return Problem("credits");

            StudioProject project;
            string? workKey = null;
            string title, author;
            if (online)
            {
                if (provider is not string sourceName || context.Request.RouteValues["bookId"] is not string id || form.Files.Count != 0)
                    return Problem("edition");
                var (book, bytes) = await catalogue.DownloadAsync(sourceName, id, token);
                title = book.Title;
                author = book.Author;
                workKey = book.WorkKey;
                project = await workspace.ImportPublicTextAsync(bytes, book.FileName, title, author, token, book.IsGutenberg);
            }
            else
            {
                var artwork = form.Files.GetFile("artwork");
                var cast = form.Files.GetFile("castPackage");
                if (form.Files.GetFile("pdf") is not { } pdf || form.Files.Count != 1 + (artwork is null ? 0 : 1) + (cast is null ? 0 : 1))
                    return Problem("invalid");
                title = form["title"].ToString().Trim();
                author = form["author"].ToString().Trim();
                if (title.Length > 200 || author.Length > 160) return Problem("invalid");
                CastSeed? seed = null;
                if (form["previous"].ToString() is { Length: > 0 } previous)
                {
                    if (!Guid.TryParse(previous, out var priorId) ||
                        !(await store.MyUploadsAsync(owner, token)).Any(u => u.Id == priorId && u.OwnerId == owner &&
                            u.Status is "private" or "pending" or "declined" or "approved"))
                        return Problem("invalid");
                    seed = workspace.PreviousCast(priorId);
                }
                project = await workspace.ImportAsync(pdf,token,useOcr:true,previousCast:seed,artwork:artwork,castPackage:cast);
            }
            try
            {
                var source = workspace.Source(project.Id);
                if (title.Length == 0) title = FirstValue(200,source.DocumentTitle,project.Title,"Untitled");
                if (author.Length == 0) author = FirstValue(160,source.DocumentAuthor,account.Name);
                await workspace.SaveSetupAsync(project.Id,title,author,$"upload-{project.Id:N}",project.Edition,"","");
                var folder = workspace.Folder(project.Id);
                // Different scans and releases of the same work share an import slot.
                // The exact file digest stays with the original in source.json.
                var inputHash = workKey is null ? source.Sha256 :
                    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"free-book:en:{workKey}")));
                if (project.HasApprovedArtwork)
                {
                    await using var savedArtwork = File.OpenRead(Path.Combine(folder, ApprovedArtwork.InputName));
                    var artworkHash = Convert.ToHexString(await SHA256.HashDataAsync(savedArtwork, token));
                    inputHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{source.Sha256}:{artworkHash}")));
                }
                if (project.CastDigest is { } digest)
                    inputHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{inputHash}:cast:{digest}")));
                if (!await store.RegisterUploadAsync(project.Id,owner,title,author,limit,inputHash,folder,token))
                {
                    await workspace.DeletePersonalProjectAsync(project.Id);
                    return Results.LocalRedirect("/uploads?result=duplicate");
                }
            }
            catch
            {
                // A failed connection may have lost the acknowledgement of a successful insert.
                if (!(await store.MyUploadsAsync(owner)).Any(u => u.Id == project.Id))
                {
                    await workspace.DeletePersonalProjectAsync(project.Id);
                    throw;
                }
            }
            return Results.LocalRedirect("/uploads?result=queued");
        }
        catch (AntiforgeryValidationException) { return Results.BadRequest("Reload the upload page and try again."); }
        catch (Exception ex) when (online && !token.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning(ex, "Unable to retrieve a free book.");
            return Problem("download");
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or ArgumentException or BadHttpRequestException)
        {
            return Problem(online ? "edition" : "invalid");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Could not import a personal manuscript.");
            return Problem("failed");
        }
    }

    private static string FirstValue(int limit, params string?[] values)
    {
        var value = values.First(s => !string.IsNullOrWhiteSpace(s))!.Trim();
        return value[..Math.Min(value.Length,limit)];
    }
}
