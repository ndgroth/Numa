using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Caching.Memory;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio.Pages;

public sealed class ProjectModel(StudioWorkspace workspace, PostgresReadingStore store, PlaytestEdition playtest) : PageModel
{
    public Task<bool> CanPublishAsync() => HttpContext?.Features.Get<PersonalStudio>() is null ? StudioAccess.CanPublishAsync(User, store) : Task.FromResult(false);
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

    public bool EditingPolicy { get; private set; }
    public PolicyInput Policy { get; private set; } = new();
    public ManuscriptCoverage? Coverage { get; private set; }
    internal IReadOnlyList<DependencyEvidence> Suggestions { get; private set; }=[];
    internal IReadOnlyDictionary<PassageDependency,int> TrialLinks { get; private set; }=new Dictionary<PassageDependency,int>();
    public string? Candidate { get; private set; }
    public ManuscriptAtlas? Atlas { get; private set; }
    public const int ReviewPageSize=12;
    public int ReviewPage { get; private set; }
    public string? Dimension { get; private set; }
    public string? Depth { get; private set; }
    public string? Find { get; private set; }
    public IReadOnlyList<EditorialIssue> WeakRoutes { get; private set; }=[];
    public IReadOnlyList<int> Connections { get; private set; }=[];
    public EditorialConnection? Reviewing { get; private set; }
    public ConsequenceTrial? Rehearsal { get; private set; }
    public string? ApprovalKey { get; private set; }
    public string? ExpectedDraft { get; private set; }
    public sealed record PolicyReference(string Id,string Label,string Detail);
    public IReadOnlyList<PolicyReference>? References { get; private set; }
    public string? ReferenceKind { get; private set; }
    public string? ReferenceSearch { get; private set; }
    public int ReferencePage { get; private set; }
    public const int ReferencePageSize = 30;

    public IActionResult OnGetAuthorPolicy(Guid id,[FromServices] IMemoryCache packages,CancellationToken token,
        string? candidate=null)
    {
        Response.Headers.CacheControl = "private, no-store";
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json"))) return NotFound();
        Book = workspace.Project(id);
        if (Book.Id != id || Book.Draft == null) return NotFound();
        Status = workspace.Status(id);
        Draft = workspace.Draft(Book);
        ExpectedDraft = Book.Draft;
        EditingPolicy = true;
        Policy = PolicyInput.From(Draft.AuthorPolicy ?? new());
        if (Book.Build==Book.Draft)
        {
            try
            {
                var book=StudioEditionCache.Get(packages,workspace.BuildPath(Book)).Book;
                var report=workspace.PlaytestReport(Book);
                var atlas=ManuscriptAtlas.For(book,token);
                Coverage=report?.NarrativeCoverage is {Version:1} checkedCoverage ?
                    checkedCoverage with {Dimensions=atlas.Coverage,Suggestions=atlas.Proposals.Count} :
                    ManuscriptIntelligence.Compile(book,Draft,token);
                Suggestions=ManuscriptIntelligence.Evidence(book,Book.Draft,token);
                TrialLinks=atlas.Connections.Select((link,i)=>(link,i))
                    .Where(x=>x.link.CanPropose).GroupBy(x=>Dependency(x.link))
                    .ToDictionary(g=>g.Key,g=>g.First().i);
                Candidate=Suggestions.FirstOrDefault(e=>e.Key==candidate)?.Key;
            }
            catch (Exception ex) when (StudioEditionCache.IsPackageError(ex))
            {
                Error="Studio could not verify the matching edition. Rebuild the draft to review its coverage.";
            }
        }
        return Page();
    }

    private static PassageDependency Dependency(EditorialConnection link)=>
        new(link.Origin,link.Action,link.Destination,link.Quote);

