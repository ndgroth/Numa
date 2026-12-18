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
    internal static void MapPersonalUploads(this WebApplication app) =>
        app.MapPost("/uploads/pdf", ImportAsync).RequireRateLimiting("account");

    private static async Task<IResult> ImportAsync(HttpContext context, IAntiforgery anti,
        PostgresReadingStore store, StudioWorkspace workspace, ILogger<UploadProcessor> log, CancellationToken token)
    {
        var owner = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (owner is null || !context.User.HasClaim("numa.account","true") || await store.AccountAsync(owner) is not { } account)
            return Results.LocalRedirect("/account/sign-in");

        var size = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (size is { IsReadOnly:false }) size.MaxRequestBodySize = MultipartLimit;
        if (!context.Request.HasFormContentType || context.Request.ContentLength > MultipartLimit)
            return Results.LocalRedirect("/uploads?result=invalid");
        try
        {
            var form = await context.Request.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = MultipartLimit },token);
            await anti.ValidateRequestAsync(context);
            var artwork = form.Files.GetFile("artwork");
            var cast = form.Files.GetFile("castPackage");
            if (form.Files.GetFile("pdf") is not { } pdf || form.Files.Count != 1 + (artwork is null ? 0 : 1) + (cast is null ? 0 : 1))
                return Results.LocalRedirect("/uploads?result=invalid");
            var title = form["title"].ToString().Trim();
            var author = form["author"].ToString().Trim();
            if (title.Length > 200 || author.Length > 160) return Results.LocalRedirect("/uploads?result=invalid");
            if (!BookSale.TryUploadPrice(form["aiLimit"].ToString(),out var limit) ||
                limit is < 100 or > AiCreditAccess.MaximumImportLimitCents)
                return Results.LocalRedirect("/uploads?result=limit");
            if (await store.AvailableAiCreditsAsync(owner,token) == 0)
                return Results.LocalRedirect("/uploads?result=credits");
            CastSeed? seed = null;
            if (form["previous"].ToString() is { Length: > 0 } previous)
            {
                if (!Guid.TryParse(previous, out var priorId) ||
                    !(await store.MyUploadsAsync(owner)).Any(u => u.Id == priorId && u.OwnerId == owner &&
                        u.Status is "private" or "pending" or "declined" or "approved"))
                    return Results.LocalRedirect("/uploads?result=invalid");
                seed = workspace.PreviousCast(priorId);
            }
            var project = await workspace.ImportAsync(pdf,token,useOcr:true,previousCast:seed,artwork:artwork,castPackage:cast);
            try
            {
                var source = workspace.Source(project.Id);
                if (title.Length == 0) title = FirstValue(200,source.DocumentTitle,project.Title,"Untitled");
                if (author.Length == 0) author = FirstValue(160,source.DocumentAuthor,account.Name);
                await workspace.SaveSetupAsync(project.Id,title,author,$"upload-{project.Id:N}",project.Edition,"","");
                var folder = workspace.Folder(project.Id);
                var inputHash = source.Sha256;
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
        catch (Exception ex) when (ex is InvalidDataException or FormatException or ArgumentException or BadHttpRequestException)
        {
            return Results.LocalRedirect("/uploads?result=invalid");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Could not import a personal PDF.");
            return Results.LocalRedirect("/uploads?result=failed");
        }
    }

    private static string FirstValue(int limit, params string?[] values)
    {
        var value = values.First(s => !string.IsNullOrWhiteSpace(s))!.Trim();
        return value[..Math.Min(value.Length,limit)];
    }
}
