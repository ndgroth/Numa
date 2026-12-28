using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio.Pages;

public sealed class ProjectModel(StudioWorkspace workspace, PostgresReadingStore store, PlaytestEdition playtest) : PageModel
{
    public Task<bool> CanPublishAsync() => StudioPublication.CanPublishAsync(User, store);
    public StudioProject Book { get; private set; } = null!;
    public StudioStatus Status { get; private set; } = null!;
    public StudioDraft? Draft { get; private set; }
    public EditionPlaytestReport? Playtest { get; private set; }
    internal ImprovementPlan? Improvements => StudioWorkspace.ImprovementFor(Book,Draft,Playtest);
    internal PublicationReadiness.Summary? Publication => PublicationReadiness.Summarize(Book, Playtest);
    internal ShelfComparison? Shelf { get; private set; }
    public string? ResumeToken { get; private set; }
    public ImportedBook Source { get; private set; } = null!;
    internal BookProjectReceipt? ProjectImport { get; private set; }
    internal TeaserSequence? Teasers { get; private set; }
    internal SourceRevision? Revision { get; private set; }
    internal CastRelationshipReport? Relationships { get; private set; }
    public string? Error { get; private set; }
    public int ScenePage { get; private set; }
    public string? Role { get; private set; }
    public IReadOnlyList<AdaptedScene> Scenes { get; private set; } = [];
    internal RecordingInventory Recordings => workspace.Recordings(Book);
    public IActionResult OnGet(Guid id, int scenePage = 1, string? role = null)
    {
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json"))) return NotFound();
        Book = workspace.Project(id); Source = workspace.Source(id); Status = workspace.Status(id);
        ProjectImport = workspace.ProjectImport(id);
        Teasers = TeaserSequence.Read(workspace.Folder(id));
        Revision = workspace.Revision(id);
        Relationships = workspace.Relationships(id);
        if (Book.Draft != null) Draft = workspace.Draft(Book);
        ResumeToken = workspace.ResumeToken(Book, Source, Draft, Status);
        try { Playtest = workspace.PlaytestReport(Book); }
        catch (Exception ex) when (StudioEditionCache.IsPackageError(ex))
        {
            Playtest = null;
            Error ??= "Could not verify the saved playtest. Rebuild the saved draft to review it again.";
        }
        Role = role;
        Scenes = (Draft?.Scenes ?? []).Where(s => string.IsNullOrEmpty(role) || s.Viewpoint == role).OrderBy(s => s.Order).ToList();
        ScenePage = Math.Clamp(scenePage, 1, Math.Max(1, (Scenes.Count + 9) / 10));
        return Page();
    }
    public IActionResult OnGetProgress(Guid id) => new JsonResult(workspace.Status(id));

    public IActionResult OnGetRecording(Guid id, Guid revision, string? name)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        if (!ModelState.IsValid || string.IsNullOrEmpty(name) ||
            !System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json"))) return NotFound();
        var project = workspace.Project(id);
        if (project.Id != id || project.SoundRevision != revision ||
            workspace.RecordingPath(project, name) is not { } path || StoryRecording.MediaType(name) is not { } type)
            return NotFound();
        using var recording = System.IO.File.OpenRead(path);
        if (!StoryRecording.IsAudio(recording, name)) return NotFound();
        return new PhysicalFileResult(path, type) { EnableRangeProcessing = true };
    }

