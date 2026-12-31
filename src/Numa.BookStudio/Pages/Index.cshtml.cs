using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Numa.Web.Services;

namespace Numa.BookStudio.Pages;

public sealed class IndexModel(StudioWorkspace workspace, PlaytestEdition playtest, PostgresReadingStore store) : PageModel
{
    public Numa.Web.Services.PublishedBook? Featured => playtest.Current;
    public string? FeaturedId => playtest.BookId;
    public async Task<bool> HasPackageReviewAsync() => store.CanPublishLocalPackage &&
        System.IO.File.Exists(StudioPublication.ReceiptPath(HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>())) &&
        await StudioPublication.CanPublishAsync(User, store);
    public async Task<IActionResult> OnGetCoverAsync(CancellationToken token)
    {
        if (Featured is not { } edition) return NotFound();
        var name = edition.Book.Cover;
        var types = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
        return types.TryGetContentType(name,out var type) &&
            await store.BookAssetAsync(edition.Book.Id,edition.Book.Edition,name,token) is { } bytes
            ? File(bytes,type) : NotFound();
    }
    public IEnumerable<StudioProject> Projects => workspace.Projects();
    public string? Error { get; private set; }
    public Guid? Imported { get; private set; }

    public async Task<IActionResult> OnPostAsync(IFormFile? manuscript, List<IFormFile> soundFiles, bool useOcr, string? operation,
        string? title, string? author, string? period, string? viewpoints, CancellationToken token, string? previous = null,
        IFormFile? artwork = null, IFormFile? castPackage = null, IFormFile? projectZip = null, string? projectFolder = null,
        IFormFile? worldZip = null)
    {
        if (operation is not (null or "review" or "build")) return BadRequest();
        try
        {
            CastSeed? seed = null;
            (Guid Project, string Draft)? revisionOf = null;
            string? oldTitle = null, oldAuthor = null, bookId = null, edition = null;
            if (!string.IsNullOrEmpty(previous))
            {
                if (Featured is { } primary && previous == "edition-" + primary.Digest)
                {
                    seed = CastSeed.From(primary);
                    (oldTitle,oldAuthor,bookId,edition) = (primary.Book.Title,primary.Metadata.Author ?? primary.Book.Author,
                        primary.Book.Id,primary.Book.Edition);
                }
                else if (previous.Split('/') is [var projectId, var revision] && Guid.TryParse(projectId,out var id))
                {
                    var original = workspace.Project(id);
                    revisionOf = (id, revision);
                    (oldTitle,oldAuthor,bookId,edition) = (original.Title,original.Author,original.BookId,original.Edition);
                    if (string.IsNullOrWhiteSpace(period)) period = original.Period;
                    if (string.IsNullOrWhiteSpace(viewpoints)) viewpoints = original.Viewpoints;
                }
                else throw new InvalidDataException("Refresh the manuscript list and select the earlier cast again.");
            }
            var project = await workspace.ImportAsync(manuscript, token, useOcr, soundFiles, seed, artwork, castPackage, projectZip, projectFolder, revisionOf, worldZip);
            Imported = project.Id;
            var source = workspace.Source(project.Id);
            var bookTitle = string.IsNullOrWhiteSpace(title) ? oldTitle ?? source.DocumentTitle ?? project.Title : title.Trim();
            var credit = string.IsNullOrWhiteSpace(author) ? (string.IsNullOrWhiteSpace(oldAuthor) ? source.DocumentAuthor ?? "Author not listed" : oldAuthor) : author.Trim();
            if (Featured is { } featured && featured.Book.Id == bookId && Version.TryParse(featured.Book.Edition, out var latest) &&
                (!Version.TryParse(edition, out var chosen) || latest > chosen)) edition = featured.Book.Edition;
            var next = Version.TryParse(edition, out var current) ? StudioWorkspace.NextEdition(current) : project.Edition;
            var setting = period?.Trim() ?? "";
            var cast = viewpoints?.Trim() ?? "";
            // Save the import first so a model configuration or queue failure can be retried from the manuscript.
            await workspace.SaveSetupAsync(project.Id, bookTitle, credit, bookId ?? project.BookId, next, setting, cast,
                keyScenesOnly: revisionOf is not null && project.KeyScenesOnly);
            if (operation != "review" && revisionOf is null)
                await workspace.GenerateAsync(project.Id, bookTitle, credit, bookId ?? project.BookId, next,
                    setting, cast, completeBook: true, automaticUpload: true);
            return RedirectToPage("/Project", new { id = project.Id });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or ArgumentException or
                                      InvalidOperationException or DbException or UnauthorizedAccessException)
        {
            Error = ex.Message;
            return Page();
        }
    }
}