    public async Task<IActionResult> OnGetConsequencesAsync(Guid id,string expected,
        [FromServices] IMemoryCache packages,CancellationToken token,
        string? dimension=null,string? depth=null,string? find=null,int reviewPage=1,int? rehearse=null)
    {
        Response.Headers.CacheControl="private, no-store";
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(expected) || expected.Length>80 ||
            find?.Length>100 || reviewPage is <1 or >1000 || rehearse is <0 or >=4096 ||
            depth is not (null or "Principal" or "Supporting" or "Cameo")) return BadRequest();
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id),"project.json"))) return NotFound();
        Book=workspace.Project(id);
        if (Book.Id!=id || Book.Draft==null) return NotFound();
        if (Book.Draft!=expected || Book.Build!=expected)
            return StatusCode(409,"This manuscript has changed. Open the latest compiled revision.");
        EditingPolicy=true;
        ExpectedDraft=expected;
        ReviewPage=reviewPage;
        Dimension=dimension;
        Depth=depth;
        Find=find?.Trim();
        try
        {
            var edition=StudioEditionCache.Get(packages,workspace.BuildPath(Book));
            Atlas=ManuscriptAtlas.For(edition.Book,token);
            if (dimension!=null && !Atlas.Coverage.Any(m=>m.Category==dimension)) return BadRequest();
            bool Matches(string kind,string role,string name,string text)=>
                (dimension==null || kind==dimension) && (depth==null || role==depth) &&
                (string.IsNullOrWhiteSpace(Find) || name.Contains(Find,StringComparison.OrdinalIgnoreCase) ||
                    text.Contains(Find,StringComparison.OrdinalIgnoreCase));
            WeakRoutes=Atlas.Issues.Where(i=>Matches(i.Category,i.Depth,i.Viewpoint,i.Title))
                .Skip((reviewPage-1)*ReviewPageSize).Take(ReviewPageSize+1).ToArray();
            Connections=Atlas.Connections.Select((item,index)=>(item,index))
                .Where(x=>Matches(x.item.Category,Numa.Intelligence.ViewpointDepth.For(edition.Book,
                    edition.Scene(x.item.Origin).ViewpointId).Category,x.item.Viewpoint,
                    x.item.SourceTitle+" "+x.item.DestinationTitle+" "+x.item.Decision))
                .Skip((reviewPage-1)*ReviewPageSize).Take(ReviewPageSize+1).Select(x=>x.index).ToArray();
            if (rehearse is int number)
            {
                if (number>=Atlas.Connections.Count) return NotFound();
                Reviewing=Atlas.Connections[number];
                ApprovalKey=ManuscriptIntelligence.Evidence(edition.Book,expected,token)
                    .FirstOrDefault(e=>e.Link==Dependency(Reviewing))?.Key;
                Rehearsal=await ConsequenceRehearsal.RunAsync(edition,Reviewing,token);
            }
            return Page();
        }
        catch (Exception ex) when (StudioEditionCache.IsPackageError(ex))
        {
            return StatusCode(422,"The compiled draft could not be verified. Rebuild the current revision.");
        }
    }

    public async Task<IActionResult> OnPostAuthorPolicyAsync(Guid id,[FromForm] string expected,
        [FromForm] PolicyInput policy,[FromServices] IMemoryCache packages,CancellationToken token)
    {
        Response.Headers.CacheControl = "private, no-store";
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json"))) return NotFound();
        bool enhanced = Request.Headers.Accept == "application/json";
        IActionResult Report(string message)
        {
            if (enhanced) return new JsonResult(new { error = message }) { StatusCode = 422 };
            var result = OnGetAuthorPolicy(id,packages,token);
            Error = message;
            Policy = policy;
            ExpectedDraft = expected;
            return result;
        }
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(expected) || expected.Length > 80)
            return Report("The permissions form is incomplete. Reopen the current draft and check the settings.");
        try
        {
            var edited=policy.Read();
            if (policy.Approvals.Count>0)
            {
                var project=workspace.Project(id);
                if (project.Id!=id || project.Draft!=expected || project.Build!=expected)
                    return Report("The draft changed. Reopen it to approve connections against the current wording.");
                var edition=StudioEditionCache.Get(packages,workspace.BuildPath(project));
                edited=ManuscriptIntelligence.Approve(edition.Book,expected,edited,policy.Approvals,token);
            }
            await workspace.UpdateAuthorPolicyAsync(id,expected,edited,token);
            TempData["PolicyReceipt"] = "Permissions saved. Review the rebuilt draft before publishing.";
            if (enhanced) return new JsonResult(new { location = Url.Page("/Project","AuthorPolicy",new { id }) });
            return RedirectToPage("/Project","AuthorPolicy",new { id });
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or JsonException or
            InvalidDataException or ArgumentException or BookValidationException)
        {
            return Report(ex.Message);
        }
    }

    // Load the compiled identifiers only on demand. A reference window is
    // pinned to the same draft as the editor and contains no future outcomes.
    public IActionResult OnGetPolicyReferences(Guid id,string expected,string? kind,string? q,int referencePage,
        [FromServices] IMemoryCache packages,CancellationToken token)
    {
        Response.Headers.CacheControl = "private, no-store";
        if (!ModelState.IsValid || q?.Length > 160 || referencePage is < 0 or > 100000 ||
            kind is not (null or "character" or "scene" or "fact" or "route" or "decision" or "epilogue")) return BadRequest();
        if (!System.IO.File.Exists(Path.Combine(workspace.Folder(id), "project.json"))) return NotFound();
        Book = workspace.Project(id);
        if (Book.Id != id || Book.Draft == null) return NotFound();
        EditingPolicy = true;
        ExpectedDraft = expected;
        References = [];
        ReferenceKind = kind ?? "character";
        ReferenceSearch = q?.Trim();
        ReferencePage = Math.Max(1,referencePage);
        if (Book.Draft != expected || Book.Build != expected)
        {
            Error = "This list needs a matching build. Open the latest draft and prepare it before looking up IDs.";
            return Page();
        }
        try
        {
            var book = StudioEditionCache.Get(packages,workspace.BuildPath(Book)).Book;
            var query = ReferenceSearch;
            References = ListReferences(book,ReferenceKind).Where(row =>
            {
                token.ThrowIfCancellationRequested();
                return string.IsNullOrEmpty(query) || row.Id.Contains(query,StringComparison.OrdinalIgnoreCase) ||
                    row.Label.Contains(query,StringComparison.OrdinalIgnoreCase) || row.Detail.Contains(query,StringComparison.OrdinalIgnoreCase);
            }).Skip((ReferencePage-1)*ReferencePageSize).Take(ReferencePageSize + 1).ToArray();
        }
        catch (Exception ex) when (StudioEditionCache.IsPackageError(ex))
        {
            Error = "Studio couldn’t verify the compiled edition. Rebuild the draft and try again.";
        }
        return Page();
    }

    private static IEnumerable<PolicyReference> ListReferences(BookEdition book,string kind)
    {
        if (kind == "character")
            return book.Characters.Select(c => new PolicyReference(c.Id,c.Name,"Character"))
                .Concat(book.Scenes.Select(s => new PolicyReference(s.ViewpointId,s.ViewpointName ?? s.ViewpointId,"Viewpoint")))
                .Concat(book.Scenes.SelectMany(s => s.People).Select(p => new PolicyReference(p.Id,p.Name,"In a scene")))
                .DistinctBy(c=>c.Id,StringComparer.Ordinal);
        if (kind == "scene")
            return book.Scenes.Select(s => new PolicyReference(s.Id,s.Title,$"Chapter {s.Chapter} · {s.ViewpointName}"));
        if (kind == "decision")
            return book.Scenes.SelectMany(s=>s.Actions).Concat(book.Rules.Select(r=>r.Action))
                .GroupBy(a=>a.Id,StringComparer.Ordinal).Where(g=>g.Count()==1 &&
                    !g.First().IsReaderControl && !ReadingControls.Utility(g.First()))
                .Select(g=>new PolicyReference(g.Key,g.First().Label,"Published decision"));
        if (kind == "route")
        {
            var actions = book.Scenes.SelectMany(s => s.Actions.Select(a => (Scene:s, Action:a)));
            var ids = actions.Select(p=>p.Action.Id).Concat(book.Rules.Select(r=>r.Action.Id))
                .CountBy(id=>id,StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
            return actions.Where(p=>p.Action.To != null && p.Action.To != p.Scene.Id &&
                    !ReadingControls.Utility(p.Action) && ids[p.Action.Id] == 1)
                .Select(p=>new PolicyReference(p.Action.Id,p.Action.Label,$"Chapter {p.Scene.Chapter} · {p.Scene.Title}"));
        }
        return book.Facts.Where(f=>kind != "epilogue" || f.ReaderVisible)
            .Select(f=>new PolicyReference(f.Id,f.Label,f.ReaderVisible ? "Reader-visible fact" : "Private fact"));
    }

    public sealed class ClosingInput
    {
        public string? Group { get; set; }
        public int Priority { get; set; }
        public string Kind { get; set; }="epilogue";
        public string? Character { get; set; }
        public string? Question { get; set; }
        public string? Text { get; set; }
        public string? Requires { get; set; }
        public string? Forbids { get; set; }
        public string? Decisions { get; set; }
        public bool Remove { get; set; }
        internal static List<ClosingInput> Rows(AuthorPolicy policy)
        {
            var rows=(policy.ClosingRules ?? []).Select(rule=>new ClosingInput
            {
                Group=rule.Group,Priority=rule.Priority,Kind=rule.Kind,Character=rule.CharacterId,
                Question=rule.Question,Text=rule.Text,Requires=string.Join("\n",rule.Requires),
                Forbids=string.Join("\n",rule.Forbids),Decisions=string.Join("\n",rule.Decisions)
            }).ToList();
            if (rows.Count<64) rows.Add(new());
            return rows;
        }
    }

    public sealed class PolicyInput
    {
        [BindRequired] public bool PreserveProse { get; set; }
        [BindRequired] public bool AdditionalDialogue { get; set; }
        [BindRequired] public bool AutonomousBehaviour { get; set; }
        [BindRequired] public bool NewCharacters { get; set; }
        [BindRequired] public bool HistoricalChanges { get; set; }
        [BindRequired] public bool NewRelationships { get; set; }
        [BindRequired] public bool CentralDeaths { get; set; }
        [BindRequired] public bool AlternativeSequences { get; set; }
        [BindRequired] public bool AlternativeEndings { get; set; }
        [BindRequired] public bool Epilogue { get; set; }
        [BindRequired] public bool Reconvergence { get; set; }
        [BindRequired] public bool PersonalityChanges { get; set; }
        [BindRequired] public string? ProtectedCharacters { get; set; }
        [BindRequired] public string? ProtectedScenes { get; set; }
        [BindRequired] public string? ProtectedFacts { get; set; }
        [BindRequired] public string? RoutePurposes { get; set; }
        [BindRequired] public string? Dependencies { get; set; }
        public List<string> Approvals { get; set; }=[];
        [BindRequired] public string? EpiloguePassages { get; set; }
        [BindRequired] public int ClosingCount { get; set; }
        public List<ClosingInput> Rules { get; set; }=[];

        private static string Pairs(IReadOnlyDictionary<string,string> values) =>
            string.Join("\n",values.Select(p=>$"{p.Key} = {p.Value}"));

        internal static PolicyInput From(AuthorPolicy value) => new()
        {
            PreserveProse=value.PreserveProse, AdditionalDialogue=value.AdditionalDialogue,
            AutonomousBehaviour=value.AutonomousBehaviour, NewCharacters=value.NewCharacters,
            HistoricalChanges=value.HistoricalChanges, NewRelationships=value.NewRelationships,
            CentralDeaths=value.CentralDeaths, AlternativeSequences=value.AlternativeSequences,
            AlternativeEndings=value.AlternativeEndings, Epilogue=value.Epilogue,
            Reconvergence=value.Reconvergence, PersonalityChanges=value.PersonalityChanges,
            ProtectedCharacters=string.Join("\n",value.ProtectedCharacters),
            ProtectedScenes=string.Join("\n",value.ProtectedScenes),
            ProtectedFacts=string.Join("\n",value.ProtectedFacts),
            RoutePurposes=Pairs(value.RoutePurposes), EpiloguePassages=Pairs(value.EpiloguePassages),
            Dependencies=string.Join("\n",(value.PassageDependencies ?? []).Select(x=>
                $"{x.Origin} | {x.Action} | {x.Destination} | {x.Quote}")),
            Rules=ClosingInput.Rows(value)
        };

        private static string[] Lines(string? text) =>
            (text ?? "").Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        private static IReadOnlyDictionary<string,string> ParsePairs(string? text,string field)
        {
            var result = new Dictionary<string,string>(StringComparer.Ordinal);
            foreach (var line in Lines(text))
            {
                var separator = line.IndexOf('=');
                if (separator <= 0 || separator == line.Length-1)
                    throw new InvalidDataException($"{field} needs one ID and one value per line, separated by =.");
                if (!result.TryAdd(line[..separator].Trim(),line[(separator+1)..].Trim()))
                    throw new InvalidDataException($"{field} contains a repeated ID. Keep one entry for each ID.");
            }
            return result;
        }

        private IReadOnlyList<ClosingRule>? ReadRules()
        {
            if (ClosingCount!=Rules.Count || Rules.Count>64)
                throw new InvalidDataException("Reload the permissions editor to check the closing passages.");
            var result=new List<ClosingRule>();
            foreach (var row in Rules)
            {
                if (row.Remove || row is {Group:null,Priority:0,Kind:"epilogue",Text:null,Question:null,
                    Character:null,Requires:null,Forbids:null,Decisions:null}) continue;
                if (string.IsNullOrWhiteSpace(row.Group) || string.IsNullOrWhiteSpace(row.Text))
                    throw new InvalidDataException("Give each closing passage a group and approved wording.");
                result.Add(new(row.Group.Trim(),row.Priority,row.Kind,row.Text.Trim())
                {
                    Requires=Lines(row.Requires),Forbids=Lines(row.Forbids),Decisions=Lines(row.Decisions),
                    CharacterId=row.Character?.Trim(),Question=row.Question?.Trim()
                });
            }
            return result.Count==0 ? null : result;
        }

        private IReadOnlyList<PassageDependency>? ReadDependencies()
        {
            var result=new List<PassageDependency>();
            foreach (var line in Lines(Dependencies))
            {
                if (line.Split('|',4,StringSplitOptions.TrimEntries) is not [var origin,var action,var destination,var quote])
                    throw new InvalidDataException("Give the source scene, action, later scene and quotation on each line.");
                result.Add(new(origin,action,destination,quote));
            }
            return result.Count==0 ? null : result;
        }

        internal AuthorPolicy Read() => new()
        {
            PreserveProse=PreserveProse, AdditionalDialogue=AdditionalDialogue, AutonomousBehaviour=AutonomousBehaviour,
            NewCharacters=NewCharacters, HistoricalChanges=HistoricalChanges, NewRelationships=NewRelationships,
            CentralDeaths=CentralDeaths, AlternativeSequences=AlternativeSequences, AlternativeEndings=AlternativeEndings,
            Epilogue=Epilogue, Reconvergence=Reconvergence, PersonalityChanges=PersonalityChanges,
            ProtectedCharacters=Lines(ProtectedCharacters), ProtectedScenes=Lines(ProtectedScenes),
            ProtectedFacts=Lines(ProtectedFacts), RoutePurposes=ParsePairs(RoutePurposes,"Route purposes"),
            PassageDependencies=ReadDependencies(),
            EpiloguePassages=ParsePairs(EpiloguePassages,"Epilogue passages"), ClosingRules=ReadRules()
        };
    }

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
            ".txt" => "text/plain; charset=utf-8",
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
        catch (HttpRequestException)
        {
            Error = "Studio couldn’t reach the service. Check the saved draft and your connection before retrying.";
            return OnGet(id);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or JsonException or InvalidDataException or
            ArgumentException or System.Data.Common.DbException or BookValidationException)
        { Error = ex.Message; return OnGet(id); }
    }
}
