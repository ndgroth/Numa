using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Numa.Web.Services;

namespace Numa.BookStudio.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(34 * 1024 * 1024)]
public sealed class TeaserVideosModel(TeaserWorkspace workspace, OpenRouterVideos provider) : PageModel
{
    public IReadOnlyList<TeaserScene> Scenes { get; private set; } = [];
    public TeaserScene? Selected { get; private set; }
    public VideoPlan? Plan { get; private set; }
    public IReadOnlyList<VideoPlan> History { get; private set; } = [];
    public VideoJob? Job { get; private set; }
    public bool Enabled => provider.Enabled;
    public bool Submitted => Exists("submitted");
    public bool Ready => Exists("candidate.mp4");
    public bool Approved => Exists("approved.zip");
    private bool Exists(string name) => Plan != null && System.IO.File.Exists(Path.Combine(workspace.DirectoryFor(Plan.Id), name));

    public async Task<IActionResult> OnGetAsync(string? scene, Guid? plan, CancellationToken token)
    {
        Scenes = await workspace.ScenesAsync(token);
        Selected = scene == null ? Scenes.FirstOrDefault() : Scenes.SingleOrDefault(s => s.Id == scene);
        if (Selected == null) return scene == null ? Page() : NotFound();
        History = await workspace.HistoryAsync(Selected, token);
        Plan = plan == null ? History.FirstOrDefault() : History.SingleOrDefault(p => p.Id == plan);
        if (plan != null && Plan == null) return NotFound();
        if (Plan != null && Exists("job.json"))
            Job = await TeaserWorkspace.ReadAsync<VideoJob>(Path.Combine(workspace.DirectoryFor(Plan.Id), "job.json"), token);
        return Page();
    }

    public async Task<IActionResult> OnGetPhotoAsync(string scene, CancellationToken token)
    {
        var item = (await workspace.ScenesAsync(token)).SingleOrDefault(s => s.Id == scene);
        return item == null ? NotFound() : PhysicalFile(item.Photo, "image/jpeg");
    }

    public async Task<IActionResult> OnGetReferenceAsync(string hash, CancellationToken token)
    {
        if (hash is not { Length: 64 } || !hash.All(Uri.IsHexDigit)) return NotFound();
        var path = workspace.ImageFile(hash);
        if (!System.IO.File.Exists(path)) return NotFound();
        var bytes = await System.IO.File.ReadAllBytesAsync(path, token);
        return File(bytes, TeaserWorkspace.ContentType(bytes));
    }

    public IActionResult OnGetClip(Guid plan, bool package = false)
    {
        var file = Path.Combine(workspace.DirectoryFor(plan), package ? "approved.zip" : "candidate.mp4");
        if (!System.IO.File.Exists(file)) return NotFound();
        if (package) return PhysicalFile(file, "application/zip", $"teaser-{plan:N}.zip");
        return new PhysicalFileResult(file, "video/mp4") { EnableRangeProcessing = true };
    }

    public async Task<IActionResult> OnPostSaveAsync(string scene, CancellationToken token)
    {
        var selected = (await workspace.ScenesAsync(token)).SingleOrDefault(s => s.Id == scene);
        if (selected == null) return NotFound();
        try
        {
            var draft = await workspace.DraftAsync(selected, await Request.ReadFormAsync(token), token);
            return new JsonResult(new { url = Url.Page("/TeaserVideos", new { scene, plan = draft.Id }) });
        }
        catch (InvalidDataException e) { return BadRequest(e.Message); }
        catch (IOException) { return BadRequest("Check the selected files and the local workspace."); }
    }

    // The operator approves one immutable revision. Never retry an uncertain paid request.
    public async Task<IActionResult> OnPostJobAsync(Guid plan, string actionName, bool confirm, CancellationToken token)
    {
        if (actionName == "submit" && (!Enabled || !confirm)) return StatusCode(403);
        var dir = workspace.DirectoryFor(plan);
        if (!Directory.Exists(dir)) return NotFound();
        try
        {
            using var guard = new FileStream(Path.Combine(dir,"busy"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            var draft = await workspace.PlanAsync(plan, token);
            var scene = (await workspace.ScenesAsync(token)).Single(s => s.Id == draft.Scene);
            var jobFile = Path.Combine(dir, "job.json");
            var candidate = Path.Combine(dir, "candidate.mp4");
            if (actionName == "submit")
            {
                var marker = Path.Combine(dir, "submitted");
                if (System.IO.File.Exists(marker)) return ConflictResult();
                var images = await workspace.ReferencesAsync(draft, scene, token);
                await provider.CheckPriceAsync(draft.Format, token);
                using (System.IO.File.Open(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                var job = await provider.SubmitAsync(draft.Format, draft.Prompt, images, token);
                await TeaserWorkspace.SaveAsync(jobFile, job, CancellationToken.None);
            }
            else if (actionName == "refresh" && System.IO.File.Exists(jobFile) && !System.IO.File.Exists(candidate))
            {
                var job = await provider.PollAsync(await TeaserWorkspace.ReadAsync<VideoJob>(jobFile, token), token);
                await TeaserWorkspace.SaveAsync(jobFile, job, token);
                if (job.Status == "completed") await TeaserDelivery.PrepareAsync(provider, job, dir, token);
            }
            else if (actionName == "approve" && confirm && System.IO.File.Exists(candidate))
                await TeaserDelivery.ApproveAsync(draft, scene, dir, token);
            else return BadRequest("No matching action for this draft.");
            return RedirectToPage(new { scene = scene.Id, plan });
        }
        catch (InvalidDataException e) { return BadRequest(e.Message); }
        catch (Exception e) when (e is IOException or InvalidOperationException or HttpRequestException or
            System.Text.Json.JsonException or KeyNotFoundException or TimeoutException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            return BadRequest("Could not complete the action. Reopen this revision and check its status, pricing, credits and FFmpeg. Check OpenRouter activity before any new submission.");
        }
    }

    private IActionResult ConflictResult() => StatusCode(409, "This revision was already submitted. Check its status before creating another.");
}