    public IActionResult OnPostRecordingPlan(Guid id, Guid? expectedSounds, string? expectedBuild,
        List<string> recordingNames, List<long> recordingSizes, List<string> removeSoundFiles)
    {
        Response.Headers.CacheControl = "private, no-store";
        if (!ModelState.IsValid || recordingNames.Count != recordingSizes.Count ||
            recordingNames.Any(string.IsNullOrWhiteSpace)) return BadRequest();
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json"))) return NotFound();
        var project = workspace.Project(id);
        if (project.Id != id) return NotFound();
        try
        {
            StudioWorkspace.CheckSoundRevision(project, expectedSounds, expectedBuild);
            var plan = workspace.Recordings(project).Plan(recordingNames.Zip(recordingSizes).ToArray(), removeSoundFiles);
            return new JsonResult(new { plan.Changes, plan.Usage });
        }
        catch (InvalidOperationException ex) { return StatusCode(409, new { error = ex.Message }); }
        catch (InvalidDataException ex) { return BadRequest(new { error = ex.Message }); }
    }
    public IActionResult OnGetPdf(Guid id)
    {
        var path = Path.Combine(workspace.Folder(id), "original.pdf");
        return System.IO.File.Exists(path) ? new PhysicalFileResult(path, "application/pdf") { EnableRangeProcessing = true } : NotFound();
    }
    public IActionResult OnGetOriginal(Guid id)
    {
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json"))) return NotFound();
        var source = workspace.Source(id);
        var extension = Path.GetExtension(source.FileName).ToLowerInvariant();
        var type = extension switch
        {
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".md" => "text/markdown; charset=utf-8",
            _ => null
        };
        var path = Path.Combine(workspace.Folder(id), "original" + extension);
        return type is not null && System.IO.File.Exists(path) ? PhysicalFile(path, type, source.FileName) : NotFound();
    }

