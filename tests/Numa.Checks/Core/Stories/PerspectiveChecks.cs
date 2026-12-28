using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PerspectiveChecks
{
    private const string Private = "The broker might be running a confidence trick.";
    private const string Shortcut = "Take the lower stairs";
    private const string Token = "ash token";
    private const string Tally = "black tally";

    private sealed record Passage(string Text, string? Actor = null, string? Aspect = null, string? Kind = null,
        string Topic = Token, string? Toward = null, int? Earlier = null);

    private static readonly Passage[] Story =
    [
        new("Pavel walked to the counter and Rina waited beside him."),
        new("Rina recognized the ash token as her father's seal.", "Rina", "knowledge", "knows"),
        new("Rina pretended to Pavel that the ash token was worthless.", "Rina", "deceive", "pretends", Token, "Pavel"),
        new("Rina kept the origin of the ash token from Pavel.", "Rina", "deceive", "withholds", Token, "Pavel"),
        new("Rina thought Pavel already knew where the ash token came from.", "Rina", "belief", "estimates", Token, "Pavel"),
        new("Rina told Pavel the black tally was the ash token bearing her father's seal.", "Rina", "disclosure", "tells", Tally, "Pavel", 2),
        new("Pavel heard Rina repeat that the black tally was her father's seal.", "Pavel", "disclosure", "heard", Tally, "Rina"),
        new("Pavel suspected Rina was wrong about the black tally.", "Pavel", "belief", "suspects", Tally),
        new("Pavel decided he would ask Rina to weigh the black tally.", "Pavel", "intention", "intends", Tally),
        new("Pavel believed Rina was right about the black tally.", "Pavel", "belief", "believes", Tally),
        new("Pavel withdrew his belief in Rina's account of the black tally.", "Pavel", "change", "retracts", Tally, Earlier:10)
    ];

    private static ImportedBook Manuscript() => new("Exchange.md", "exchange", Story.Length,
            Story.Select((line,i) => new ImportedChapter(i+1, $"Day {i+1}",
                [new($"p{i+1}", i+1, i+1, line.Text)])).ToArray(), []);

    // Benchmark the two character-study passes with the same attributed
    // passages as the deterministic test. Neither pass sees the answer key.
    internal static async Task LocalAsync(string model)
    {
        var source = Manuscript();
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var provider = new StudyAudit(new LiteraryAudit.LocalAnalysis(http,installed.Name));
        var root = Directory.CreateTempSubdirectory("numa-perspective-study-");
        try
        {
            var input = Draft(source);
            var study = await CharacterStudies.EnrichAsync(input,source,provider,root.FullName,provider,default);
            Check.That(CharacterStudies.Problems(study,source).Count == 0,"valid local study");
            var cast = study.Cast.Where(c => c.Id != FullBookCompiler.BaselineId).ToArray();
            foreach (var actor in cast)
            foreach (var challenge in actor.Study?.Debate?.Challenges ?? [])
            {
                var row = actor.Study!.Findings[challenge.Finding];
                Console.WriteLine($"Review {actor.Name}, chapter {row.Chapter} against {challenge.CounterChapter} · " +
                    $"{challenge.PriorDecision ?? "unchanged"} → {challenge.Decision} · " +
                    $"{challenge.Causality?.Mechanism} {challenge.Causality?.Timing} {challenge.Causality?.Feasibility} " +
                    $"{challenge.Causality?.Effect} · original state cited {challenge.Causality?.Actual != null}");
            }
            var folder = Path.Combine(root.FullName,"edition");
            EditionCompiler.Write(folder,"exchange","1.0","At the exchange","Writer",study,source,cast.Select(c => c.Id).ToArray());
            var book = StoryPackage.Load(folder).Book;
            var results = book.Scenes.SelectMany(s => s.Perspectives.Select(p =>
                (s.Chapter,Actor:cast.Single(c => c.Id == s.ViewpointId).Name,p.Kind,
                 Other:cast.SingleOrDefault(c => c.Id == p.TowardId)?.Name,p.Topic))).ToArray();
            int matched = 0;
            foreach (var (index,row) in Story.Index().Where(e => e.Item.Actor != null))
            {
                var observed = results.Where(e => e.Chapter == index+1).ToArray();
                if (observed.Any(e => e.Actor == row.Actor && e.Kind == row.Kind && e.Other == row.Toward)) matched++;
                Console.WriteLine($"Chapter {index+1} expected {row.Actor} {row.Kind} {row.Toward}. " +
                    string.Join(", ",observed.Select(e => $"{e.Actor} {e.Kind} {e.Other} ({e.Topic})")));
            }
            Console.WriteLine($"{installed.Name} · {matched}/{Story.Length-1} expected categories and directions recovered from attributed passages. " +
                $"{results.Length} observations retained. {cast.Sum(c => c.Study?.Findings.Count ?? 0)} editorial findings.");
        }
        finally { root.Delete(true); }
    }

    private sealed class StudyAudit(IStoryProvider local) : IStoryProvider,IProgress<StudioProgress>
    {
        public bool Enabled => true;
        public void Report(StudioProgress progress)
        {
            if (progress.Stage == "Character viewpoints reread") Console.WriteLine(progress.Detail);
        }
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default) =>
            local.AskAsync(task,prompt,input,maxTokens,token);

        public async Task<JsonElement?> AskStructuredAsync(StoryTask task,string prompt,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default)
        {
            var reply = await local.AskStructuredAsync(task,prompt,input,schema,maxTokens,token);
            if (reply is { ValueKind:JsonValueKind.Object } result &&
                result.TryGetProperty("findings",out var rows) && rows.ValueKind == JsonValueKind.Array)
            {
                int proposed = rows.EnumerateArray().Count(r => r.ValueKind == JsonValueKind.Object &&
                    r.TryGetProperty("perspective",out var item) && item.ValueKind == JsonValueKind.Object);
                Console.WriteLine($"{rows.GetArrayLength()} proposed findings, {proposed} with viewpoint evidence.");
            }
            else if (reply is { ValueKind:JsonValueKind.Object } verdict &&
                verdict.TryGetProperty("perspectives",out var numbers) && numbers.ValueKind == JsonValueKind.Array)
                Console.WriteLine($"Reviewer selected {numbers.GetArrayLength()} perspectives before validation.");
            else if (reply is { ValueKind:JsonValueKind.Object } focused &&
                focused.TryGetProperty("rows",out var answers) && answers.ValueKind == JsonValueKind.Array)
                Console.WriteLine($"Focused reader supplied {answers.GetArrayLength()} rows before validation.");
            else if (reply is { ValueKind:JsonValueKind.Object } check &&
                check.TryGetProperty("accepted",out var accepted) && accepted.ValueKind == JsonValueKind.Array)
                Console.WriteLine($"Independent reviewer approved {accepted.GetArrayLength()} of the proposed lines.");
            return reply;
        }
    }

    internal static async Task RunAsync()
    {
        var source = Manuscript();
        var draft = Draft(source);
        var rina = draft.Cast.Single(c => c.Name == "Rina").Id;
        var pavel = draft.Cast.Single(c => c.Name == "Pavel").Id;
        var root = Directory.CreateTempSubdirectory("numa-perspectives-");
        try
        {
            Task<StudioDraft> AnalyzeAsync(Review verdict) =>
                FullCastProfiles.EnrichAsync(draft, new Reviewer(verdict), Path.Combine(root.FullName, $"study-{verdict}"), source:source);
            string Compile(string folder, StudioDraft study)
            {
                var path = Path.Combine(root.FullName, folder);
                EditionCompiler.Write(path, "exchange", "1.0", "At the exchange", "Writer", study, source, [rina,pavel]);
                foreach (var file in new[] { "catalog.json", "world.json", "book.json" })
                    Check.That(!File.ReadAllText(Path.Combine(path,file)).Contains(Private,StringComparison.Ordinal),
                        "the private interpretation stays out of published files");
                return path;
            }

            var reviewed = await AnalyzeAsync(Review.Complete);
            Check.That(reviewed.Cast.Count(c => c.Study is { Version:4,Debate.Challenges.Count:0 }) == 2 &&
                reviewed.Cast.SelectMany(c => c.Study?.Findings ?? []).Count(f => f.Perspective != null) == Story.Length-1 &&
                CharacterStudies.Problems(reviewed,source).Count == 0,
                "each approved viewpoint finding survives a second validation against its source");
            var directory = Compile("reviewed", reviewed);
            var catalog = new BookCatalog(directory);
            var book = catalog.Current("exchange");
            var recognition = book.Book.Scenes.Single(s => s.Perspectives is [{ Kind:"knows" }]);
            var disclosure = book.Book.Scenes.Single(s => s.Perspectives is [{ Kind:"tells" }]).Perspectives.Single();
            Check.That(book.Book.FormatVersion == BookEdition.PerspectiveFormat &&
                recognition.ViewpointId == rina && recognition.Chapter == 2 && disclosure.TowardId == pavel &&
                disclosure.EarlierSceneId == recognition.Id && disclosure.EarlierIndex == 0 &&
                book.Book.Scenes.SelectMany(s => s.Perspectives).Count() == Story.Length-1 &&
                book.Book.Scenes.Where(s => s.ViewpointId == FullBookCompiler.BaselineId).All(s => s.Perspectives.Count == 0),
                "only the speaker's later passage links her disclosure to the earlier private recognition");
            await ReadAsync(catalog,book,rina,pavel);
            RejectTampering(directory);

            var partial = await AnalyzeAsync(Review.Partial);
            var findings = partial.Cast.SelectMany(c => c.Study?.Findings ?? []).ToArray();
            Check.That(findings.Length == Story.Length-1 && findings.Count(f => f.Perspective != null) == 1 &&
                findings.Single(f => f.Basis == "hypothesis").Perspective == null && CharacterStudies.Problems(partial,source).Count == 0,
                "a cue from another passage, malformed projections and duplicate or uncertain approvals stay private");
            var resumed = await FullCastProfiles.EnrichAsync(draft,StudioModelCalls.CacheOnly,
                Path.Combine(root.FullName,"study-Partial"),source:source);
            Check.That(resumed.Cast.SelectMany(c => c.Study?.Findings ?? []).SequenceEqual(findings),
                "resuming a partially valid group retains the critic's exact numbering");
            var ordinary = await AnalyzeAsync(Review.Editorial);
            var legacy = StoryPackage.Load(Compile("editorial",ordinary)).Book;
            Check.That(IntelligenceReport.AttributedCoverage(reviewed.Literary!,reviewed.Cast) is { Passed:10, Total:10 } &&
                IntelligenceReport.AttributedCoverage(partial.Literary!,partial.Cast) is { Passed:1, Total:10 } &&
                IntelligenceReport.AttributedCoverage(ordinary.Literary!,ordinary.Cast) is { Passed:0, Total:10 },
                "attributed evidence remains in the denominator even if very little reaches the reader");
            Check.That(IntelligenceReport.PerspectiveCoverage(book.Book,reviewed.Cast) is { Passed:10, Total:10 } &&
                IntelligenceReport.PerspectiveCoverage(legacy,reviewed.Cast) is { Passed:0, Total:10 } &&
                IntelligenceReport.PerspectiveCoverage(legacy,ordinary.Cast).Percent == null,
                "import coverage distinguishes approved, projected and unmeasured perspective evidence");
            Check.That(ordinary.Cast.Count(c => c.Study is { Version:2, Findings.Count:>0 }) == 2 &&
                legacy.FormatVersion < BookEdition.PerspectiveFormat && legacy.Scenes.All(s => s.Perspectives.Count == 0),
                "an ordinary critic verdict keeps the private study usable without approving reader evidence");
            await GateAsync();
            Console.WriteLine("Passed viewpoint findings, private recognition, reports, disclosure, gated actions, route isolation, reload and forks.");
        }
        finally { root.Delete(true); }
    }

    private static StudioDraft Draft(ImportedBook source)
    {
        var draft = FullBookCompiler.CreateDraft(source, new("At the exchange", "Writer", "", ["Rina","Pavel"]));
        var ids = draft.Cast.ToDictionary(c => c.Name, c => c.Id);
        var scenes = draft.Scenes.Where(s => s.Viewpoint == FullBookCompiler.BaselineId).ToList();
        var observations = new List<LiteraryObservation>();
        foreach (var chapter in source.Chapters)
        {
            var n = chapter.Number;
            var row = Story[n-1];
            var evidence = new StudioEvidence(chapter.Paragraphs.Single().Id, row.Text);
            string[] present = n == 2 ? ["Rina"] : ["Rina","Pavel"];
            if (row.Actor != null)
                observations.Add(new(n,evidence,row.Aspect == "belief" ? "belief" : "revelation","source",
                    "An encounter at the exchange.",present,row.Actor,3));
            foreach (var name in present.Where(name => row.Actor == null || name == row.Actor))
            {
                var choices = new List<SceneChoice> { new($"Continue as {name}", "The moment passes.", "", null, null, "", "") };
                if (n == 1 && name == "Rina")
                    choices.Add(new(Shortcut,"The lower stairs lead back to the exchange.","",null,null,"","") { TargetOrder=601 });
                scenes.Add(new(n*100+1,n,ids[name],chapter.Title,"The exchange",row.Text,
                    present.Where(other => other != name).Select(other => ids[other]).ToList(),[],[evidence],[],choices)
                    { SourceContext=row.Text });
            }
        }
        int windows = StudioSource.Windows(source).Count();
        return draft with
        {
            Cast = draft.Cast.Select(c => c with { PrivateProfile=Private }).ToList(),
            Scenes = scenes,
            Literary = new(1,source.Sha256,windows,windows,Story.Sum(row => (long)row.Text.Length),observations)
        };
    }

    private static async Task ReadAsync(BookCatalog catalog, PublishedBook book, string rina, string pavel)
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,menus) = ProviderStub.Services(http,false);
        const string owner = "exchange-reader";
        var store = new MemoryStore();
        var reader = new ReaderLibrary(catalog,store,await store.BookOwnerAsync(owner,book.Book.Id),writer,menus);
        Task<ReadingView> StartAsync(string actor) => reader.StartAsync(book.Book.Id,
            book.Book.Scenarios.Single(s => book.Scene(s.Scene).ViewpointId == actor).Id);
        async Task<SavedRun> SavedAsync(ReadingView view) => (await store.GetAsync(owner,view.Id)).Save;
        async Task<IReadOnlyList<PerspectiveNote>> NotesAsync(ReadingView view) =>
            PerspectiveTimeline.For(book,await SavedAsync(view));
        async Task<ReadingView> NextAsync(ReadingView view,bool skip = false)
        {
            var save = await SavedAsync(view);
            var choice = StoryEngine.Available(book.Book,save.State)
                .Single(action => skip ? action.Label == Shortcut : ReadingControls.Continue(action));
            return await reader.ChooseAsync(view.Id,view.Revision,choice.Id,view.SubmissionId,SourceReading.FinalPart(book,save));
        }

        var opening = await StartAsync(rina);
        Check.That((await NotesAsync(opening)).Count == 0, "the opening reveals no later perspective");
        var alone = await NextAsync(opening);
        Check.That(await NotesAsync(alone) is [{ Chapter:2, Kind:"knows", Current:true, Other:null, Topic:Token }],
            "the first recognition reveals no later display or disclosure");
        var display = await NextAsync(alone);
        var concealment = await NextAsync(display);
        var estimate = await NextAsync(concealment);
        var before = await NotesAsync(estimate);
        Check.That(before.Count == 4 && before.Single(n => n.Kind == "knows").Current &&
            before.Single(n => n.Kind == "pretends") is { Current:false, Other:"Pavel" } &&
            before.Single(n => n.Kind == "withholds") is { Current:true, Other:"Pavel" } &&
            before.Single(n => n.Kind == "estimates") is { Current:true, Other:"Pavel" } &&
            !JsonSerializer.Serialize(before).Contains(Tally,StringComparison.Ordinal),
            "an estimate and a concealed fact coexist without bringing a later admission forward");

        var admission = await NextAsync(estimate);
        var saved = await SavedAsync(admission);
        var reloaded = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;
        var after = PerspectiveTimeline.For(book,reloaded);
        Check.That(after.SequenceEqual(await NotesAsync(admission)) && after.Count == 5 &&
            after.Single(n => n.Kind == "tells") is { Chapter:6, Other:"Pavel", Current:true, Topic:Tally } &&
            !after.Single(n => n.Kind == "withholds").Current && after.Single(n => n.Kind == "knows").Current &&
            after.All(n => n.Text == Story[n.Chapter-1].Text) && !JsonSerializer.Serialize(after).Contains(Private) &&
            saved.State.CharacterBeliefs.Count == 0,
            "a linked disclosure updates only the speaker's presentation and survives a save round trip");
        var cut = reloaded with { Moments=[..reloaded.Moments.SkipLast(1), reloaded.Moments[^1] with { ReadThrough=4 }] };
        Check.That(PerspectiveTimeline.For(book,cut).All(n => n.Kind != "tells"),
            "a truncated current passage cannot establish a disclosure");
        var unconfirmed = reloaded with
        {
            State = reloaded.State with { Turns=reloaded.State.Turns.Select(t => t with { ObservedPerspectives=0 }).ToList() }
        };
        Check.That(PerspectiveTimeline.For(book,unconfirmed) is [{ Kind:"tells" }],
            "a history of visits without confirmed evidence cannot restore earlier conclusions");
        var fork = await reader.ForkAsync(admission.Id,display.Revision);
        Check.That(await NotesAsync(fork) is { Count:2 } atDisplay &&
            atDisplay.Single(n => n.Kind == "pretends").Current, "forking restores the earlier display");
        var skipped = await NextAsync(await reader.ForkAsync(admission.Id,0),skip:true);
        Check.That(await NotesAsync(skipped) is [{ Kind:"tells", Topic:Tally, Current:true } local] &&
            local.Text == Story[5].Text, "skipping the private origin leaves only the current disclosure");
        Check.That((await NotesAsync(admission)).SequenceEqual(after), "playing another branch leaves the original intact");

        var narrator = await reader.ChooseAsync(admission.Id,admission.Revision,admission.RejoinBook!.Id,admission.SubmissionId);
        Check.That((await NotesAsync(narrator)).Count == 0, "returning to the narrator hides the speaker's private history");
        var scene = book.Scene((await SavedAsync(narrator)).State.SceneId);
        var viewpoint = SourceReading.SectionViewpoints(book.Book,scene).Single(v => v.Person.Id == pavel);
        var listener = await reader.ChoosePersonaAsync(narrator.Id,narrator.Revision,viewpoint.Action.Id,narrator.SubmissionId);
        Check.That(await NotesAsync(listener) is [{ Kind:"heard", Other:"Rina", Current:true }] &&
            (await SavedAsync(listener)).State.CharacterBeliefs.Count == 0 &&
            (await NotesAsync(await NextAsync(await StartAsync(pavel)))).Single().Kind == "heard",
            "hearing a report grants no belief or access to the speaker's knowledge");
        var doubts = await NextAsync(listener);
        var plan = await NextAsync(doubts);
        var conviction = await NextAsync(plan);
        var withdrawn = await NotesAsync(await NextAsync(conviction));
        Check.That(withdrawn.Count == 5 && withdrawn.All(n => n.Chapter >= 7) &&
            withdrawn.Single(n => n.Kind == "heard").Current && withdrawn.Single(n => n.Kind == "intends").Current &&
            !withdrawn.Single(n => n.Kind == "suspects").Current && !withdrawn.Single(n => n.Kind == "believes").Current &&
            withdrawn.Single(n => n.Kind == "retracts").Current,
            "a withdrawal revises conviction without rewriting reports, intentions or the other viewpoint");
    }

    private static void RejectTampering(string path)
    {
        var data = JsonNode.Parse(File.ReadAllBytes(Path.Combine(path,"book.json")))!.AsObject();
        var world = File.ReadAllBytes(Path.Combine(path,"world.json"));
        void Reject(Action<JsonObject,JsonObject> edit)
        {
            var altered = data.DeepClone().AsObject();
            var disclosure = altered["scenes"]!.AsArray().Single(s =>
                s!["perspectives"]?[0]?["kind"]?.GetValue<string>() == "tells")!["perspectives"]![0]!.AsObject();
            edit(altered,disclosure);
            Check.Throws<BookValidationException>(() => StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(altered),world),
                "tampered reader evidence must fail validation on reload");
        }
        Reject((book,_) => book["formatVersion"] = BookEdition.PerspectiveFormat-1);
        Reject((_,item) => item["topic"] = Private);
        Reject((_,item) => item["towardId"] = null);
        Reject((_,item) => item["quote"] = Story[6].Text);
        Reject((_,item) => item["earlierIndex"] = 1);
        Reject((_,item) => item["earlierSceneId"] = null);
    }

    private const string CoverStory = "Maintain the diversion";

    private static BookEdition Quay(bool fallback = true, string observer = "ivo", string? scope = null, int index = 0)
    {
        static StoryAction Go(string id,string label,string to) =>
            new() { Id=id, Label=label, Passage="A gull cries overhead.", To=to };
        static Scene Place(string id,int chapter,string text,List<StoryAction> actions,
            string? kind = null, string? other = null, string actor = "ivo", string? route = null) => new()
        {
            Id=id, Chapter=chapter, Location="Quay", Title="On the quay", Passage=text,
            ViewpointId=actor, ViewpointName=actor=="ivo" ? "Ivo" : "Sen", HistoryScope=route,
            People=other == null ? [] : [new() { Id=other, Name=other=="sen" ? "Sen" : "Lea" }],
            Perspectives=kind == null ? [] : [new("hidden berth",kind,text,other)],
            Actions=actions, Ending=actions.Count == 0
        };
        var choices = new List<StoryAction>
        {
            new() { Id="divert", Label=CoverStory, Passage="I direct Sen upriver.", To="tide",
                PerspectiveRequires=new("jetty",index) }
        };
        if (fallback) choices.Add(Go("sail","Leave by boat","tide"));
        return new()
        {
            FormatVersion=BookEdition.PerspectiveFormat, Id="quay", Edition="1.0", Title="Low water",
            Author="Writer", Cover="cover.png", StartScene="gate", Description="A day at the quay.",
            NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" }, IncidentalPolicy=new(),
            Characters=[new() { Id="ivo", Name="Ivo" }, new() { Id="sen", Name="Sen" }, new() { Id="lea", Name="Lea" }],
            Scenes=[
                Place("gate",1,"I reach the harbour.",[Go("enter","Meet Sen","jetty"),Go("detour","Walk inland","steps")]),
                Place("jetty",2,"I keep the hidden berth from Sen.",[
                    Go("walk","Cross the quay","steps"),Go("admit","Speak to Sen","crane"),Go("aside","Speak to Lea","winch")
                ],"withholds","sen"),
                Place("crane",3,"I tell Sen about the hidden berth.",[Go("pass","Pass the crane","steps")],"tells","sen"),
                Place("winch",3,"I tell Lea about the hidden berth.",[Go("climb","Climb the ladder","steps")],"tells","lea"),
                Place("steps",4,"The steps are wet.",[Go("cross","Cross the gangway","pier")]),
                Place("pier",4,"A boat is waiting.",choices,actor:observer,route:scope),
                Place("tide",5,"The tide turns.",[],actor:observer,route:scope)
            ]
        };
    }

    private static async Task GateAsync()
    {
        foreach (var invalid in new[] { Quay(fallback:false), Quay(observer:"sen"), Quay(scope:"elsewhere"), Quay(index:1) })
            Check.Throws<BookValidationException>(() => invalid.Validate(),
                "a conditional decision needs a fallback and earlier evidence from its own viewpoint and history");
        var edition = Quay();
        edition.Validate();
        var book = new PublishedBook(edition,new WorldGuide(),"quay",new Dictionary<string,string>());
        var start = PreviewNavigation.Open(book,book.StartReading(null));
        Task<SavedRun> Choose(SavedRun run,string action) => PreviewNavigation.AdvanceAsync(book,run,action,null,() => null);
        Task<SavedRun> Type(SavedRun run) => PreviewNavigation.AdvanceAsync(book,run,null,CoverStory,() => null);
        async Task<SavedRun> ToPier(SavedRun run,string action) => await Choose(await Choose(run,action),"cross");
        var jetty = await Choose(start,"enter");
        var hidden = await ToPier(jetty,"walk");
        var saved = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(hidden))!;
        var partial = saved.State with { Turns=saved.State.Turns.Select(t => t with { ObservedPassage=false }).ToList() };
        Check.That(StoryEngine.ResolveCustom(edition,partial,CoverStory) == null,
            "an observation mask alone cannot grant a choice when the passage was not fully seen");
        var other = await ToPier(await Choose(jetty,"aside"),"climb");
        foreach (var run in new[] { saved,other })
        {
            Check.That(StoryEngine.ResolveCustom(edition,run.State,CoverStory) == "divert" &&
                run.Moments[^1].Menu!.Any(c => c.Id == "divert") &&
                (await Type(run)).State.Turns[^1].ActionId == (await Choose(run,"divert")).State.Turns[^1].ActionId,
                "a confirmed omission still permits the same typed or suggested action after telling someone else");
        }
        var revealed = await ToPier(await Choose(jetty,"admit"),"pass");
        var skipped = await ToPier(start,"detour");
        foreach (var run in new[] { revealed,skipped })
        {
            Check.That(StoryEngine.ResolveCustom(edition,run.State,CoverStory) == null &&
                !run.Moments[^1].Menu!.Any(c => c.Id == "divert") && (await Choose(run,"sail")).State.SceneId == "tide",
                "a skipped or superseded omission leaves the fallback available");
            Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(edition,run.State,"divert"),
                "an unavailable perspective decision cannot be forced by ID");
            await Check.ThrowsAsync<InvalidOperationException>(() => Type(run),
                "typing an exact label cannot bypass missing evidence");
        }
    }

    private enum Review { Complete, Editorial, Partial }

    private sealed class Reviewer(Review verdict) : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskStructuredAsync(StoryTask task,string instruction,object input,JsonElement schema,
            int maxTokens,CancellationToken token=default)
        {
            var contract = schema.GetRawText();
            if (instruction.Contains("NUMA_CHARACTER_OUTLOOK"))
                return Reply(new { rows=Array.Empty<object>() });
            if (instruction.Contains("NUMA_INFLUENCE_STUDY"))
                return Reply(new { intendedBelief=(string?)null,steps=Array.Empty<object>() });
            if (instruction.Contains("NUMA_CHARACTER_CHALLENGE"))
            {
                Check.That(contract.Contains("\"challenges\"") && contract.Contains("\"anchor\""),
                    "the counterevidence search requires a cited phrase");
                return Reply(new { challenges=Array.Empty<object>() });
            }
            if (instruction.Contains("NUMA_PERSPECTIVE_REREAD"))
            {
                Check.That(verdict == Review.Partial && contract.Contains("\"rows\"") && contract.Contains("\"cue\""),
                    "only missing or malformed evidence triggers a focused request");
                return Reply(new { rows=Array.Empty<object>() });
            }
            if (instruction.Contains("NUMA_CHARACTER_STUDIES"))
                Check.That(contract.Contains("\"perspective\"") && contract.Contains("\"topic\"") && contract.Contains("\"cue\"") &&
                    contract.Contains("\"earlier\"") && contract.Contains("\"aim\""),
                    "the provider receives the typed character finding contract");
            else
                Check.That(contract.Contains("\"perspectives\"") && contract.Contains("\"integer\""),
                    "the independent reviewer receives typed row numbers");
            return AskAsync(task,instruction,input,maxTokens,token);
        }

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            var request = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (instruction.Contains("NUMA_CHARACTER_STUDIES"))
            {
                var findings = new List<object>();
                foreach (var person in request.EnumerateArray())
                {
                    var moments = person.GetProperty("moments").EnumerateArray().ToArray();
                    foreach (var moment in moments.Where(m => m.GetProperty("observed").GetBoolean()))
                    {
                        var chapter = moment.GetProperty("chapter").GetInt32();
                        var row = Story[chapter-1];
                        object perspective = verdict == Review.Partial && findings.Count == 1
                            ? new { kind = 42, topic = row.Topic } : new { kind = row.Kind, topic = row.Topic,
                                cue = verdict == Review.Partial && findings.Count == 2 ? "Rina pretended" : row.Text };
                        findings.Add(new
                        {
                            actor = person.GetProperty("actor").GetString(),
                            source = moment.GetProperty("source").GetInt32(),
                            aspect = row.Aspect, basis = "source", statement = Private,
                            toward = row.Toward == null ? null : moment.GetProperty("others").EnumerateArray()
                                .Single(o => o.GetProperty("name").GetString() == row.Toward).GetProperty("id").GetString(),
                            earlier = row.Earlier is int prior ? moments.Single(m => m.GetProperty("chapter").GetInt32() == prior)
                                .GetProperty("source").GetInt32() : (int?)null,
                            perspective
                        });
                    }
                }
                if (verdict == Review.Partial)
                {
                    findings.Insert(0,new { bad = "no observation" });
                    findings.Insert(2,new { actor=request[0].GetProperty("actor").GetString(), source=1,
                        earlier=2, aspect="change", basis="source", statement=Private });
                }
                return Reply(new { findings });
            }
            if (instruction.Contains("NUMA_CHARACTER_EVIDENCE_REVIEW"))
            {
                var accepted = Enumerable.Range(1,request.GetProperty("findings").GetArrayLength()).ToArray();
                Check.That(accepted.Length == Story.Length-1,
                    "the critic sees just the valid proposals and assigns numbers after validation");
                var uncertain = Array.Empty<int>();
                return verdict switch
                {
                    Review.Editorial => Reply(new { accepted,uncertain }),
                    Review.Partial => Reply(new { accepted=accepted.Where(n => n != 5), uncertain=new[] { 5 },
                        perspectives=new object[] { 1,2,3,4,4,5,"6",99 } }),
                    _ => Reply(new { accepted,uncertain,perspectives=accepted })
                };
            }
            throw new InvalidOperationException("Unexpected model request.");
        }
        private static Task<JsonElement?> Reply(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
