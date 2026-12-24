using Numa.Web.Services;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Caching.Memory;
using Numa.Core;

namespace Numa.BookStudio.Pages;

public sealed class PreviewModel(StudioWorkspace workspace, IMemoryCache packages, PlaytestEdition playtest, PostgresReadingStore store) : PageModel
{
    public string Id { get; private set; } = "";
    public string Build { get; private set; } = "";
    public bool IsPlaytest => Published == playtest.Current;
    public BookEdition Edition => Published.Book;
    public string ChapterLabel(int chapter) => Published.Metadata.ChapterLabel(chapter);
    public ViewpointCoverage Coverage(string role) => Published.Coverage(role);
    public CharacterIntro Introduction(StoryCharacter role) => Published.Introduction(role);
    public string OpeningTitle => Edition.Scenarios.FirstOrDefault(s => s.Scene == Edition.StartScene)?.Title
        ?? (Edition.StartScene == "choose-viewpoint" ? "Character selection" : "Beginning");
    public SavedRun Preview { get; private set; } = null!;
    private PublishedBook Published { get; set; } = null!;
    public Reading Run => Preview.State;
    public string StoryClock => ReadingContext.StoryClock(Edition, Scene, Run);
    public WeatherOutlook? Weather => PickingRole || VisibleSegment?.AfterParagraph is not null
        ? null : WeatherOutlook.At(Published, Scene, Preview);
    public IReadOnlyList<PlaytestTurn> RecentTurns => PlaytestTurn.Recent(Published, Preview);
    public Moment Last => Preview.Moments[^1];
    public bool Ended => Scene.Ending || Last.Detour?.Ending == true;
    public IEnumerable<string> Experiences => Published.Experiences(Scene,Run);
    public Scene Scene => Published.Scene(Run.SceneId).At(Run);
    private IReadOnlyList<PassageBlock>? passage;
    public IReadOnlyList<PassageBlock> Passage => passage ??= PassageLayout.Current(Edition,Preview);
    public IReadOnlyList<SourceSegment> Segments { get; private set; }=[];
    public int Segment { get; private set; }
    public SourceSegment? VisibleSegment => Segments.ElementAtOrDefault(Segment);
    public string? Plate => VisibleSegment is not {AfterParagraph:not null, IncludesPlate:false}
        ? PassageLayout.CurrentIllustration(Published,Preview) : null;
    public IEnumerable<(string Name,string File)> Portraits =>
        VisibleSegment?.AfterParagraph is null ? PassageLayout.Portraits(Edition,Scene,Preview) : [];
    public IEnumerable<ReadingInset> Insets => PassageLayout.InsetsForPart(Published, Preview, Segment);
    public IReadOnlyList<ChoiceCard> Choices => Last.Menu ?? [];
    public IEnumerable<ChoiceCard> ReadingLinks
    {
        get
        {
            if (Last.Detour is not null || Ended) yield break;
            var available = StoryEngine.Available(Edition, Run);
            foreach (var action in available)
                if (ReadingControls.Rejoin(action)) yield return new(action.Id, "Complete book · next section");
                else if (ReadingControls.Continue(action))
                    yield return new(action.Id, ReadingControls.ContinueLabel(action, available, "Keep reading"));
        }
    }
    public ReaderPlans? Plans => ReaderPlans.For(Published,Preview);
    public IReadOnlyList<PerspectiveNote> Perspectives => PerspectiveTimeline.For(Published, Preview);
    public IReadOnlyList<string> Clarifications { get; private set; } = [];
    public string? Error { get; private set; }
    [BindProperty(SupportsGet = true)] public string? CastQuery { get; set; }
    [BindProperty(SupportsGet = true)] public int? CastChapter { get; set; }
    [BindProperty(SupportsGet = true)] public string? CastLength { get; set; }
    [BindProperty(SupportsGet = true)] public string? CastOrder { get; set; }
    [BindProperty(SupportsGet = true)] public int CastPage { get; set; } = 1;
    private (StoryCharacter Person, StoryAction Action)[] openings = [];
    private StudioPicker? picker;
    // Audio and portrait requests load the preview but need no route search.
    internal StudioPicker Picker => picker ??= StudioPicker.Browse(Published, openings, CastQuery,
        CastChapter, CastLength, CastOrder, CastPage);
    public int TotalChapters => Published.TotalChapters;
    public IReadOnlyList<(StoryCharacter Person,StoryAction Action)> SectionRoles { get; private set; }=[];
    public bool PickingRole { get; private set; }
    public bool CanChangeEnvironment => StoryEnvironment.Available(Scene) && !PickingRole &&
        Last.Detour is null && VisibleSegment?.AfterParagraph is null;
    public string? EnvironmentDraft { get; private set; }
    public string? ActionDraft { get; private set; }
    public IReadOnlySet<string> OpeningRoleIds { get; private set; } = new HashSet<string>();
    internal static string SessionKey(string id,string build) => $"studio-reading:{id}:{build}";
    private string Key => SessionKey(Id,Build);
    private bool Load(string id, bool existingOnly = false)
    {
        if (playtest.Current is { } primary && id == primary.Book.Id)
        {
            Id = id;
            Published = primary;
            Build = primary.Digest;
        }
        else
        {
            if (!Guid.TryParse(id, out var guid) || !System.IO.File.Exists(Path.Combine(workspace.Folder(guid), "project.json")))
                return false;
            var project = workspace.Project(guid);
            if (project.Build is null) return false;
            Id = guid.ToString("D");
            Build = project.Build;
            Published = StudioEditionCache.Get(packages, workspace.BuildPath(project));
        }
        var bytes = HttpContext.Session.Get(Key);
        var timeline = HttpContext.Session.Get(Key + ":moments");
        if (existingOnly && (bytes is null || timeline is null)) return false;
        var state = bytes is null ? Published.StartReading(PovChoices.PickerScenario(Edition)) : JsonSerializer.Deserialize<Reading>(bytes)!;
        Preview = bytes is null || timeline is null ? PreviewNavigation.Open(Published, state)
            : new(state, Build, JsonSerializer.Deserialize<List<Moment>>(timeline)!, []);
        if (bytes is null)
        {
            HttpContext.Session.Set(Key, JsonSerializer.SerializeToUtf8Bytes(state));
            HttpContext.Session.Set(Key + ":moments", JsonSerializer.SerializeToUtf8Bytes(Preview.Moments));
        }
        Segments=Last.Detour != null || Scene.Interventions.Count==0 ? [] : SourceReading.Segments(Published,Preview,Passage);
        var stored=HttpContext.Session.GetString(Key+":source-position")?.Split('/');
        if (stored is {Length:2} && stored[0]==Run.Revision.ToString() && int.TryParse(stored[1],out var current) &&
            current>=0 && current<Segments.Count) Segment=current;
        openings = Last.Detour is null ? PovChoices.ForOpening(Edition, Scene).ToArray() : [];
        picker = null;
        SectionRoles=Last.Detour is null ? SourceReading.SectionViewpoints(Edition,Scene).ToArray() : [];
        PickingRole = openings.Length != 0;
        OpeningRoleIds = openings.Select(r => r.Action.Id).ToHashSet(StringComparer.Ordinal);
        return true;
    }

