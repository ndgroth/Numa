using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Numa.Core;
using Numa.Foley;
using Numa.Web.Services;

namespace Numa.BookStudio.Pages;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class FoleyReviewModel(PostgresReadingStore store, PlaytestEdition playtest) : PageModel
{
    private const int PageSize = 5;
    private const int SceneLimit = 12;

    [BindProperty(SupportsGet = true)] public string? BookId { get; set; }
    [BindProperty(SupportsGet = true)] public int Number { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public string? OriginDigest { get; set; }
    [BindProperty(SupportsGet = true)] public string? SceneId { get; set; }
    [BindProperty(SupportsGet = true)] public string? Key { get; set; }
    [BindProperty(SupportsGet = true)] public string? TargetScene { get; set; }
    [BindProperty(SupportsGet = true)] public int? Chapter { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }

    public PublishedBook? Current { get; private set; }
    public IReadOnlyList<PendingSoundPlacement> Pending { get; private set; } = [];
    public PendingSoundPlacement? Selected { get; private set; }
    public bool HasNext { get; private set; }
    public Scene? Destination { get; private set; }
    public IReadOnlyList<Scene> Matches { get; private set; } = [];
    public bool MoreScenes { get; private set; }
    public IReadOnlyList<CueOption> Options { get; private set; } = [];
    public string? Error { get; private set; }
    public bool Searching => Chapter.HasValue || Search != null;

    public sealed record CueOption(string Key, string Label);
    private sealed record Decision(string? Digest, string? TargetKey, bool Dismiss, bool Confirmed);

    internal Dictionary<string,string> Address(PendingSoundPlacement item) => new()
    {
        ["bookId"] = BookId!, ["number"] = Number.ToString(CultureInfo.InvariantCulture),
        ["originDigest"] = item.OriginDigest, ["sceneId"] = item.Review.Event.SceneId,
        ["key"] = item.Review.Event.Key
    };

    public Task<IActionResult> OnGetAsync(CancellationToken token) => ReviewAsync(null, token);

    public Task<IActionResult> OnPostAttachAsync([FromForm] string? targetDigest, [FromForm] string? targetKey,
        CancellationToken token) => ReviewAsync(new(targetDigest, targetKey, false, false), token);

    public Task<IActionResult> OnPostDismissAsync([FromForm] string? targetDigest, [FromForm] bool confirmed,
        CancellationToken token) => ReviewAsync(new(targetDigest, null, true, confirmed), token);

    private async Task<IActionResult> ReviewAsync(Decision? decision, CancellationToken token)
    {
        if (decision is null) BookId ??= playtest.BookId;
        if (!ModelState.IsValid || Number is < 1 or > 20_000 || Chapter is < 1 ||
            BookId is { Length: > 128 } || Search is { Length: > 128 } || OriginDigest is { Length: > 64 } ||
            Key is { Length: > 100 } || SceneId is { Length: > 256 } || TargetScene is { Length: > 256 })
            return BadRequest();
        if (BookId is null) return decision is null ? Page() : BadRequest();
        try
        {
            var rows = await store.LoadTitleAsync(BookId, token:token);
            if (rows.Count != 1 || rows[0].UploadStatus != null || ShelfComparison.ReadCurrent(rows) is not { } current)
            {
                Error = "No published editorial book was found for this ID.";
                return Page();
            }
            Current = current;
            var pending = await store.PendingSoundPlacementsAsync(BookId, (Number-1)*PageSize, PageSize+1, token);
            HasNext = pending.Count > PageSize;
            Pending = pending.Take(PageSize).ToArray();
            Selected = decision is null && OriginDigest is null && SceneId is null && Key is null
                ? Pending.FirstOrDefault()
                : Pending.FirstOrDefault(p => p.OriginDigest == OriginDigest &&
                    p.Review.Event.SceneId == SceneId && p.Review.Event.Key == Key);
            if (Selected is not { } item)
            {
                if (decision != null || SceneId != null)
                    Error = "This review has moved or was already resolved. Choose another pending sound.";
                return Page();
            }
            FindDestination(current.Book, item.Review);
            if (decision is null) return Page();
            if (decision.Digest != current.Digest || item.TargetEdition != current.Book.Edition)
            {
                Error = "The published edition changed. Check the current passage before deciding.";
                return Page();
            }
            if (decision.Dismiss ? !decision.Confirmed : Destination is null || TargetScene != Destination.Id ||
                !Options.Any(option => option.Key == decision.TargetKey))
            {
                Error = decision.Dismiss ? "Confirm dismissal before continuing." : "Choose a cue in the current scene.";
                return Page();
            }
            await store.ResolveSoundPlacementAsync(BookId, item.OriginDigest, item.Review.Event.SceneId,
                item.Review.Event.Key, current.Digest, decision.Dismiss ? null : Destination!.Id, decision.TargetKey, token);
            TempData["FoleyNotice"] = decision.Dismiss
                ? "Placement dismissed. The recordings remain in the sound library."
                : $"Attached the performance to {Destination!.Title} in edition {current.Book.Edition}.";
            return RedirectToPage("/FoleyReview", new { bookId = BookId,
                number = Pending.Count == 1 && Number > 1 ? Number-1 : Number });
        }
        catch (Exception ex) when (ex is DbException or TimeoutException || StudioEditionCache.IsPackageError(ex))
        {
            Error = decision is null ? "Could not load the review. Check the connection and reload the page."
                : "Could not save this decision. Reload the review and check whether the cue is already assigned.";
            return Page();
        }
    }

    private void FindDestination(BookEdition book, SoundPerformanceReview review)
    {
        if (Searching)
        {
            var matches = Search is { } id && book.FindScene(id) is { } exact && (!Chapter.HasValue || exact.Chapter == Chapter)
                ? new[] { exact }
                : book.Scenes.Where(s => (!Chapter.HasValue || s.Chapter == Chapter) &&
                    (Search is null || s.Id.Contains(Search, StringComparison.OrdinalIgnoreCase) ||
                     s.Title.Contains(Search, StringComparison.OrdinalIgnoreCase) ||
                     (s.ViewpointName ?? s.ViewpointId).Contains(Search, StringComparison.OrdinalIgnoreCase)))
                    .Take(SceneLimit+1).ToArray();
            Matches = matches.Take(SceneLimit).ToArray();
            MoreScenes = matches.Length > SceneLimit;
            return;
        }
        Destination = book.FindScene(TargetScene ?? review.Event.SceneId);
        if (Destination is not { } scene) return;
        var cue = review.Event.Key.Split(':')[0];
        var anchors = (scene.PassageSounds ?? []).Where(s => s.Cue == cue).OrderBy(s => s.Start).ToArray();
        var options = anchors.Select(s => new CueOption($"{cue}:{s.Start}", Context(scene.Passage,s)))
            .DistinctBy(s => s.Key).ToList();
        // A reviewed movement may have no native cue. Offer an exact, unique
        // excerpt for an explicit decision, never an inferred replacement.
        var evidence = review.Evidence;
        if (SoundPerformance.IsMovement(cue) && !string.IsNullOrWhiteSpace(evidence) &&
            evidence.Length <= StorySound.MaximumSoundEvidenceLength)
        {
            var at = scene.Passage.IndexOf(evidence, StringComparison.Ordinal);
            if (at >= 0 && at == scene.Passage.LastIndexOf(evidence, StringComparison.Ordinal) &&
                !anchors.Any(s => s.Start == at && s.Length == evidence.Length))
                options.Add(new($"{cue}:{at}:{evidence.Length}", $"Original wording · {evidence}"));
        }
        Options = options;
    }

    private static string Context(string passage, PassageSound sound)
    {
        var start = Math.Max(0, sound.Start-35);
        var end = Math.Min(passage.Length, sound.Start+sound.Length+35);
        if (start > 0 && char.IsLowSurrogate(passage[start])) start--;
        if (end < passage.Length && char.IsHighSurrogate(passage[end-1])) end++;
        return (start > 0 ? "…" : "") + passage[start..end].Replace('\n',' ') + (end < passage.Length ? "…" : "");
    }
}
