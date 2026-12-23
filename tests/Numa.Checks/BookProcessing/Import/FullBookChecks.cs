using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class FullBookChecks
{
    internal static async Task RunAsync()
    {
        await PreparedExplorationChecks.RunAsync();
        await RoleChoiceRecoveryChecks.RunAsync();
        await SourceInterventionChecks.RunAsync();
        CheckLocalDetails();
        CheckEditorialIdentities();
        var source = new ImportedBook("Passage.pdf", new string('b', 64), 3, [
            new(1, "The crossing", [new("p1", 1, 1, "Ada asked Liv about the letter. Liv replied from beside Ada. Mara smiled. Ivo nodded. “Come in,” said Dr. Fuentes."), new("p2", 1, 1, "The river rose overnight. An amber seal lay on the sill.")]),
            new(2, "On river traffic", [new("p3", 2, 2, "A discussion of river traffic follows. The ledger contains Ada's name.")]),
            new(3, "The landing", [new("p4", 3, 3, "Ada looked toward the ferry. Liv smiled from the landing. The amber seal lay beside the tickets.")])], []);
        var draft = FullBookCompiler.CreateDraft(source, new("The crossing", "Author", "A rural ferry crossing", ["Ada"]));
        var lead = draft.Cast.Single(c => c.Name == "Ada").Id;
        Check.That(draft.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).Select(s=>s.Passage)
            .SequenceEqual(source.Chapters.Select(c=>string.Join("\n\n",c.Paragraphs.Select(p=>p.Text)))),
            "full route preserves every paragraph, including non-character exposition");
        Check.That(draft.Scenes.Where(s=>s.Viewpoint==lead).Select(s=>s.Chapter).SequenceEqual([1,3]),
            "the character appears only in attributed occurrences, not every mention");
        foreach(var supporting in new[]{"Liv","Mara","Ivo","Dr. Fuentes"})
            Check.That(draft.Cast.Any(c=>c.Name==supporting && draft.Scenes.Any(s=>s.Viewpoint==c.Id)),$"attributed supporting cast {supporting} can be selected independently of the featured names (available: {string.Join(", ",draft.Cast.Select(c=>c.Name))})");
        var emptyCast = FullBookCompiler.CreateDraft(new("A meditation.pdf", "abc", 1, [new(1, "A meditation",
            [new("p",1,1,"Water is exceptionally still today.")])], []), new("A meditation","Author","",[]));
        Check.That(emptyCast.Scenes.Single() is { Viewpoint: FullBookCompiler.BaselineId, Traits.Count:0 } &&
            emptyCast.Scenes[0].Choices.All(c=>c.EmotionalReaction is null),"an impersonal chapter needs no emotional state");
        Check.That(EditionCompiler.Check(draft with { Scenes=draft.Scenes.Where(s=>s.Chapter!=2).ToList() },source,[lead]).Count>0,
            "a truncated full-source route cannot be published as complete");

        var scratch=Directory.CreateTempSubdirectory("numa-complete-");
        try
        {
            SourcePhraseChecks.Run(scratch.FullName);
            await CheckSingleEncounterEntriesAsync(scratch.FullName);
            await CheckGroupProposalAsync(scratch.FullName);
            CheckPersonaRecurrences(scratch.FullName);
            var provider=new FixtureProvider();
            var enriched=await FullRoleEnrichment.EnrichAsync(draft,provider,scratch.FullName);
            Check.That(enriched.Scenes.Where(s=>s.Viewpoint==lead).All(s=>s.RoleEnriched && s.Choices.Count==2) && provider.SawCorrection,
                "approved chapter decisions produce genuinely different playable choices");
            var calls=provider.Calls;
            var resumed=await FullRoleEnrichment.EnrichAsync(draft,provider,scratch.FullName);
            Check.That(provider.Calls==calls && resumed.Scenes.Count(s=>s.RoleEnriched)==enriched.Scenes.Count(s=>s.RoleEnriched), "valid cached role scenes survive restart");
            var profiler=new ProfileProvider();
            var profiled=await FullCastProfiles.EnrichAsync(enriched,profiler,scratch.FullName);
            var dossier=profiled.Cast.Single(p=>p.Id==lead);
            var steady=profiled.Cast.Single(p=>p.Name=="Ivo");
            Check.That(steady.Phases.Count==0 && string.IsNullOrEmpty(steady.Motivation) && string.IsNullOrEmpty(steady.PrivateProfile) &&
                profiled.Scenes.Where(s=>s.Viewpoint==steady.Id).All(s=>s.RoleEnriched && s.Traits.Count==0 && s.Choices.All(c=>c.EmotionalReaction is null)),
                "a practical encounter and steady participant survive upload without invented feelings, phases or relationships");
            Check.That(dossier.Phases.Select(p=>p.Chapter).SequenceEqual([1,3]) &&
                dossier.Phases.All(p=>source.Chapters.Single(c=>c.Number==p.Chapter).Paragraphs.Any(par=>par.Id==p.Evidence.ParagraphId && par.Text.Contains(p.Evidence.Quote))),
                "character development links each interpretation to its exact source moment");
            var profiledCalls=profiler.Calls;
            _=await FullCastProfiles.EnrichAsync(enriched,profiler,scratch.FullName);
            Check.That(profiler.Calls==profiledCalls,"a regenerated chapter graph can reuse the same validated profile evidence");
            var bookdir=Path.Combine(scratch.FullName,"edition");
            EditionCompiler.Write(bookdir,"crossing","1.0","The crossing","Author",profiled,source,[lead]);
            CheckSourceRecurrences(bookdir,source,lead);
            var package=StoryPackage.Load(bookdir);
            CheckEmotionalImport(profiled,source,lead,package);
            var spoken=package.Book.Scenes.Single(s=>s.Id=="role."+lead+".1");
            var firstLine=spoken.Speech.Single();
            var reply=spoken.Actions.Single(a=>a.EmotionalEffect!=null);
            var replyLine=reply.Speech.Single();
            Check.That(firstLine.CharacterId==lead && spoken.Passage.Substring(firstLine.Start,firstLine.Length)=="“Shall we?”" &&
                replyLine.CharacterId==reply.EmotionalEffect!.CharacterId && reply.Passage.Substring(replyLine.Start,replyLine.Length)=="“Together.”",
                "the compiler locates exact persona and choice quotations, skipping absent, ambiguous and conflicting speakers");
            Check.That(!package.Book.Scenes.Single(s=>s.Id=="role."+lead+".1").ViewpointTraits.Contains("Attentive after observation 2.") &&
                package.Book.Scenes.Single(s=>s.Id=="role."+lead+".2").ViewpointTraits.Contains("Attentive after observation 2."),
                "a later psychological interpretation is withheld until its source encounter");
            var baseline=package.StartReading($"as-{FullBookCompiler.BaselineId}");
            var scene=package.Book.Scenes.Single(s=>s.Id==baseline.SceneId);
            var enter=scene.Actions.Single(a=>a.Id=="enter-role."+lead+".1");
            var previewBook=new PublishedBook(package.Book,package.Guide,"check",new Dictionary<string,string>());
            var preview=PreviewNavigation.Open(previewBook,baseline);
            Check.That(!preview.Moments[^1].Menu!.Any(c=>c.Id==enter.Id) && PovChoices.InSection(package.Book,scene).Any(p=>p.Action.Id==enter.Id),
                "section viewpoints live in a separate picker, preserving authored suggestions");
            preview=await PreviewNavigation.AdvanceAsync(previewBook,preview,enter.Id,null,()=>null);
            Check.That(package.Book.Scenes.Single(s=>s.Id==preview.State.SceneId).ViewpointId==lead,
                "Studio accepts an eligible source-section viewpoint through its picker");
            var character=StoryEngine.Apply(package.Book,baseline,enter.Id);
            var rejoin=package.Book.Scenes.Single(s=>s.Id==character.SceneId).Actions.Single(a=>a.Id.StartsWith("rejoin-",StringComparison.Ordinal));
            var restored=StoryEngine.Apply(package.Book,character,rejoin.Id);
            var next=package.Book.Scenes.Single(s=>s.Id==restored.SceneId);
            Check.That(next.ViewpointId==FullBookCompiler.BaselineId && next.Chapter==2 && !restored.Facts.Any(f=>f.Contains(lead+".1.mind.")),
                "returning from a viewpoint restores chronological narration and clears transient character psychology");
        }
        finally { scratch.Delete(recursive:true); }
        Console.WriteLine("Passed full manuscript fidelity, evidence-based role entries, decisions, cache and chronological rejoin.");
    }

    private static async Task CheckSingleEncounterEntriesAsync(string parent)
    {
        const string archive = "The ledger contained Renata Vale’s name. Oren signed the receipt.";
        const string gate = "Ada asked Inez to wait by the gate. Ada imagined that Silas opened it. A plaque bore Renata Vale’s name.";
        var source = new ImportedBook("Ledger.pdf", new string('b', 64), 6,
            [new(1, "The archive", [new("archive", 1, 1, archive)]), new(2, "The gate", [new("gate", 2, 2, gate)]),
             .. Enumerable.Range(3, 4).Select(chapter => new ImportedChapter(chapter, $"Chapter {chapter}",
                 [new($"p{chapter}", chapter, chapter, "Rain fell overnight.")]))], []);
        var register = new SourceCastRegister(source.Sha256, [new("Renata Vale", [], [new("archive", "Renata Vale’s name")])]);
        var draft = FullBookCompiler.CreateDraft(source, new("Ledger", "Author", "", ["Ada"]), register: register);
        var cast = draft.Cast.ToDictionary(person => person.Name, person => person.Id);
        PairedRouteProposal Route(string title, bool approved) => new(new(1, title, "Chapter 2", [cast["Ada"], cast["Inez"]],
            [new(title, [new(["Ada waited."], ["Offer the key", "Ask for help"]), new(["Inez heard her."], ["Accept", "Wait"])], [[1,2], [2,1]]),
             new("Agreed", [new(["Ada stepped aside."], []), new(["Inez crossed the drive."], [])], []),
             new("Paused", [new(["Ada kept the key."], []), new(["Inez waited by the gate."], [])], [])]),
            new("gate", "Ada asked Inez to wait by the gate."), approved);
        var provider = new PairedProposalProvider(Route("A reply at the gate", false).Story);
        var cache = Path.Combine(parent, "paired-cache");
        var proposed = await PairedRoutePreparation.PrepareAsync(draft, source, provider, cache, default);
        provider.Enabled = false;
        var resumed = await PairedRoutePreparation.PrepareAsync(draft, source, provider, cache, default);
        Check.That(proposed.PairedRoutes is [{ Approved: false, Story.HasJointDecision: true, Evidence.ParagraphId: "gate" }] &&
            resumed.PairedRoutes.Count == 1 && provider.Calls == 1,
            "source-linked pairs are proposed for review and validated drafts can be recovered without generation");
        draft = draft with { PairedRoutes = [Route("The gate", true), Route("The second offer", true), Route("Awaiting review", false)] };
        var directory = Path.Combine(parent, "ledger");
        EditionCompiler.Write(directory, "ledger", "1.0", "Ledger", "Author", draft, source,
            [draft.Cast.Single(p => p.Name == "Ada").Id]);
        var catalog = new BookCatalog(parent);
        var published = catalog.Current("ledger");
        var pairedStories = published.Metadata.SharedStories.ToArray();
        Check.That(pairedStories.Length == 2 && pairedStories.All(story => story.HasJointDecision) &&
            pairedStories.Select(story => story.Fingerprint).Distinct().Count() == 2 &&
            published.BaselineCoverage(cast["Inez"]) is { Baseline: true, Count: 1, TotalChapters: 6 },
            "approved shared routes keep independent fingerprints and cite source chapter coverage; pending drafts stay private");
        var book = published.Book;
        var opener = published.StartReading(null);
        var roles = PovChoices.ForOpening(book, published.Scene(opener.SceneId)).ToDictionary(r => r.Person.Name);
        Check.That(book.Characters.Any(p => p.Name == "Renata Vale") && !roles.ContainsKey("Renata Vale") && !roles.ContainsKey("Silas"),
            "a documented name and an imagined act do not create playable viewpoints");
        Check.That(roles.ContainsKey("Oren") && published.Coverage(roles["Oren"].Person.Id) is { Count: 1, TotalChapters: 6 },
            "a single attributed decision qualifies below twenty percent chapter coverage");
        var fromPicker = StoryEngine.Apply(book, opener, roles["Inez"].Action.Id);
        var narrator = published.StartReading("as-" + FullBookCompiler.BaselineId);
        var atGate = StoryEngine.Apply(book, narrator, StoryEngine.Available(book, narrator).First(a => a.To == "role.source-narrator.2").Id);
        var encounter = PovChoices.InSection(book, published.Scene(atGate.SceneId)).Single(r => r.Person.Name == "Inez");
        var sectionEntry = StoryEngine.Apply(book, atGate, encounter.Action.Id);
        Check.That(fromPicker.SceneId == sectionEntry.SceneId, "an addressed character can enter a single encounter from either picker");

        using var http = new HttpClient(new ProviderStub());
        var (writer, menus) = ProviderStub.Services(http, false);
        var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("ledger-reader", registered: true), writer, menus);
        var view = await reader.StartAsync("ledger");
        view = await reader.ChoosePersonaAsync(view.Id, view.Revision, roles["Inez"].Action.Id);
        view = await reader.CustomAsync(view.Id, view.Revision, "I acknowledge Ada");
        Check.That(view.Paragraphs.Any(p => p.Contains("Inez acknowledges Ada", StringComparison.Ordinal)),
            "a first-person prompt from the short viewpoint resolves through the ordinary reader");
    }

    private sealed class PairedProposalProvider(PairedStory story) : IStoryProvider
    {
        public bool Enabled { get; set; } = true;
        public int Calls { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            var count = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web).GetProperty("participants").GetArrayLength();
            if (count != story.Roles.Length) return Task.FromResult<JsonElement?>(JsonSerializer.Deserialize<JsonElement>(
                """{"title":"","views":[],"endings":[],"next":[]}"""));
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
            {
                story.Title, story.Sections[0].Views, story.Sections[0].Next, story.Sections[0].Rules,
                Endings = story.Sections.Skip(1).Select(section => section.Views.Select(view => view.Pages.Single()))
            }, JsonSerializerOptions.Web));
        }
    }

    private static async Task CheckGroupProposalAsync(string parent)
    {
        const string text = "Ada asked Inez to wait at the gate. Inez told Ben about the key. Ben handed Ada the key.";
        var source = new ImportedBook("Gate.pdf", new string('b', 64), 1,
            [new(1, "The gate", [new("p", 1, 1, text)])], []);
        var draft = FullBookCompiler.CreateDraft(source, new("Gate", "Author", "", ["Ada"]));
        var roles = draft.Cast.Where(person => person.Id != FullBookCompiler.BaselineId).Select(person => person.Id).Order().ToArray();
        var views = roles.Select(_ => new RolePassage(["The key reached the gate."], ["Offer to help", "Wait"])).ToArray();
        var story = new PairedStory(2, "At the gate", "Chapter 1", roles, [new("At the gate", views, [])
        {
            Rules = [.. Enumerable.Range(0, 3).Select(seat => new SharedRule(1) { Choices = [new(seat, 0)] }), new(2)]
        }, new("Through", roles.Select(_ => new RolePassage(["The gate opened."], [])).ToArray(), []),
           new("Waiting", roles.Select(_ => new RolePassage(["The gate stayed shut."], [])).ToArray(), [])]);
        var prepared = await PairedRoutePreparation.PrepareAsync(draft, source, new PairedProposalProvider(story),
            Path.Combine(parent, "group-cache"), default);
        Check.That(prepared.PairedRoutes is [{ Approved: false, Story: { Version: 2, Roles.Length: 3 }, Evidence.ParagraphId: "p" }],
            "Studio proposes a cited three-role encounter as ordered rules and leaves it for author review");
    }

    private static void CheckEmotionalImport(StudioDraft draft, ImportedBook source, string lead, StoryPackage package)
    {
        var episode = draft.Scenes.First(s=>s.Viewpoint==lead && s.Chapter==1);
        var direct = episode.Choices.Single(c=>c.EmotionalReaction is not null);
        var reaction = direct.EmotionalReaction!;
        Check.That(reaction.Evidence.ParagraphId=="p1" && source.Chapters[0].Paragraphs[0].Text.Contains(reaction.Evidence.Quote),
            "upload-time generation traces the recipient's concern to the local source");
        var opening=package.StartReading("as-"+lead);
        var record=package.Book.Scenes.Single(s=>s.Id==opening.SceneId).Actions.Single(a=>a.Label==direct.Label);
        var answered=StoryEngine.Apply(package.Book,opening,record.Id);
        Check.That(answered.CharacterMemories.Any(m=>m.CharacterId==reaction.Effect.CharacterId && m.Item==reaction.Effect.Memory) &&
            StoryEngine.Available(package.Book,answered).Any(a=>a.Label==reaction.Effect.FollowupLabel),
            "a generated direct choice earns its own reunion on the repeat encounter");
        var ignored=StoryEngine.Apply(package.Book,opening,"role."+lead+".1.choice.2");
        Check.That(!StoryEngine.Available(package.Book,ignored).Any(a=>a.Label==reaction.Effect.FollowupLabel),
            "the other generated choice never acquires the response");
        bool Invalid(SceneChoice changed) => EditionCompiler.Check(draft with { Scenes=draft.Scenes.Select(s=>s==episode
            ? s with { Choices=[changed,..s.Choices.Where(c=>c!=direct)] } : s).ToList() },source,[lead]).Count>0;
        Check.That(Invalid(direct with { Label="Privately consider what Liv said" }) &&
            Invalid(direct with { EmotionalReaction=reaction with { Evidence=new("p4","Ada looked toward the ferry.") } }) &&
            Invalid(direct with { EmotionalReaction=reaction with { Evidence=new("p1","Mara smiled.") } }) &&
            Invalid(direct with { EmotionalReaction=reaction with { Evidence=new("p1","An invented citation.") } }) &&
            Invalid(direct with { EmotionalReaction=reaction with { Effect=reaction.Effect with { CharacterId="absent" } } }),
            "the importer rejects inward acts, future or fabricated evidence and absent recipients");
    }

    private static void CheckSourceRecurrences(string directory, ImportedBook source, string lead)
    {
        ChapterOpportunity[] discoveries = [
            new(1,"p2","Study the amber seal","The impression is still legible.","The amber seal lay on the sill.","The seal recalls the sill.","unspecified",true),
            new(2,"p3","Read the ledger","The name is entered.","The ledger contained Ada’s name.","The entry comes to mind.","unspecified",true)
            { Subject="ferry" }
        ];
        SourceOpportunities.Bind(directory,source,discoveries);
        var path = Path.Combine(directory,"authoring","section-opportunities.json");
        var editorial = JsonSerializer.Deserialize<ChapterOpportunity[]>(File.ReadAllText(path),JsonSerializerOptions.Web)!;
        var evidence = editorial[0].LaterAppearance;
        Check.That(evidence is {Chapter:3,ParagraphId:"p4",Subject:"amber seal"} &&
            source.Chapters[2].Paragraphs.Single().Text.Contains(evidence.Quote,StringComparison.Ordinal) &&
            editorial[1].LaterAppearance is null,"legacy discoveries are grounded in a later paragraph, and an unrelated nominated subject cannot produce a recall");
        var module = Path.Combine(directory,"world","source-discoveries.json");
        var first = File.ReadAllText(module);
        SourceOpportunities.Bind(directory,source,editorial);
        Check.That(first == File.ReadAllText(module),"rebinding cached section discoveries is deterministic");

        var package = StoryPackage.Load(directory);
        var reading = package.StartReading("as-"+FullBookCompiler.BaselineId);
        var book = package.Book;
        Reading Forward(Reading state,int chapter)
        {
            var target = book.Scenes.Single(s => s.Chapter==chapter && !s.Ending && s.ViewpointId==FullBookCompiler.BaselineId);
            return StoryEngine.Apply(book,state,StoryEngine.Available(book,state).First(a => a.To==target.Id).Id);
        }
        bool CanRecall(Reading state) => StoryEngine.Available(book,state).Any(a => a.Id=="recall-source-1");
        var ignored = Forward(Forward(reading,2),3);
        var observed = Forward(StoryEngine.Apply(book,reading,"consider-source-1"),2);
        Check.That(!CanRecall(observed) && !CanRecall(ignored),"recall skips unrelated sections and is gated by this reading's original choice");
        observed = Forward(observed,3);
        Check.That(CanRecall(observed) && !CanRecall(StoryEngine.Apply(book,observed,"recall-source-1")),
            "an established recurrence can be recalled once when its subject actually returns");
        var enter = PovChoices.InSection(book,book.Scenes.Single(s => s.Id==observed.SceneId)).Single(c => c.Person.Id==lead);
        Check.That(!CanRecall(StoryEngine.Apply(book,observed,enter.Action.Id)),"source narrator discoveries stay private when changing viewpoint");
    }

    private static void CheckPersonaRecurrences(string parent)
    {
        var source = new ImportedBook("The letter.pdf",new string('b',64),3,[
            new(1,"The morning mail",[new("opening",1,1,"Ada said she would keep the letter.")]),
            new(2,"The crossing",[new("crossing",2,2,"Ada said the ferry would be late.")]),
            new(3,"Home",[new("home",3,3,"Ada said she had read the letter twice.")])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The letter","Author","A small town",["Ada"]));
        var role = draft.Cast.Single(p => p.Name=="Ada").Id;
        var scenes = draft.Scenes.Where(s => s.Viewpoint==role).OrderBy(s => s.Order).ToArray();
        var first = scenes[0];
        var letter = first.Choices.Single(c => c.CallbackSubject=="the letter");
        first.Choices.Add(new("Listen to the promise","Ada listens.","The letter was mentioned.",null,null,
            "Recall the promise","The promise comes to mind on the ferry."));
        var explicitChoice = new SceneChoice("Attend to the promise","Ada considers it.","She remembers the promise.",null,null,
            "Recall it back at home","The promise returns to mind.")
            { CallbackTarget = new(scenes[^1].Order,scenes[^1].Evidence[0]) };
        first.Choices.Add(explicitChoice);
        var folder = Path.Combine(parent,"persona-recurrences");
        EditionCompiler.Write(folder,"letter","1.0","The letter","Author",draft,source,[role]);
        var book = StoryPackage.Load(folder).Book;
        var middle = book.Scenes.Single(s => s.ViewpointId==role && s.Chapter==2 && !s.Ending);
        var end = book.Scenes.Single(s => s.ViewpointId==role && s.Chapter==3 && !s.Ending);
        Check.That(middle.Actions.Any(a => a.Label=="Recall the promise") && !middle.Actions.Any(a => a.Label==letter.CallbackLabel)
            && end.Actions.Any(a => a.Label==letter.CallbackLabel) && end.Actions.Any(a => a.Label==explicitChoice.CallbackLabel),
            "persona callbacks preserve reviewed next-scene writing and can land on a later cited encounter with an observed object");
        first.Choices[^1] = explicitChoice with { CallbackTarget = new(scenes[1].Order,scenes[^1].Evidence[0]) };
        Check.That(EditionCompiler.Check(draft,source,[role]).Any(p => p.Contains("callback",StringComparison.OrdinalIgnoreCase)),
            "a persona callback cannot claim evidence from a different scene");
    }

    private static void CheckLocalDetails()
    {
        var source = new ImportedBook("Landing.md",new string('c',64),1,[
            new(1,"Absence",[new("p1",1,1,"It was not a door she had lost.")]),
            new(2,"Comparison",[new("p2",1,1,"It felt like showing a book to somebody across the water.")]),
            new(3,"Plans",[new("p3",1,1,"The wind could catch her before she reached the gate.")]),
            new(4,"Arrival",[new("p4",1,1,"She opened the gate. The lane was empty.")]),
            new(5,"Paper",[new("p5",1,1,"The letter felt like a book in her hand.")])], []);
        var draft = FullBookCompiler.CreateDraft(source, new("The landing","Author","",[]));
        var chapters = draft.Scenes.Where(s => s.Viewpoint == FullBookCompiler.BaselineId).ToArray();
        Check.That(chapters.Length == 5 && chapters.Take(3).All(s => s.Details.Count == 0) &&
            chapters[3].Details.Single().Name == "the gate" && chapters[4].Details.Single().Name == "the letter",
            "literal objects keep their own names, while comparisons, negations and imagined journeys add no prop");
    }

    private static void CheckEditorialIdentities()
    {
        var source = new ImportedBook("Crossing.pdf",new string('a',64),3,[
            new(1,"Landing",[new("p1",1,1,"Jo took the rope. The Ferryman stood by the boat. Finally smiled.")]),
            new(2,"House",[new("p2",2,2,"Jo quietly opened a window. The door opened.")]),
            new(3,"Office",[new("p3",3,3,"The visitor with the red hat signed the ledger.")])
        ],[]);
        var register = new SourceCastRegister(source.Sha256,[
            new("Jo Lake",[],[new("p1","Jo took the rope.")]) { AliasesByChapter = new() { ["Jo"]=[1] } },
            new("Jo Wise",[],[new("p2","Jo quietly opened a window.")]) { AliasesByChapter = new() { ["Jo"]=[2] } }
        ])
        {
            IgnoredNames=["Finally"],
            Encounters=[new("Jo Lake","p3","signed the ledger.")]
        };
        var request = new StudioRequest("Crossing","The author","",["The Ferryman"]);
        var draft = FullBookCompiler.CreateDraft(source,request,register:register);
        int[] Chapters(string name) => draft.Scenes.Where(s=>s.Viewpoint==draft.Cast.Single(p=>p.Name==name).Id)
            .Select(s=>s.Chapter).ToArray();
        Check.That(Chapters("Jo Lake").SequenceEqual([1,3]) && Chapters("Jo Wise").SequenceEqual([2]) &&
            Chapters("The Ferryman").SequenceEqual([1]) && draft.Cast.All(c=>c.Name is not "Jo" and not "Finally"),
            "a shared short name is resolved in its chapter, an article cannot act as a character, and the editor can restore a cited encounter");
        var fabricated = register with { Encounters=[new("Jo Lake","p3","hid the ledger.")] };
        Check.Throws<InvalidDataException>(()=>FullBookCompiler.CreateDraft(source,request,register:fabricated),
            "an editorial scene cannot be attached to a fabricated source quotation");
    }

    private sealed class ProfileProvider:IStoryProvider
    {
        public bool Enabled=>true;
        public int Calls {get;private set;}
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Calls++;
            var people=JsonSerializer.SerializeToElement(input).GetProperty("people").EnumerateArray().ToArray();
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new{people=people.Select(p=>new{
                id=p.GetProperty("id").GetString(),motivation=p.GetProperty("name").GetString()=="Ivo" ? "" : "Focus on the crossing.",
                profile=p.GetProperty("name").GetString()=="Ivo" ? "" : "Makes room for others while waiting.",
                phases=p.GetProperty("observations").EnumerateArray().Where(o=>p.GetProperty("name").GetString()!="Ivo").Select(o=>new{source=o.GetProperty("source").GetInt32(),
                    disposition="Attentive after observation "+o.GetProperty("source").GetInt32()+"."})})}));
        }
    }

    private sealed class FixtureProvider:IStoryProvider
    {
        public int Calls {get;private set;}
        public bool SawCorrection {get;private set;}
        private bool reviewed;
        public bool Enabled=>true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Calls++;
            var json=JsonSerializer.SerializeToElement(input);
            var episodes=json.GetProperty("scenes").EnumerateArray().ToArray();
            if(task==StoryTask.Reasoning)
            {
                var ids=episodes.Select(e=>e.GetProperty("id").GetInt32()).ToList();
                var reject=reviewed ? -1 : ids[0];
                reviewed=true;
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
                {approved=ids.Where(id=>id!=reject),issues=new[]{new{id=reject,problem="Keep the response in the present scene."}}}));
            }
            if(episodes.Any(e=>e.GetProperty("revisionNote").ValueKind==JsonValueKind.String))SawCorrection=true;
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { scenes=episodes.Select(e =>
            {
                var anchor=e.GetProperty("focus").GetString()!;
                var targeted=anchor=="Ada asked Liv about the letter." && e.GetProperty("actor").GetString()=="Ada";
                const string contact="Ada asked Liv to read the first line with her.";
                var liv=targeted ? e.GetProperty("people").EnumerateArray().Single(p=>p.GetProperty("Name").GetString()=="Liv").GetProperty("Id").GetString() : null;
                var emotional=targeted ? new CitedEmotionalReaction(
                    new(liv!,"relief","Ada asked for my help with the first line.","Liv waited to hear Ada out.",
                        "Ask Liv about that first line","Liv repeated it, slowly this time."),
                    new("p1",anchor),contact) : null;
                var practical = e.GetProperty("actor").GetString()=="Ivo";
                var actorId=e.GetProperty("actorId").GetString()!;
                return new {id=e.GetProperty("id").GetInt32(),title="At the river",
                    passage=targeted ? "The tide had turned. “Shall we?” “Wait.” “Wait.” “Again.” “Alone?”" : anchor,
                    speech=targeted ? new object[]{
                        new {characterId=actorId,quote="“Shall we?”"},new {characterId=liv,quote="“Together.”"},
                        new {characterId=actorId,quote="“Wait.”"},new {characterId=actorId,quote="“Again.”"},
                        new {characterId=liv,quote="“Again.”"},new {characterId="absent",quote="“Alone?”"},
                        new {characterId=actorId,quote="“Invented.”"},new {characterId=actorId,quote="The tide had turned."}
                    } : null,
                    anchor,trait=practical ? "" : "Attentive to the crossing.",
                    exploration=new PreparedExploration(new("Pause and listen",["listen closely"],"A brief pause makes room to listen."),
                        new("Hold the silence",["stay quiet"],"The pause lasts one breath longer.")),
                    choices=new[]{new {label=targeted ? "Ask Liv to read aloud":"Wait",outcome=targeted ? contact+" “Together.”":"The ferry waits.",knowledge=practical ? "" : "The ferry waited.",emotionalReaction=emotional},
                        new {label="Go on",outcome="The crossing continues.",knowledge=practical ? "" : "The tide had turned.",emotionalReaction=(CitedEmotionalReaction?)null}}};
            })}));
        }
    }
}
