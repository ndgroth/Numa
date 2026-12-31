using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Caching.Memory;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(RouteEvidence.MaximumBytes + 64 * 1024)]
public sealed class ReviewModel(StudioWorkspace workspace, IMemoryCache packages, PlaytestEdition playtest,
    PostgresReadingStore? store=null) : PageModel
{
    public static IReadOnlyList<(string Id, string Label, string Title)> Tabs { get; } =
    [
        ("overview", "Checks", "Validation"),
        ("quality", "Import", "Import quality"),
        ("benchmark", "Compare", "Benchmark"),
        ("editorial", "Editorial", "Editorial review"),
        ("analysis", "AI", "AI analysis"),
        ("characters", "Cast", "Characters"),
        ("network", "Network", "Social network"),
        ("themes", "Themes", "Themes and relationships"),
        ("events", "Events", "Events"),
        ("routes", "Routes", "Character routes"),
        ("items", "Items", "Items"),
        ("arcs", "Arcs", "Story arcs"),
        ("progression", "Progress", "Progression"),
        ("situations", "Situations", "Tracked situations"),
        ("environments", "Places", "Environments"),
        ("speech", "Speakers", "Speaker review"),
        ("paired", "Together", "Read together")
    ];

    public string Id { get; private set; } = "";
    public StudioProject? Project { get; private set; }
    public StudioStatus? Status { get; private set; }
    public EditionPlaytestReport? Report { get; private set; }
    public IReadOnlyList<string> SuppliedNames { get; private set; } = [];
    public string? SuppliedProfile { get; private set; }
    public ImportQualityReport? Quality { get; private set; }
    internal EditorialQuality? Editorial { get; private set; }
    internal WholeBookReview? WholeBook { get; private set; }
    internal CausalStudy? Causality { get; private set; }
    internal EditorialRouting? Routing { get; private set; }
    internal InitiativeStudy? ReviewedGoals { get; private set; }
    internal GoalRevisitCoverage? GoalCoverage { get; private set; }
    internal AmbitionStudy? ReviewedAmbitions { get; private set; }
    internal AmbitionCoverage? AmbitionCoverage { get; private set; }
    internal bool NetworkAvailable { get; private set; }
    internal EditorialReview? Direction { get; private set; }
    internal BenchmarkView? Benchmark { get; private set; }
    [BindProperty(SupportsGet = true)] public string? CompareBook { get; set; }
    [BindProperty(SupportsGet = true)] public string? EditorialView { get; set; }
    internal CastNetworkReport? Network { get; private set; }
    internal ThemeReview? Themes { get; private set; }
    internal LiteraryMapView? LiteraryMap { get; private set; }
    [BindProperty(SupportsGet=true)] public string? MapArea { get; set; }
    [BindProperty(SupportsGet=true)] public string? MapKind { get; set; }
    [BindProperty(SupportsGet=true)] public string? MapViewpoint { get; set; }
    [BindProperty(SupportsGet=true)] public string? MapEvidence { get; set; }
    [BindProperty(SupportsGet=true)] public string? MapState { get; set; }
    [BindProperty(SupportsGet=true)] public string? MapMotif { get; set; }
    [BindProperty(SupportsGet=true)] public int? MapChapter { get; set; }
    [BindProperty(SupportsGet=true)] public int? MapPage { get; set; }
    internal ExpansionLeads? ExpansionSearchResult { get; private set; }
    internal bool CanSearchExpansions => reviewedEdition?.AudienceAge>=18 && Themes is {Index.Length:>0} &&
        playtest.ExpansionReference is {} path && System.IO.File.Exists(path);
    internal string? SearchUnavailable { get; private set; }
    internal ThemeRehearsal? ResponsePlans { get; private set; }
    internal RehearsalResult? Rehearsed { get; private set; }
    internal SpokenTrial? SpeechExample { get; private set; }
    internal VoiceTrial? VoiceExample { get; private set; }
    internal int? SelectedVoice { get; private set; }
    internal string? VoiceRequest { get; private set; }
    internal ThemeAnnotation? SpeechSite { get; private set; }
    internal string? TrialWords { get; private set; }
    internal string? TrialMood { get; private set; }
    internal InterpretationTrace[] Interpretations { get; private set; }=[];
    internal List<(ThemeAnnotation Note,InterpretationTrace Trace,ReturnComparison? Revisit,ExpectationComparison? Change,
        SubtextComparison? Subtext,AttentionComparison? Attention,AdaptationComparison? Adaptation,
        ExchangeComparison? Exchange)> ChapterExamples { get; }=[];
    [BindProperty(SupportsGet=true)] public int? Contrast { get; set; }
    [BindProperty(SupportsGet=true)] public int? Rehearse { get; set; }
    [BindProperty(SupportsGet=true)] public int? CompareChapter { get; set; }
    [BindProperty(SupportsGet=true)] public string? Counterpart { get; set; }
    internal CharacterAttitude? FocusedAttitude { get; private set; }
    internal PlayedViewpoint?[] PairedViews { get; private set; }=[];
    [BindProperty(SupportsGet=true)] public string? FirstTrait { get; set; }
    [BindProperty(SupportsGet=true)] public string? SecondTrait { get; set; }
    [BindProperty(SupportsGet=true)] public string? FirstLevel { get; set; }
    [BindProperty(SupportsGet=true)] public string? SecondLevel { get; set; }
    internal IReadOnlyList<string> NetworkNames { get; private set; } = [];
    [BindProperty(SupportsGet = true)] public string? NetworkView { get; set; }
    [BindProperty(SupportsGet = true)] public string? Member { get; set; }
    internal ConsequencePlanReview? ConsequencePlans { get; private set; }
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
    private IReadOnlyDictionary<string, (int Number, string Text)>? paragraphs;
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

    public int? SectionFor(string paragraph) => paragraphs?.TryGetValue(paragraph, out var row) == true ? row.Number : null;

    private bool PlanCitationsMatch(ConsequencePlanReview review, StudioDraft draft)
    {
        bool Cited(StudioEvidence evidence, int chapter) =>
            evidence is { ParagraphId.Length: > 0, Quote.Length: > 0 } &&
            paragraphs?.TryGetValue(evidence.ParagraphId, out var row) == true && row.Number == chapter &&
            row.Text.Contains(evidence.Quote, StringComparison.Ordinal);

        foreach (var plan in review.Plans)
        {
            var origin = draft.Scenes.Find(s => s.Viewpoint == plan.Viewpoint && s.Order == plan.Order);
            var later = draft.Scenes.Find(s => s.Viewpoint == plan.Viewpoint && s.Order == plan.LaterOrder);
            if (origin == null || later == null || !Cited(plan.First.Earlier, origin.Chapter) ||
                !Cited(plan.Second.Earlier, origin.Chapter) || !Cited(plan.First.Later, later.Chapter) ||
                !Cited(plan.Second.Later, later.Chapter)) return false;
        }
        return true;
    }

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
                await authored.LoadAsync(Edition,id,Tab=="characters" ||
                    Tab is "network" or "editorial" or "themes" && sourceChapter==null,token);
                if (Tab=="characters")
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
                else if (Tab=="network" && HasManuscript)
                    Network=await authored.PublishedNetworkAsync(Edition,token);
                else if (Tab=="editorial" && HasManuscript && published!=null)
                    Direction=await EditorialReview.PublishedAsync(authored,published,token);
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
            paragraphs = source.Chapters.SelectMany(section => section.Paragraphs.Select(paragraph => (paragraph.Id, section.Number, paragraph.Text)))
                .ToDictionary(paragraph => paragraph.Id, paragraph => (paragraph.Number, paragraph.Text), StringComparer.Ordinal);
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
                if (Tab is "overview" or "quality" or "editorial" or "benchmark" or "themes" || Tab=="events" &&
                    (draft?.Initiatives is { Version:3 } || draft?.Ambitions!=null))
                {
                    try { Report = workspace.PlaytestReport(Project); }
                    catch (Exception ex) when (StudioEditionCache.IsPackageError(ex))
                    { Findings.Add($"Could not load the saved playtest report. {ex.Message}"); }
                }
            }
        }
        else return NotFound();

        token.ThrowIfCancellationRequested();
        NetworkAvailable=authored==null
            ? source!=null && draft is { IncludesCompleteSource:true } &&
                (draft.Literary==null || draft.Literary.SourceHash==source.Sha256)
            : HasManuscript && authored.Manifest?.Edition==Edition;
        if (Tab=="editorial" && NetworkAvailable && draft!=null && source!=null)
            Direction=EditorialReview.Imported(draft,source,Findings,token,
                CurrentEventPlaytest() ? playablePackage : null);
        if (Direction!=null && Direction.Views.Any(v=>v.Id==EditorialView))
            RouteFilters["editorialView"]=EditorialView!;
        else EditorialView=null;
        if (Tab=="network" && NetworkAvailable && authored==null)
            Network=CastNetwork.Build(draft!,source!,token);
        if (Network!=null)
        {
            NetworkNames=BookReviewRecords.NetworkNames(Network);
            if (BookReviewRecords.NetworkViews.Any(v=>v.Id==NetworkView)) RouteFilters["networkView"]=NetworkView!;
            else NetworkView=null;
            if (Member!=null && NetworkNames.Contains(Member,StringComparer.Ordinal)) RouteFilters["member"]=Member;
            else Member=null;
        }
        bool CurrentEventPlaytest() =>
            source!=null && Report!=null && Project is { Build:{} build } && build==Project.Draft &&
            Report.BookId==Project.BookId && Report.Edition==Project.Edition && Report.Quality?.SourceSha256==source.Sha256 &&
            playablePackage!=null && Report.CheckedBookDigest==Convert.ToHexString(playablePackage.BookDigest.Span) &&
            Report.CheckedWorldDigest==Convert.ToHexString(playablePackage.WorldDigest.Span);

        if (Tab=="themes" && !SourceChapter.HasValue)
        {
            var report=authored!=null ? await authored.PublishedRelationshipsAsync(Edition,token)
                : workspace.Relationships(Project!.Id);
            var cast=authored!=null && report!=null ? await authored.PublishedIdentitiesAsync(token) : null;
            if (authored!=null) Findings.AddRange(authored.Findings.Except(Findings).ToArray());
            var current=Project==null || Project.Build==Project.Draft;
            var tested=current && playablePackage!=null && Report?.BookId==Project?.BookId &&
                Report?.Edition==Edition && Report.CheckedBookDigest==Convert.ToHexString(playablePackage.BookDigest.Span) &&
                Report.CheckedWorldDigest==Convert.ToHexString(playablePackage.WorldDigest.Span);
            if (authored?.Manifest?.Manuscript is {} manuscript &&
                published!=null && playtest.RehearsalPath is {} path && System.IO.File.Exists(path))
            {
                try
                {
                    var reviewedThemes=await ThemeRehearsal.LoadAsync(path,published.Book,manuscript.Sha256,token);
                    // Material evidence is useful even for an edition without
                    // a cast register. Relationship rehearsals still need both.
                    ResponsePlans=report!=null && cast!=null ? reviewedThemes : reviewedThemes with { Proposals=[] };
                    if (Contrast is int contrastNumber)
                    {
                        if (contrastNumber<1 || contrastNumber>ResponsePlans.Comparisons.Count) return BadRequest();
                        var pair=ResponsePlans.Comparisons[contrastNumber-1];
                        var probe=new AgencyPlaytest(published.Book,published.StartReading);
                        Interpretations=[probe.Inspect(pair.First,token),probe.Inspect(pair.Second,token)];
                    }
                    if (Rehearse is int number)
                    {
                        if (number<1 || number>ResponsePlans.Proposals.Count || report==null || cast==null) return BadRequest();
                        Rehearsed=ThemeRehearsal.Run(ResponsePlans.Proposals[number-1],published.Book,
                            published.StartReading,report,cast,token);
                    }
                }
                catch (Exception ex) when (StudioEditionCache.IsPackageError(ex))
                {
                    Findings.Add("The private response rehearsal could not be verified. Check the edition and cited passages.");
                }
            }
            Themes=new(report,draft,source,current ? published?.Book : null,tested ? Report?.Responses : null,Member,cast,token)
                {WardrobeNotes=ResponsePlans?.WardrobeNotes ?? [],Annotations=ResponsePlans?.Chapters ?? []};
            if (CompareChapter is int testedChapter)
            {
                if (published==null || !Themes.Index.Any(s=>s.Scene.Chapter==testedChapter)) return BadRequest();
                Themes.SelectedChapter=testedChapter;
                var tester=new AgencyPlaytest(published.Book,published.StartReading);
                if (Counterpart!=null)
                {
                    if ((cast ?? draft?.CastIdentities) is not {} identities ||
                        Themes.Attitudes.SingleOrDefault(a=>a.From==Themes.Member && a.ToId==Counterpart &&
                            a.ParallelChapters.Contains(testedChapter)) is not {} attitude) return BadRequest();
                    FocusedAttitude=attitude;
                    PairedViews=[tester.PlayViewpoint(Themes.Index,identities,attitude.FromId,testedChapter,token),
                        tester.PlayViewpoint(Themes.Index,identities,attitude.ToId,testedChapter,token)];
                }
                Themes.Walk=tester.WalkThemes(Themes.Index,testedChapter,token,true,cast ?? draft?.CastIdentities);
                foreach(var note in Themes.Annotations.Where(a=>a.Chapter==testedChapter).Take(3))
                    ChapterExamples.Add((note,tester.Inspect(note.Site,token,note),tester.CompareReturn(note,token),
                        tester.CompareExpectation(note,Themes.Annotations,token),tester.CompareSubtext(note,Themes.Annotations,token),
                        tester.CompareAttention(note,Themes.Annotations,token),
                        tester.CompareAdaptation(note,Themes.Annotations,token),tester.CompareExchange(note,token)));
            }
            if (Themes.Member!=null) RouteFilters["member"]=Themes.Member;
            Member=Themes.Member;
            Themes.Compare(FirstTrait,SecondTrait,FirstLevel,SecondLevel);
            if (current && published!=null && Themes.Comparison==null)
                LiteraryMap=new(this,Themes,published,token);
            if (Themes.Comparison is {} contrast)
            {
                RouteFilters["firstTrait"]=contrast.First;
                RouteFilters["secondTrait"]=contrast.Second;
                if (contrast.Row!=null && contrast.Column!=null)
                {
                    RouteFilters["firstLevel"]=contrast.Row;
                    RouteFilters["secondLevel"]=contrast.Column;
                }
            }
        }
        if (Tab=="benchmark" && !SourceChapter.HasValue && published!=null)
        {
            if (Project==null)
                Benchmark=await BenchmarkView.PublishedAsync(published,CompareBook,playtest,store,Findings,token);
            else if (NetworkAvailable && draft!=null && source!=null && playablePackage!=null &&
                Project.Build==Project.Draft && published.Book.Id==Project.BookId && published.Book.Edition==Project.Edition)
                Benchmark=await BenchmarkView.DraftAsync(playablePackage,draft,source,Report,CurrentEventPlaytest(),
                    playtest,store,Findings,token);
        }

        if (Tab=="editorial" && Direction?.Choices is {Version:2,Verified.Count:>0} choices && CurrentEventPlaytest() &&
            Report?.DecisionReplay is {} replay && replay.Matches(choices))
            Direction.Replay=replay;

        if (Tab is "events" or "quality" or "network" && source!=null && draft?.Ambitions is {} ambitions)
        {
            if (ambitions.SourceHash!=source.Sha256 || AmbitionReview.Problems(draft,source).Count!=0)
                Findings.Add("Studio could not verify the character ambitions. Rebuild the draft to check the characters and their evidence.");
            else if (ambitions.Plans.Count>0)
            {
                ReviewedAmbitions=ambitions;
                if (Report?.Ambitions is {} tested)
                {
                    if (CurrentEventPlaytest() && BookReviewRecords.ValidAmbitionCoverage(ambitions,tested))
                        AmbitionCoverage=tested;
                    else
                        Findings.Add("The playtest for character ambitions does not match this draft. Run a new playtest.");
                }
            }
        }
        if (Tab is "events" or "quality" && source!=null && draft?.Initiatives is { Version:3 } goals)
        {
            if (draft.Literary?.SourceHash!=source.Sha256 || InitiativeReview.Problems(draft,source).Count!=0)
                Findings.Add("Studio could not verify the goals across chapters. Rebuild the draft to check the characters and their evidence.");
            else
            {
                ReviewedGoals=goals;
                if (Report?.Requests?.Revisits is {} coverage)
                {
                    if (CurrentEventPlaytest() && BookReviewRecords.ValidGoalCoverage(goals,coverage))
                        GoalCoverage=coverage;
                    else
                        Findings.Add("The playtest for goals across chapters does not match this draft. Run a new playtest.");
                }
            }
        }
        if (Tab is "analysis" or "quality" && source != null && draft?.Literary is { WholeBook: { } review } reading)
        {
            if (reading.SourceHash == source.Sha256 && WholeBookAnalysis.Valid(review,source))
                WholeBook = review;
            else
                Findings.Add("Studio could not verify the whole book review against this manuscript. Rebuild the draft before using those interpretations.");
        }
        if (Tab is "analysis" or "quality" && source != null && draft?.Causality is { } study)
        {
            if (CausalReading.Valid(draft,source))
                Causality = study;
            else
                Findings.Add("Studio could not verify the causal readings against this manuscript. Rebuild the draft to check the links again.");
        }
        if (Tab is "analysis" or "quality" && source != null && draft?.Routing is { } routing)
        {
            if ((draft.Causality == null || Causality != null) && EditorialOrchestration.Valid(draft,source))
                Routing = routing;
            else
                Findings.Add("Studio could not verify the specialist review for this manuscript. Rebuild the draft to review these decisions.");
        }
        if (Tab is "analysis" or "quality" && source != null && draft?.ConsequencePlans is { } plans)
        {
            if (WholeBook != null && plans.Matches(draft) && PlanCitationsMatch(plans,draft))
                ConsequencePlans = plans;
            else
                Findings.Add("Studio could not verify the consequence plans for this draft. Rebuild the draft to check the choices again.");
        }
        if (source!=null && draft!=null && Tab is "overview" or "quality")
        {
            if (Tab == "quality" && Report?.Editorial is { } editorial)
            {
                if (editorial is { Version:1,Checks.Count: >0 and <=32 } && editorial.SourceHash == source.Sha256 &&
                    Project is { Build: { } current } && current == Project.Draft &&
                    Report.BookId == Project.BookId && Report.Edition == Project.Edition &&
                    playablePackage != null && Report.CheckedBookDigest == Convert.ToHexString(playablePackage.BookDigest.Span) &&
                    Report.CheckedWorldDigest == Convert.ToHexString(playablePackage.WorldDigest.Span) &&
                    (draft.Literary?.WholeBook == null || WholeBook != null))
                    Editorial = editorial;
                else
                    Findings.Add("The editorial checks could not be verified for this draft. Rebuild it to refresh the assessment.");
            }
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
        else if (!SourceChapter.HasValue && Tab is not ("paired" or "benchmark"))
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
                "themes" when Themes!=null => Themes.Entries(token),
                "editorial" when Direction!=null => Direction.Entries(EditorialView),
                "network" when Network!=null => BookReviewRecords.NetworkEntries(Network,NetworkView,Member,authored!=null),
                "quality" when source is not null && Quality is not null => QualityEntries(Quality, source),
                "speech" when book is not null => SpeechEntries(book, source, token),
                _ => new BookReviewRecords(draft, book, published?.Guide, authored, WholeBook, ConsequencePlans,
                    Causality, Routing, ReviewedGoals, GoalCoverage, ReviewedAmbitions, AmbitionCoverage).Get(Tab)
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

    public async Task<IActionResult> OnPostTryVoiceAsync(string id,[FromForm] string? digest,
        [FromForm] int voiceNumber,[FromForm] string? voiceWords,CancellationToken token)
    {
        if (!ModelState.IsValid || string.IsNullOrEmpty(digest) || voiceNumber<1 ||
            voiceWords is not {Length:>=1 and <=600} || voiceWords.Any(char.IsControl)) return BadRequest();
        var page=await OnGetAsync(id,"themes",null,null,token:token);
        if (page is not PageResult) return page;
        if (reviewedEdition==null || digest!=ReplayDigest)
            return StatusCode(409,"The edition changed. Reopen the period to try these words.");
        if (ResponsePlans==null || voiceNumber>ResponsePlans.Voices.Count) return BadRequest();
        SelectedVoice=voiceNumber;
        VoiceRequest=voiceWords.Trim();
        VoiceExample=new AgencyPlaytest(reviewedEdition.Book,reviewedEdition.StartReading)
            .CompareVoice(ResponsePlans.Voices[voiceNumber-1],token,VoiceRequest);
        return page;
    }

    public async Task<IActionResult> OnPostTrySpeechAsync(string id,[FromForm] string? digest,
        [FromForm] int trialChapter,[FromForm] string? trialWords,[FromForm] string? trialMood,CancellationToken token)
    {
        if (!ModelState.IsValid || string.IsNullOrEmpty(digest) || trialChapter<1 ||
            trialWords is not {Length:>=1 and <=600} || trialWords.Any(char.IsControl) ||
            trialMood is not (null or "amused" or "angry")) return BadRequest();
        CompareChapter=trialChapter;
        var page=await OnGetAsync(id,"themes",null,null,token:token);
        if (page is not PageResult) return page;
        if (reviewedEdition==null || digest!=ReplayDigest)
            return StatusCode(409,"The edition changed. Reopen the chapter to try the exchange.");
        if (ChapterExamples.Where(e=>e.Note.Exchange!=null).ToArray() is not [var site]) return BadRequest();
        SpeechSite=site.Note;
        TrialWords=trialWords.Trim();
        TrialMood=trialMood;
        var probe=new AgencyPlaytest(reviewedEdition.Book,reviewedEdition.StartReading);
        SpeechExample=probe.TrySpeech(site.Note,TrialWords,trialMood,token);
        return page;
    }

    public async Task<IActionResult> OnPostFindExpansionsAsync(string id,string? digest,int? searchChapter,CancellationToken token)
    {
        var result=await OnGetAsync(id,"themes",null,null,token:token);
        if (result is not PageResult || !CanSearchExpansions || Themes==null ||
            digest!=ReplayDigest || searchChapter!=null && !Themes.Index.Any(t=>t.Scene.Chapter==searchChapter))
            return BadRequest();
        try
        {
            ExpansionSearchResult=await ExpansionSearch.FindAsync(Themes.Expansions,playtest.ExpansionReference!,searchChapter,token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is InvalidDataException or IOException or
            HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            SearchUnavailable="Local similarity search is unavailable. Check the example file and the installed embedding model. The evidence review below is still available.";
        }
        return result;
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