    public IActionResult OnGetPlaytestLog(string id, string build, Guid reading, int? revision)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        if (!Load(id, existingOnly: true)) return NotFound();
        if (build != Build || reading != Run.Id || revision != Run.Revision || !ModelState.IsValid)
            return StatusCode(409, "The playtest changed. Reload the preview to download the current log.");
        if (PickingRole || Scene.Id == "choose-viewpoint") return NotFound();
        return File(PlaytestLog.Write(Published, StoryClock, Run.Revision, RecentTurns),
            "text/plain; charset=utf-8", $"numa-playtest-turn-{Run.Revision}.txt");
    }

    public IActionResult OnGet(string id,int? part=null,int? turn=null)
    {
        if (Load(id))
        {
            if (part is >=0 && part<Segments.Count && turn==Run.Revision)
            {
                Segment=part.Value;
                HttpContext.Session.SetString(Key+":source-position",$"{Run.Revision}/{Segment}");
            }
            return Page();
        }
        if (Guid.TryParse(id, out var projectId) && System.IO.File.Exists(Path.Combine(workspace.Folder(projectId), "project.json")))
            return RedirectToPage("/Project", new { id = projectId });
        return NotFound();
    }

    public async Task<IActionResult> OnGetArtAsync(string id, string name, string build, CancellationToken token)
    {
        if (!Load(id)) return NotFound();
        if (build != Build) return NotFound();
        var shown = VisibleSegment?.Blocks ?? Passage;
        if (name != Plate && !Portraits.Any(p => p.File == name) && !shown.Any(block => block.Portrait == name) &&
            !Insets.Any(photo => photo.File == name)) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        var mime = Path.GetExtension(name).ToLowerInvariant() switch { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp", _ => null };
        if (mime is null) return NotFound();
        var content = await Published.AssetBytesAsync(name,store.BookAssetAsync,token);
        return content is null ? NotFound() : File(content,mime);
    }

    public async Task<IActionResult> OnPostSoundAsync(string id, string build, int revision, CancellationToken token, int part = 0)
    {
        if (!Load(id)) return NotFound();
        if (Request.Headers["X-Numa-Sound"] != "1" || build != Build || revision != Run.Revision || part != Segment) return StatusCode(409);
        var sound = HttpContext.RequestServices.GetRequiredService<SoundEnrichment>();
        var frame = SoundFrame.FromReading(Published,Preview,part:Segment);
        var draft=Guid.TryParse(Id,out var projectId) && !IsPlaytest
            ? await workspace.PreviewFoleyAsync(projectId,Build,Published,packages,token) : null;
        Response.Headers.CacheControl = "no-store";
        return new JsonResult(await sound.PlanAsync(Request.Headers["X-Numa-Sound-Stage"].ToString(),frame,Published.Digest,
            Request.Headers["X-Numa-Local"]=="1",() => HttpContext.RequestServices.GetRequiredService<IStoryProvider>(),
            cue => Edition.SoundFile(cue,frame.Chapter),file => Url.Page("/Preview","Audio",new { id=Id, build=Build, name=file })!,token,draft));
    }

    public async Task<IActionResult> OnGetAudioAsync(string id, string build, string name, CancellationToken token)
    {
        if (StoryRecording.MediaType(name) is not { } type || !Load(id) || build != Build) return NotFound();
        var bytes = await Published.SoundBytesAsync(name,store.BookAssetAsync,token);
        if (bytes is null) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(bytes,type);
    }

    // Polling a slow form submission needs only a stage, never the book or the saved timeline.
    private string ProgressKey(string id, Guid operation) => $"preview-progress:{HttpContext.Session.Id}:{id}:{operation:N}";

    public IActionResult OnGetProgress(string id, Guid operation)
    {
        Response.Headers.CacheControl = "no-store";
        return packages.TryGetValue<ReadingStage>(ProgressKey(id, operation), out var stage)
            ? Content(ReadingStageText.Label(stage), "text/plain")
            : new NoContentResult();
    }

    public async Task<IActionResult> OnPostAsync(string id, string? action, string? request, string? scenario, bool restart,
        int revision, string build, string? dialogueTarget, int? intervention=null, Guid? operation=null, string? mode=null,
        string? correction=null)
    {
        var key = operation is Guid token ? ProgressKey(id, token) : null;
        void Report(ReadingStage stage)
        {
            if (key is not null) packages.Set(key, stage, TimeSpan.FromMinutes(3));
        }

        Report(ReadingStage.Loading);
        try
        {
            if (!Load(id)) return NotFound();
            if (build != Build || revision != Run.Revision) { Error = "This preview changed. Choose again."; return Page(); }
            try
            {
                Report(restart ? ReadingStage.Opening : ReadingStage.CheckingKnowledge);
                if (restart)
                {
                    Preview = PreviewNavigation.Open(Published, Published.StartReading(string.IsNullOrEmpty(scenario) ? null : scenario));
                }
                else
                {
                    if (correction!=null)
                    {
                        if (action!=null || intervention!=null || dialogueTarget!=null || Last.Detour!=null ||
                            VisibleSegment?.AfterParagraph!=null || !ReadingCorrections.Targets(Edition,Run).Any(t=>t.Key==correction))
                            throw new InvalidOperationException("This detail is unavailable.");
                        request=$"correct:{correction}={request}";
                    }
                    var environment = dialogueTarget == EnvironmentPrompt.Target;
                    if (environment && (!CanChangeEnvironment || action != null || intervention != null))
                        throw new InvalidOperationException("The environment cannot change at this point in the reading.");
                    var writer = new Lazy<StoryWriter?>(() =>
                    {
                        var config = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
                        if (string.IsNullOrWhiteSpace(config["Numa:Ai:ApiKey"]) && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENROUTER_API_KEY"))) return null;
                        return HttpContext.RequestServices.GetRequiredService<StoryWriter>().WithProgress(Report);
                    });
                    Preview = await PreviewNavigation.AdvanceAsync(Published, Preview, action, request, () => writer.Value,
                        environment ? null : dialogueTarget, intervention, environment ? null : mode, environment:environment,sourcePart:Segment,
                        localInterpreter:HttpContext.RequestServices.GetService<ILocalActionInterpreter>());
                }
            }
            catch (ClarificationNeeded ex)
            {
                if (action==null && dialogueTarget==null && correction==null && request is { Length:<=600 } and not ReaderPlans.ShowFollowUps)
                    ActionDraft=request;
                Error=ex.Message;
                Clarifications=ex.Options;
                return Page();
            }
            catch (InvalidOperationException ex)
            {
                if (dialogueTarget == EnvironmentPrompt.Target && CanChangeEnvironment &&
                    request is { Length: <=600 } && request != EnvironmentPrompt.Reset)
                    EnvironmentDraft = request;
                else if (action==null && dialogueTarget==null && correction==null && request is { Length:<=600 } and not ReaderPlans.ShowFollowUps)
                    ActionDraft=request;
                Error = ex.Message;
                return Page();
            }
            Report(ReadingStage.Saving);
            HttpContext.Session.Set(Key, JsonSerializer.SerializeToUtf8Bytes(Run));
            HttpContext.Session.Remove(Key+":source-position");
            HttpContext.Session.Set(Key + ":moments", JsonSerializer.SerializeToUtf8Bytes(Preview.Moments));
            return RedirectToPage(new { id });
        }
        finally
        {
            if (key is not null) packages.Remove(key);
        }
    }
}