    public IActionResult OnGetReference(Guid id, string? document)
    {
        var reference = workspace.ProjectImport(id)?.References.FirstOrDefault(item => item.Path == document);
        if (reference is null) return NotFound();
        BookProjectFiles.CheckPath(reference.Path);
        var path = Path.Combine(workspace.Folder(id), "project-input", reference.Path);
        return System.IO.File.Exists(path) ? PhysicalFile(path, "text/plain; charset=utf-8") : NotFound();
    }
    public IActionResult OnGetDraft(Guid id)
    {
        var p = workspace.Project(id);
        return p.Draft is null ? NotFound() : PhysicalFile(workspace.DraftPath(p), "application/json", $"{p.BookId}-draft.json");
    }
    public IActionResult OnGetExport(Guid id)
    {
        var p = workspace.Project(id);
        if (p.Build is null) return NotFound();
        var directory = workspace.BuildPath(p);
        var bytes = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(bytes, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetRelativePath(directory, file).Replace(Path.DirectorySeparatorChar, '/');
                if (name.StartsWith("authoring/", StringComparison.Ordinal)) continue;
                using var contents = System.IO.File.OpenRead(file);
                using var entry = zip.CreateEntry(name).Open();
                contents.CopyTo(entry);
            }
        }
        bytes.Position = 0;
        return File(bytes, "application/zip", $"{p.BookId}-{p.Edition}.zip");
    }
    public Task<IActionResult> OnPostCompleteAsync(Guid id, string title, string author, string bookId, string edition, string? period,
        string? viewpoints, string? sections, bool keyScenesOnly,string[]? themeDisciplines=null) =>
        Change(id, () => workspace.GenerateAsync(id, title ?? "", author ?? "", bookId ?? "", edition ?? "", period ?? "",
            viewpoints ?? "", sections ?? "", keyScenesOnly, completeBook: true,themeDisciplines:themeDisciplines ?? []));
    public Task<IActionResult> OnPostGenerateAsync(Guid id, string title, string author, string bookId, string edition, string? period,
        string? viewpoints, string? sections, bool keyScenesOnly,string[]? themeDisciplines=null) =>
        Change(id, () => workspace.GenerateAsync(id, title ?? "", author ?? "", bookId ?? "", edition ?? "", period ?? "",
            viewpoints ?? "", sections ?? "", keyScenesOnly,themeDisciplines:themeDisciplines ?? []));
    public Task<IActionResult> OnPostSaveAsync(Guid id, string title, string author, string bookId, string edition, string? period,
        string? viewpoints, string? sections, bool keyScenesOnly,string[]? themeDisciplines=null) =>
        Change(id, () => workspace.SaveSetupAsync(id, title ?? "", author ?? "", bookId ?? "", edition ?? "", period ?? "",
            viewpoints ?? "", sections ?? "", keyScenesOnly,themeDisciplines ?? []));
    public Task<IActionResult> OnPostPauseAsync(Guid id) => Change(id, () => workspace.CancelAsync(id));
    public Task<IActionResult> OnPostResumeAsync(Guid id, string expected, string? expectedDraft) =>
        Change(id, () => workspace.ResumeGenerationAsync(id, expected, expectedDraft));
    public Task<IActionResult> OnPostCompileAsync(Guid id, string expected, CancellationToken token) =>
        Change(id, () => workspace.EditAsync(id, expected, draft => draft, token));
    public async Task<IActionResult> OnPostCompareShelfAsync(Guid id, string build, CancellationToken token)
    {
        if (!await CanPublishAsync()) return StatusCode(StatusCodes.Status403Forbidden);
        return await Change(id, async () => { Shelf = await workspace.CompareShelfAsync(id, build, token); }, redisplay: true);
    }

    public async Task<IActionResult> OnPostPublishAsync(Guid id, string build, string? shelfEdition,
        string? shelfDigest, CancellationToken token)
    {
        if (!await CanPublishAsync()) return StatusCode(StatusCodes.Status403Forbidden);
        return await Change(id, async () =>
        {
            var published = await workspace.PublishAsync(id, build, shelfEdition, shelfDigest, token);
            var rows = await store.LoadTitleAsync(published.BookId, token: token);
            var served = ShelfComparison.ReadCurrent(rows);
            if (playtest.BookId == published.BookId) playtest.Load(rows);
            if (served == null || served.Book.Edition != published.Edition ||
                served.PublicationFingerprint() != published.Review?.Fingerprint)
                throw new InvalidOperationException($"Publication committed, but the shelf returned {served?.Book.Edition ?? "no edition"} instead of the reviewed build. Check the shelf again.");
            TempData["ShelfReceipt"] = served.Metadata.Unlisted
                ? $"Verified edition {served.Book.Edition} in the catalogue. It is unlisted."
                : $"Verified the shelf is serving edition {served.Book.Edition}. Its contents match the reviewed build.";
            if (await store.SoundPlacementSummaryAsync(published.BookId,token) is { } sounds &&
                sounds.Edition == published.Edition && sounds.Active + sounds.Pending > 0)
                TempData["ShelfReceipt"] += $" Foley has {sounds.Active:N0} active placements and {sounds.Pending:N0} awaiting review.";
        });
    }
    public Task<IActionResult> OnPostImproveAsync(Guid id,string expected,int maximum,CancellationToken token) =>
        Change(id,async () =>
        {
            try { await workspace.ImproveAnalysisAsync(id,expected,maximum,token); }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException or ModelPaymentRequiredException or
                ModelReservationException or AiCreditsException)
            {
                throw new InvalidOperationException("The review could not finish. The current build is unchanged. "+ex.Message,ex);
            }
        });
    public Task<IActionResult> OnPostReviseAsync(Guid id, IFormFile? file, string? expected, CancellationToken token) =>
        Change(id, () => file is null ? throw new InvalidDataException("Choose a draft JSON file.") : workspace.UpdateDraftAsync(id, file, expected, token));
    public Task<IActionResult> OnPostSoundFilesAsync(Guid id, List<IFormFile> soundFiles, List<string> removeSoundFiles,
        Guid? expectedSounds, string? expectedBuild, CancellationToken token) =>
        Change(id, () => workspace.UpdateSoundFilesAsync(id,soundFiles,removeSoundFiles,expectedSounds,expectedBuild,token));
    public Task<IActionResult> OnPostArtworkAsync(Guid id, IFormFile? artwork, CancellationToken token) =>
        Change(id, () => workspace.SetApprovedArtworkAsync(id,
            artwork ?? throw new InvalidDataException("Choose an artwork ZIP."), token));
    private async Task<IActionResult> Change(Guid id, Func<Task> change, bool redisplay = false)
    {
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json"))) return NotFound();
        try { await change(); return redisplay ? OnGet(id) : RedirectToPage(new { id }); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or JsonException or InvalidDataException or
            ArgumentException or System.Data.Common.DbException or BookValidationException)
        { Error = ex.Message; return OnGet(id); }
    }
}
