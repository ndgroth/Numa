using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Caching.Memory;
using Numa.Core;
using Numa.Foley;
using Numa.Web.Services;

namespace Numa.BookStudio.Pages;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class SoundsModel(StudioWorkspace workspace, SoundCatalogue catalogue, ISoundBudget budget,
    ElevenLabsBalance balance, PlaytestEdition playtest, PostgresReadingStore database,
    FoleyPackIndex local, FoleyPackSync sync, IMemoryCache packages) : PageModel
{
    private const int PageSize = 10;
    private const int LastPage = 100_000 / PageSize + 1;
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public bool ApprovedOnly { get; set; }
    [BindProperty(SupportsGet = true)] public bool Semantic { get; set; }
    [BindProperty(SupportsGet = true)] public int Number { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public string? Focus { get; set; }
    [BindProperty(SupportsGet = true)] public bool Packs { get; set; }
    [BindProperty(SupportsGet = true)] public string? Source { get; set; }
    [BindProperty(SupportsGet = true)] public string? Category { get; set; }
    [BindProperty(SupportsGet = true)] public string? Kind { get; set; }
    public FoleyPackIndex Library { get; } = sync.DatabaseIndex ?? local;
    public string SyncStatus => Library.Error ?? sync.Status;
    public int Matches { get; private set; }
    public ILookup<string, FoleyDraftMatch>? DraftMatches { get; private set; }
    public FoleyPackClip? Original(FoleyPackClip clip) => Library.Clips.FirstOrDefault(c =>
        !c.IsTake && c.Archive == clip.Archive && c.Member == clip.Member);

    public StudioProject? Project { get; private set; }
    public bool Configured => catalogue.Configured;
    public bool CanRank => catalogue.SemanticAvailable;
    public bool CanSearchByMeaning => sync.CanSearchByMeaning;
    public string? ReviewBook => Project?.BookId ?? playtest.BookId;
    public string? ReviewTitle => Project?.Title ?? playtest.Current?.Book.Title ?? ReviewBook;
    public SoundPlacementSummary? Placements { get; private set; }
    public IReadOnlyList<FoleyLayer>? Suggestions { get; private set; }
    public SoundBudget? Budget { get; private set; }
    public IReadOnlyList<SoundClip> Clips { get; private set; } = [];
    public bool HasNext { get; private set; }
    public string? Error { get; private set; }
    public string? Prompt { get; private set; }
    public int Seconds { get; private set; } = 4;
    public bool Loop { get; private set; }
    public string? EditingClip { get; private set; }
    public string? Cue { get; private set; }
    public int? Chapter { get; private set; }

    internal Dictionary<string, string> Filters(int? number = null)
    {
        var routes = new Dictionary<string, string>();
        if (Id is { } id) routes["id"] = id.ToString();
        if (Focus != null) routes["focus"] = Focus;
        if (Search != null) routes["search"] = Search;
        if (Packs)
        {
            routes["packs"] = "true";
            if (Source != null) routes["source"] = Source;
            if (Category != null) routes["category"] = Category;
            if (Kind != null) routes["kind"] = Kind;
        }
        if (ApprovedOnly) routes["approvedOnly"] = "true";
        if (Semantic) routes["semantic"] = "true";
        if ((number ?? Number) > 1) routes["number"] = (number ?? Number).ToString(CultureInfo.InvariantCulture);
        return routes;
    }

    public Task<IActionResult> OnGetAsync(CancellationToken token) => ShowAsync(token);

    public async Task<IActionResult> OnGetListenAsync(string clipId, CancellationToken token)
    {
        if (Library.Find(clipId) is not { } clip) return NotFound();
        Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        try
        {
            return new FileContentResult(await Library.ReadAudioAsync(clip, token), "audio/mpeg")
                { EnableRangeProcessing = true };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or DbException or TimeoutException) { return NotFound(); }
    }

    public Task<IActionResult> OnPostKeywordsAsync(string clipId, [FromForm] string? keywords, CancellationToken token) =>
        ShowAsync(token,async () =>
        {
            if (!Request.Form.ContainsKey("keywords")) throw new InvalidDataException("Enter keywords or clear the field.");
            await catalogue.SetKeywordsAsync(clipId,keywords,token);
            return "Updated keywords. The recording and original prompt are unchanged.";
        });

    public async Task<IActionResult> OnPostSuggestAsync(string? prompt,int seconds,bool loop,CancellationToken token)
    {
        Prompt=prompt?.Trim();
        Seconds=seconds;
        Loop=loop;
        var result=await ShowAsync(token);
        if (result is not PageResult || Error is not null) return result;
        try { Suggestions=await catalogue.SuggestAsync(Prompt ?? "",CanRank,token); }
        catch (InvalidOperationException ex) { Error=ex.Message; }
        catch (Exception ex) when (ex is DbException or IOException or TimeoutException)
        { Error="The sound library could not be searched. Try again when the connection is available."; }
        return result;
    }

    public Task<IActionResult> OnPostGenerateAsync(string? prompt, int seconds, bool loop, CancellationToken token) =>
        ShowAsync(token, async () =>
        {
            Prompt = prompt?.Trim();
            Seconds = seconds;
            Loop = loop;
            var clip = await catalogue.GenerateAsync(Prompt ?? "", seconds, loop, token);
            Focus = clip.Id;
            Number = 1;
            Search = null;
            ApprovedOnly = false;
            return "Your recording is ready to preview.";
        });

    public Task<IActionResult> OnPostBudgetAsync([FromForm] int? limit, CancellationToken token) =>
        ShowAsync(token, async () =>
        {
            if (!Request.Form.ContainsKey("limit") || limit is < 0)
                throw new InvalidDataException("Enter a whole number of credits or leave the limit blank.");
            await budget.SetBudgetAsync(limit, token);
            TempData["BudgetNotice"] = limit switch
            {
                null => "Removed the monthly limit for ElevenLabs sound effects.",
                0 => "Paused new ElevenLabs sound effects. Saved recordings remain available.",
                _ => $"Set the monthly limit to {limit:N0} credits."
            };
            return null;
        });

    public Task<IActionResult> OnPostRefreshAsync(CancellationToken token) =>
        ShowAsync(token, async () =>
        {
            TempData["SoundBalance"] = await balance.RemainingAsync(token) is int remaining
                ? $"{remaining:N0} credits remaining"
                : "Balance unavailable. Check that the key can read subscription details.";
            return null;
        });

    public Task<IActionResult> OnPostApproveAsync(string clipId, CancellationToken token) =>
        ShowAsync(token, async () =>
        {
            await catalogue.ApproveAsync(clipId, token);
            return "Recording approved for reuse.";
        });

    public Task<IActionResult> OnPostAssignAsync(string clipId, string cue, int? chapter, bool replace,
        Guid? expectedSounds, string? expectedBuild, CancellationToken token) =>
        ShowAsync(token, async () =>
        {
            if (Project is not { } project) throw new InvalidDataException("Open a manuscript to assign a recording.");
            StudioWorkspace.CheckSoundRevision(project, expectedSounds, expectedBuild);
            EditingClip = clipId;
            Cue = cue;
            Chapter = chapter;
            var name = chapter is int number
                ? FormattableString.Invariant($"chapter-{number}-{cue}.mp3") : $"{cue}.mp3";
            if (StoryRecording.Parse(name) is not { } slot || slot.Cue != cue || slot.Chapter != chapter)
                throw new InvalidDataException("Choose a sound cue and leave the chapter blank or enter a positive chapter number.");
            if (!replace && workspace.Recordings(project).Files.FirstOrDefault(file => file.Slot == slot) is { } existing)
                throw new InvalidDataException($"This cue already uses {existing.Name}. Select Replace to change it.");

            byte[] audio;
            if (Packs)
            {
                var clip = Library.Find(clipId) ?? throw new InvalidDataException("This local recording is unavailable.");
                if (!clip.SharedEligible && Request.Form["projectUse"] != "true")
                    throw new InvalidDataException("Confirm use in a finished production before assigning this recording.");
                if (clip.IsTake && Request.Form["reviewed"] != "true")
                    throw new InvalidDataException("Preview and confirm this excerpt before assigning it.");
                audio = await Library.ReadAudioAsync(clip, token);
            }
            else audio = await catalogue.ApprovedAudioAsync(clipId, token);
            using var stream = new MemoryStream(audio, writable: false);
            var file = new FormFile(stream, 0, stream.Length, "soundFiles", name);
            await workspace.UpdateSoundFilesAsync(project.Id, [file], [], expectedSounds, expectedBuild, token);
            return $"Saved {name} in {project.Title} for review. The published edition is unchanged.";
        });

    private async Task<ILookup<string, FoleyDraftMatch>> DraftMatchesAsync(StudioProject project, CancellationToken token)
    {
        var path = workspace.BuildPath(project);
        var matches = await packages.GetOrCreateAsync((nameof(FoleyDraftMatch), path, Library), async entry =>
        {
            entry.SlidingExpiration = TimeSpan.FromMinutes(10);
            var edition = StudioEditionCache.Get(packages, path);
            if (edition.Book.Id != project.BookId || edition.Book.Edition != project.Edition)
                throw new InvalidDataException("The prepared edition has changed.");
            var occupied = new HashSet<StoryRecording>();
            var sheet = await workspace.PreviewFoleyAsync(project.Id, project.Build!, edition, packages, token);
            if (sheet != null)
                foreach (var scene in edition.Book.Scenes)
                    foreach (var placement in await sheet.PerformancesAsync(edition.Digest, scene.Id, token))
                        occupied.Add(new(placement.Key.Split(':', 2)[0], scene.Chapter));
            var needs = SoundDirector.ImportNeeds(edition.Book, token);
            return FoleyLibraryIndex.SuggestForDraft(Library.Clips, edition.Book, needs, occupied, token)
                .OrderBy(m => m.Chapter).ToLookup(m => m.ClipId);
        });
        return matches!;
    }

    private async Task<IActionResult> ShowAsync(CancellationToken token, Func<Task<string?>>? change = null)
    {
        if (!ModelState.IsValid || Search is { Length: > 100 } || Search?.Contains('\0') == true || Number is < 1 or > LastPage ||
            Focus is not null && (Focus.Length != 64 || !Focus.All(Uri.IsHexDigit))) return BadRequest();
        if (Id is Guid id)
        {
            if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json"))) return NotFound();
            Project = workspace.Project(id);
            if (Project.Id != id) return NotFound();
        }
        try
        {
            if (change != null)
            {
                try
                {
                    var message = await change();
                    if (message != null) TempData["SoundNotice"] = message;
                    var routes = new RouteValueDictionary();
                    foreach (var filter in Filters()) routes[filter.Key] = filter.Value;
                    return RedirectToPage("/Sounds", null, routes, message == null ? "credits" : "catalogue");
                }
                catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or BookValidationException)
                {
                    Error = ex.Message;
                }
            }
            if (Packs)
            {
                var results = Library.Search(Search, Source, Category, Kind);
                if (Kind == "meaning")
                {
                    if (string.IsNullOrWhiteSpace(Search) || !SoundSearch.Terms(Search).Any(t => !t.Excluded))
                    {
                        Error = "Describe the sound you want to find.";
                        return Page();
                    }
                    var terms = SoundSearch.Terms(Search);
                    var query = terms.Any(t => t.Excluded)
                        ? string.Join(' ', terms.Where(t => !t.Excluded).Select(t => t.Word)) : Search.Trim();
                    var ranked = await sync.ByMeaningAsync(query, results, token);
                    if (ranked is null)
                    {
                        Error = "Search by meaning is unavailable or still indexing. Showing keyword matches from CC0 packs.";
                        results = Library.Search(Search, Source, Category, null).Where(c => c.SharedEligible);
                    }
                    else results = ranked;
                }
                if (Kind == "draft")
                {
                    if (Project is not { Build: not null } draft) return BadRequest();
                    try
                    {
                        var suggestions = await DraftMatchesAsync(draft, token);
                        DraftMatches = suggestions;
                        results = results.Where(c => suggestions.Contains(c.Id))
                            .OrderBy(c => suggestions[c.Id].First().Chapter);
                    }
                    catch (Exception ex) when (StudioEditionCache.IsPackageError(ex))
                    {
                        Error = "Could not read the prepared edition. Rebuild the draft to match recordings.";
                        return Page();
                    }
                }
                var matches = results.ToArray();
                Matches = matches.Length;
                HasNext = Matches > Number * PageSize;
                Clips = matches.Skip((Number - 1) * PageSize).Take(PageSize)
                    .Select(c => new SoundClip(c.Id, c.Title, (c.DurationMs+999)/1000, c.Loop, c.Pack,
                        false, default) { Keywords = c.Keywords }).ToArray();
                return Page();
            }
            Budget = await budget.GetBudgetAsync(token);
            if (ReviewBook is { } bookId)
                Placements=await database.SoundPlacementSummaryAsync(bookId,token);
            var clips = await catalogue.ListAsync(Focus ?? Search?.Trim(), ApprovedOnly, (Number - 1) * PageSize,
                PageSize + 1, token, Semantic);
            HasNext = clips.Count > PageSize && Number < LastPage;
            Clips = clips.Take(PageSize).ToArray();
        }
        catch (Exception ex) when (ex is DbException or IOException or TimeoutException or JsonException or
            HttpRequestException or InvalidOperationException)
        {
            Error = "Could not complete the sound request. Check the connection and reload the catalogue.";
        }
        return Page();
    }
}
