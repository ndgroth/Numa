using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Caching.Memory;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(RouteEvidence.MaximumBytes + 64 * 1024)]
public sealed class ReviewModel(StudioWorkspace workspace, IMemoryCache packages, PlaytestEdition playtest) : PageModel
{
    public static IReadOnlyList<(string Id, string Title)> Tabs { get; } =
    [
        ("overview", "Validation"), ("quality", "Import quality"), ("analysis", "AI analysis"), ("characters", "Characters"), ("events", "Events"),
        ("routes", "Character routes"), ("items", "Items"), ("arcs", "Story arcs"), ("progression", "Progression"), ("situations", "Tracked situations"),
        ("environments", "Environments"), ("speech", "Speaker review"), ("paired", "Read together")
    ];

    public string Id { get; private set; } = "";
    public StudioProject? Project { get; private set; }
    public StudioStatus? Status { get; private set; }
    public EditionPlaytestReport? Report { get; private set; }
    public IReadOnlyList<string> SuppliedNames { get; private set; } = [];
    public string? SuppliedProfile { get; private set; }
    public ImportQualityReport? Quality { get; private set; }
    public string Title { get; private set; } = "";
    public string Edition { get; private set; } = "";
    public bool CanPlay { get; private set; }
    public bool HasDraft { get; private set; }
    public bool UsesSpeechModel { get; private set; }
    public bool HasManuscript { get; private set; }
    public bool ManuscriptMatches { get; private set; }
    public string? BuildError { get; private set; }
    public IReadOnlyList<PairedRouteProposal> PairedRoutes { get; private set; } = [];
    public IReadOnlyDictionary<string, string> PairedNames { get; private set; } = new Dictionary<string, string>();
    public List<string> Findings { get; } = [];
    public IReadOnlyList<(string Label, int Value)> Counts { get; private set; } = [];
    public string Tab { get; private set; } = "overview";
    public string TabTitle => Tabs.First(tab => tab.Id == Tab).Title;
    public int? Chapter { get; private set; }
    public IReadOnlyList<string>? ChapterLabels => Id == playtest.BookId ? playtest.Current?.Metadata.ChapterLabels : null;
    public string ChapterLabel(int number) => ChapterLabels is { } labels && number > 0 && number <= labels.Count
        ? labels[number-1] : number.ToString();
    public string Query { get; private set; } = "";
    public const int PageSize = 15;
    public int Batch { get; private set; }
    public int Total { get; private set; }
    public int Batches => Math.Max(1, (Total + PageSize - 1) / PageSize);
    public IReadOnlyList<ReviewEntry> Records { get; private set; } = [];
    [BindProperty(SupportsGet = true)] public string? CompareRole { get; set; }
    [BindProperty(SupportsGet = true)] public string? CompareScene { get; set; }
    [BindProperty(SupportsGet = true)] public string? Pattern { get; set; }
    [BindProperty(SupportsGet = true)] public int? MinGap { get; set; }
    [BindProperty(SupportsGet = true)] public string? RouteOrder { get; set; }
    [BindProperty(SupportsGet = true)] public string? InspectRole { get; set; }
    [BindProperty(SupportsGet = true)] public int ScenePage { get; set; }
    internal bool Filtering => Query.Length > 0 || Chapter.HasValue || RouteFilters.Count > 0;
    internal Dictionary<string, string> RouteFilters { get; } = [];
    // The anchor tag helper adds its own route values to the supplied dictionary.
    // Give each link a fresh copy so a comparison cannot change the next link.
    internal Dictionary<string, string> RecordLink => new(RouteFilters)
    {
        ["id"] = Id, ["tab"] = Tab, ["q"] = Query, ["chapter"] = Chapter?.ToString() ?? ""
    };
    internal IReadOnlyList<RouteScene> SceneRows { get; private set; } = [];
    internal int ScenePages { get; private set; }
    [BindProperty(SupportsGet = true)] public string? FirstChoice { get; set; }
    [BindProperty(SupportsGet = true)] public string? SecondChoice { get; set; }
    internal RouteComparison? Comparison { get; private set; }
    public string? ComparisonMessage { get; private set; }
    public int? SourceChapter { get; private set; }
    public (string Title, string Text)? SourceText { get; private set; }
    private IReadOnlyDictionary<string, int>? paragraphs;
    private PublishedBook? reviewedEdition;
    private string? expectedDownloadDigest;
    internal string? ReplayDigest => reviewedEdition?.Digest;
    internal RouteReplayResult? ReplayResult { get; private set; }
    internal string? ReplayError { get; private set; }
    internal VirtualReaderReview? ReaderReview { get; private set; }
    internal bool VirtualReportCurrent { get; private set; }
    [BindProperty(SupportsGet = true)] public string? ReaderQuery { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReaderStatus { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReaderMode { get; set; }
    [BindProperty(SupportsGet = true)] public string? PairStatus { get; set; }
    [BindProperty(SupportsGet = true)] public string? Path { get; set; }
    [BindProperty(SupportsGet = true)] public int TracePage { get; set; }

    public int? SectionFor(string paragraph) => paragraphs?.TryGetValue(paragraph, out var chapter) == true ? chapter : null;

    public string? ReplayCommand(VirtualPath path)
    {
        if (Project?.Build is null || !VirtualReportCurrent || !VirtualReaders.HasOfflineReplay(path) ||
            string.IsNullOrEmpty(path.Id) ||
            path.Id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.'))) return null;
        var directory = workspace.BuildPath(Project);
        if (directory.Any(char.IsControl) || directory.IndexOfAny(['‘','’','‚','‛']) >= 0) return null;
        return $"dotnet run --project src/Numa.Author -- replay '{directory.Replace("'", "''")}' '{path.Id}'";
    }

    public async Task<IActionResult> OnGetAsync(string id, string? tab, string? q, int? chapter, int batch = 1,
        int? sourceChapter = null, CancellationToken token = default)
    {
        Id = id;
        if (Tabs.Any(item => item.Id == tab)) Tab = tab!;
        Chapter = chapter is >= 0 ? chapter : null;
        var query = q?.Trim() ?? "";
        Query = query[..Math.Min(query.Length, 160)];
        PublishedBook? published = null;
        StoryPackage? playablePackage = null;
        StudioDraft? draft = null;
        ImportedBook? source = null;
        AuthoredReview? authored = null;

        if (id == playtest.BookId)
        {
            published = playtest.Current;
            BuildError = playtest.LoadError;
            Title = published?.Book.Title ?? id;
            Edition = published?.Book.Edition ?? "";
            if (published is { } stored)
            {
                authored = new((name,ct) => playtest.EditorialFileAsync(stored,name,ct));
                await authored.LoadAsync(Edition, id, Tab == "characters", token);
                SuppliedNames = authored.Profiles.Select(c => c.Name).Order(StringComparer.OrdinalIgnoreCase).ToArray();
                if (Tab == "characters" && Query.Length > 0)
                    SuppliedProfile = await authored.ProfileAsync(Query, token);
            }
            HasManuscript = authored?.Manifest?.Manuscript is not null;
            if (authored is not null)
            {
                if (sourceChapter is >= 0)
                {
                    SourceChapter = sourceChapter;
                    SourceText = await authored.ReadChapterAsync(sourceChapter.Value, token);
                }
                else if (Tab == "overview" && HasManuscript)
                    await authored.ReadManuscriptAsync(token);
                ManuscriptMatches = authored.ManuscriptMatches;
                Findings.AddRange(authored.Findings);
            }
        }
        else if (Guid.TryParse(id, out var guid) && await workspace.ReadReviewAsync(guid, token) is { } snapshot)
        {
            (Project, source, draft) = snapshot;
            Title = Project.Title;
            Edition = Project.Edition;
            Status = workspace.Status(guid);
            paragraphs = source.Chapters.SelectMany(section => section.Paragraphs.Select(paragraph => (paragraph.Id, section.Number)))
                .ToDictionary(paragraph => paragraph.Id, paragraph => paragraph.Number, StringComparer.Ordinal);
            Findings.AddRange(source.Warnings);
            if (Tab == "paired" && draft is not null)
            {
                PairedRoutes = draft.PairedRoutes;
                PairedNames = draft.Cast.ToDictionary(person => person.Id, person => person.Name, StringComparer.Ordinal);
            }
            if (Project.Build is not null)
            {
                try { (published, playablePackage) = StudioEditionCache.GetBuild(packages, workspace.BuildPath(Project)); }
                catch (Exception ex) when (StudioEditionCache.IsPackageError(ex)) { BuildError = ex.Message; }
                if (Tab is "overview" or "quality")
                {
                    try { Report = workspace.PlaytestReport(Project); }
                    catch (Exception ex) when (StudioEditionCache.IsPackageError(ex))
                    { Findings.Add($"Could not load the saved playtest report. {ex.Message}"); }
                }
            }
        }
        else return NotFound();

        token.ThrowIfCancellationRequested();
        if (source!=null && draft!=null && Tab is "overview" or "quality")
        {
            if (Report?.Quality is { Version:2 } saved && string.Equals(saved.SourceSha256,source.Sha256,StringComparison.OrdinalIgnoreCase) &&
                Project?.Build==Project?.Draft)
                Quality=saved;
            else if (Tab=="quality")
            {
                SourceCastRegister? register=null;
                if (draft.IncludesCompleteSource)
                {
                    try { register=FullBookCompiler.ReadCastIdentities(workspace.Folder(Project!.Id),source); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
                    { Findings.Add("The cast register could not be verified against this source. The draft review omits its exclusions."); }
                }
                Quality=ImportQuality.Inspect(draft,source,token,register);
                Findings.Add("These checks use the current draft. The stored playtest report has not changed.");
            }
            if (Quality!=null && Project!=null)
            {
                try
                {
                    if (workspace.Relationships(Project.Id) is { } relationships)
                        Quality=Quality.WithRelationships(relationships,token);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
                { Findings.Add("The private relationship report could not be read. Motive conflicts need separate review."); }
            }
            if (Tab=="quality" && Quality!=null && Project?.Build is { } build && Project.Build==Project.Draft &&
                HttpContext?.Features.Get<Microsoft.AspNetCore.Http.Features.ISessionFeature>()?.Session is { } session)
            {
                await session.LoadAsync(token);
                try
                {
                    if (session.Get(PreviewModel.SessionKey(Project.Id.ToString("D"),build)) is { } bytes &&
                        System.Text.Json.JsonSerializer.Deserialize<Reading>(bytes) is { } preview &&
                        preview.BookId==Project.BookId && preview.Edition==Project.Edition)
                        Quality=Quality.WithPreview(preview);
                }
                catch (System.Text.Json.JsonException) { Findings.Add("This preview could not supply reader changes."); }
            }
        }
        CanPlay = published is not null;
        if (Tab == "overview" && Report?.VirtualReaders is { } readers)
        {
            ReaderReview = new(readers, ReaderQuery, ReaderStatus, ReaderMode, PairStatus, Path, TracePage);
            VirtualReportCurrent = playablePackage != null && readers.Version == 1 &&
                readers.BookId == playablePackage.Book.Id && readers.Edition == playablePackage.Book.Edition &&
                readers.Digest == VirtualReaders.StoryDigest(playablePackage);
        }
        reviewedEdition = published;
        if (expectedDownloadDigest != null && published?.Digest != expectedDownloadDigest)
            return published == null ? NotFound() :
                StatusCode(409, "The edition changed. Open the comparison again to download its evidence.");
        HasDraft = draft is not null;
        var book = published?.Book;
        if (draft?.VoiceAnalysis is { } voice && source is not null &&
            !string.Equals(voice.SourceSha256, source.Sha256, StringComparison.OrdinalIgnoreCase))
            Findings.Add("The saved voice analysis cites a different source SHA-256.");
        if (Tab == "overview")
        {
            if (source is not null) Counts = [("Manuscript sections", source.Chapters.Count), ("Source paragraphs", paragraphs?.Count ?? 0)];
            else if (authored?.Chapters is { Count: > 0 } notes) Counts = [("Chapters with editorial notes", notes.Count)];
            if (draft is not null) Counts = [.. Counts, ("Adapted scenes", draft.Scenes.Count), ("Editorial profiles", draft.Cast.Count),
                ("Scenes with review findings", draft.Scenes.Count(scene => scene.ReviewFindings?.Count > 0))];
            if (book is not null) Counts = [.. Counts, ("Playable scenes", book.Scenes.Count),
                ("Chapters represented in play", book.Scenes.Where(s => s.Chapter > 0).Select(s => s.Chapter).Distinct().Count()),
                ("World entries", published!.Guide.Entries.Count), ("Playable story arcs", book.Arcs.Count), ("Tracked situations", book.Situations.Count)];
        }
        else if (!SourceChapter.HasValue && Tab != "paired")
        {
            if (Tab == "routes")
            {
                if (Pattern is "none" or "single" or "repeated" or "mixed" or "every") RouteFilters["pattern"] = Pattern;
                else Pattern = null;
                if (MinGap is > 0) RouteFilters["minGap"] = MinGap.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                else MinGap = null;
                if (RouteOrder is "coverage" or "chapters" or "name") RouteFilters["routeOrder"] = RouteOrder;
                else RouteOrder = null;
            }
            if (Tab == "routes" && published != null && CompareRole is { Length: > 0 } role)
            {
                try
                {
                    var search = await MatchedHistory.SearchRouteAsync(published, role, FirstChoice, SecondChoice, token,
                        Chapter, CompareScene);
                    Comparison = search.Comparison;
                    if (Comparison == null)
                    {
                        var where = CompareScene != null ? " in the selected scene" :
                            Chapter is int number ? $" in chapter {ChapterLabel(number)}" : "";
                        ComparisonMessage = $"No two scene choices appeared together{where} on the paths tested. " +
                            (search.Limited ? "Studio reached a search limit. Other paths may still have a pair." :
                                search.TriedObservation ? "Studio checked the menu again after an action in the same scene." :
                                "Try the route in Play edition.");
                    }
                }
                catch (InvalidOperationException)
                {
                    ComparisonMessage = "These choices could not be played together from the same starting point. Select the route again.";
                }
            }
            var entries = Tab switch
            {
                "quality" when source is not null && Quality is not null => QualityEntries(Quality, source),
                "speech" when book is not null => SpeechEntries(book, source, token),
                _ => new BookReviewRecords(draft, book, published?.Guide, authored).Get(Tab)
            };
            var filtered = entries.Where(entry => entry.Matches(Query, Chapter, SectionFor));
            if (Tab == "routes")
                filtered = RouteDetails.Order(filtered.Where(e => e.Route?.Matches(Pattern, MinGap) == true &&
                    (Chapter == null || e.Chapters.Contains(Chapter.Value))), RouteOrder);
            var matches = filtered.ToList();
            Total = matches.Count;
            Batch = Math.Clamp(batch, 1, Batches);
            Records = matches.Skip((Batch - 1) * PageSize).Take(PageSize).ToArray();
            if (Tab == "routes" && InspectRole != null &&
                Records.FirstOrDefault(e => e.Id == InspectRole)?.Route is { } route)
            {
                var scenes = route.Scenes.Where(s => Chapter == null || s.Chapter == Chapter).ToArray();
                ScenePages = Math.Max(1, (scenes.Length + RouteDetails.PageSize - 1) / RouteDetails.PageSize);
                // Open on the longest gap, even if it is deep into a novel.
                var focus = Array.FindIndex(scenes, s => s.LongestStretch);
                ScenePage = ScenePage > 0 ? Math.Min(ScenePage, ScenePages) : Math.Max(0, focus) / RouteDetails.PageSize + 1;
                SceneRows = scenes.Skip((ScenePage - 1) * RouteDetails.PageSize).Take(RouteDetails.PageSize).ToArray();
            }
        }
        return Page();
    }

    public async Task<IActionResult> OnGetComparisonEvidenceAsync(string id, int? chapter, string? digest,
        CancellationToken token)
    {
        if (string.IsNullOrEmpty(digest) || !ModelState.IsValid) return BadRequest();
        expectedDownloadDigest = digest;
        var review = await OnGetAsync(id, "routes", null, chapter, token: token);
        if (review is not PageResult) return review;
        if (Comparison is not { } pair) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(RouteEvidence.Write(Project?.BookId ?? Id, Title, Edition, pair), "application/json", "numa-route-comparison.json");
    }

    public async Task<IActionResult> OnPostReplayEvidenceAsync(string id, IFormFile? evidence, string? digest, CancellationToken token)
    {
        CompareRole = null;
        var review = await OnGetAsync(id, "routes", null, null, token: token);
        if (review is not PageResult || reviewedEdition == null) return NotFound();
        if (digest != reviewedEdition.Digest)
            ReplayError = "The edition changed. Choose comparison evidence for the current edition.";
        else if (!ModelState.IsValid || evidence is not { Length: > 0 and <= RouteEvidence.MaximumBytes })
            ReplayError = "Choose a Studio comparison JSON file of up to one MiB.";
        else
        {
            try
            {
                await using var input = evidence.OpenReadStream();
                ReplayResult = await RouteEvidence.ReplayAsync(reviewedEdition, input, token);
            }
            catch (InvalidDataException ex) { ReplayError = ex.Message; }
            catch (System.Text.Json.JsonException) { ReplayError = "The file does not match the Studio comparison evidence format."; }
        }
        return review;
    }

    public async Task<IActionResult> OnPostPairedAsync(Guid id, string expected, int proposal, bool approved, CancellationToken token)
    {
        try
        {
            await workspace.EditAsync(id, expected, draft =>
            {
                if (proposal < 0 || proposal >= draft.PairedRoutes.Count)
                    throw new InvalidDataException("The paired proposal is no longer available.");
                var routes = draft.PairedRoutes.ToList();
                routes[proposal] = routes[proposal] with { Approved = approved };
                return draft with { PairedRoutes = routes };
            }, token);
            return RedirectToPage(new { id, tab = "paired" });
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return await OnGetAsync(id.ToString(), "paired", null, null, token: token);
        }
    }

    private IEnumerable<ReviewEntry> SpeechEntries(BookEdition book, ImportedBook? source, CancellationToken token)
    {
        var review = HttpContext.RequestServices.GetRequiredService<SpeechReview>();
        UsesSpeechModel = review.UsesModel;
        var sections = source?.Chapters.ToLookup(chapter => chapter.Number);
        foreach (var row in review.Rank(SpeechReview.Scan(book, Chapter, token)))
        {
            token.ThrowIfCancellationRequested();
            var matching = sections?[row.Chapter].SelectMany(chapter => chapter.Paragraphs)
                .Where(paragraph => paragraph.Text.Contains(row.Quote, StringComparison.Ordinal))
                .Take(2).ToArray();
            var paragraph = matching is [var match] ? match.Id : null;
            yield return new(row.Title, "Unassigned quotation", row.Scene, row.Quote)
            {
                Chapters = [row.Chapter],
                Fields = [new("Passage offset", row.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture))],
                Evidence = [new("Check source", row.Excerpt, paragraph, row.Chapter)]
            };
        }
    }

    private static IEnumerable<ReviewEntry> QualityEntries(ImportQualityReport report,ImportedBook source)
    {
        var wanted=report.Checks.Select(c=>c.Paragraph).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var excerpts=source.Chapters.SelectMany(c=>c.Paragraphs).Where(p=>wanted.Contains(p.Id))
            .ToDictionary(p=>p.Id,p=>p.Text,StringComparer.Ordinal);
        foreach (var item in report.Checks)
        {
            string? quote=null;
            if (item.Paragraph!=null && excerpts.TryGetValue(item.Paragraph,out var passage))
            {
                var start=Math.Clamp(item.Offset-55,0,passage.Length);
                if (start<passage.Length && char.IsLowSurrogate(passage[start])) start++;
                var end=Math.Min(start+240,passage.Length);
                if (end>start && char.IsHighSurrogate(passage[end-1])) end--;
                quote=passage[start..end];
            }
            var prefix=item.Priority ? "Priority review · " : "";
            yield return new(item.Title,$"{prefix}{item.Area} · {item.Origin}",Summary:item.Reason)
            {
                Fields=item.FollowUp==null ? [] : [new("Check next",item.FollowUp)],
                Chapters=item.Section is int chapter ? [chapter] : [],
                Evidence=quote==null ? [] : [new("Check source",quote,item.Paragraph,item.Section)],
                Edit=item.Editor==null ? null : new(item.Editor,item.Index)
            };
        }
    }
}
