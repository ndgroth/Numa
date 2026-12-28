using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class InitiativeImportChecks
{
    private const string Purpose = "Rell wanted to learn the lunar tariff";
    private const string Topic = "lunar tariff";
    private const string Clue = "A brass placard showed the lunar tariff was five crowns.";
    private const string Question = "What is the lunar tariff?";
    private const string Second = "How much is the lunar tariff today?";
    private const string Passage = "Anya opened the customs office. Rell wanted to learn the lunar tariff and planned to ask Omi, the clerk. " +
        "Tess also handled the fees. A brass placard showed the lunar tariff was five crowns.";
    private const string Quiet = "Anya opened the customs office. Rell greeted Omi at the door. Tess waved. " +
        "A brass placard showed the lunar tariff was five crowns.";
    private const string Private = "PRIVATE future office closure";
    private sealed record Fixture(StudioDraft Draft,ImportedBook Source,string Role,string Actor,string Contact);

    private static Fixture Create(string text=Passage,params string[] others)
    {
        string[] names = ["Anya","Rell","Omi","Tess",..others];
        var chapters = new ImportedChapter[]
        {
            new(1,"The office",[new("public",1,1,text)]),
            new(2,"The quay",[new("later",2,2,"Anya waited on the distant quay.")])
        };
        var source = new ImportedBook("office.md",ManuscriptCast.Hash(chapters),2,chapters,[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The crossing","Writer","",["Anya"]));
        var host = draft.Cast.Single(c => c.Name == "Anya");
        var guests = names.Skip(1).Select((name,i) => new CastProfile("guest-"+i,name,[],"A local resident.",
            Private,Private,[new("public",text)])).ToArray();
        var cast = draft.Cast.Where(c => c.Id == FullBookCompiler.BaselineId || c.Id == host.Id).Concat(guests).ToList();
        var scenes = draft.Scenes.Where(s => s.Viewpoint == FullBookCompiler.BaselineId).ToList();
        var citation = new StudioEvidence("public",text);
        scenes.Add(new(10,1,host.Id,"Office","Customs office",text,guests.Select(c => c.Id).ToList(),[],
            [citation],[],[new("Continue as Anya","The moment passes.","",null,null,"","")])
            { SourceContext=text, Participants=guests.Select(c => new SceneParticipant(c.Id,true,null,[citation])
                { CanConverse=true,HearsSpeech=true }).ToList() });
        var quay = chapters[1].Paragraphs[0].Text;
        scenes.Add(new(20,2,host.Id,"Quay","Quay",quay,[],[],[new("later",quay)],[],
            [new("Continue as Anya","The moment passes.","",null,null,"","")]) { SourceContext=quay });
        var windows = StudioSource.Windows(source).Count();
        var reading = new LiteraryReading(1,source.Sha256,windows,windows,text.Length+quay.Length,
            [new(1,citation,"motive","source",Private,["Rell","Omi"],"Rell",3)]) { EmptyWindows=windows-1 };
        return new(draft with { Scenes=scenes,Cast=cast,Literary=reading }, source,host.Id,guests[0].Id,guests[1].Id);
    }

    private sealed class Editor(string mode="",CancellationTokenSource? cancel=null) : IStoryProvider
    {
        internal int Proposals,Reviews;
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            var json = JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(task == StoryTask.Reasoning && !json.Contains(Private) && !json.Contains("distant quay") &&
                !json.Contains("guest-") && !json.Contains("Anya wanted"),"only bounded public excerpts and eligible contacts");
            static Task<JsonElement?> Result(object value) =>
                Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
            if (prompt.Contains("NUMA_REPORT_RECIPIENTS")) return Result(new { rows=Array.Empty<object>() });
            if (prompt.Contains("NUMA_INDEPENDENT_GOAL_REVIEW"))
            {
                Reviews++;
                cancel?.Cancel();
                token.ThrowIfCancellationRequested();
                if (mode == "missing") return Task.FromResult<JsonElement?>(null);
                if (mode == "title") Check.That(json.Contains("wanted to ask Omi, the clerk, about the lunar tariff") &&
                    json.Contains("\"delay\":1"),"the second reader must judge restored names and real timing");
                return Result(new { actor="Rell",source=mode == "wrong-contact" ? "Tess" : "Omi",
                    alreadyKnown=mode=="known",approved=mode != "veto",purpose=mode == "title" ? "wanted to ask" : "wanted to learn",
                    visible=mode == "fabricated" ? "unseen price" : "brass placard" });
            }
            Check.That(prompt.Contains("NUMA_INDEPENDENT_GOAL"),"unexpected independent goal request");
            Proposals++;
            return Result(new { actor="Rell",source=mode == "user" ? "Anya" : "Omi",topic=Topic,
                objective=mode == "title" ? "wanted to ask about the lunar tariff" : Purpose,
                question=Question,delay=mode=="title" ? 0 : 2,retryAfter=3,observation=mode == "later" ? "Anya waited on the distant quay." : Clue,
                alternate="Tess",alternateQuestion=Second });
        }
    }

    internal static async Task RunAsync()
    {
        var fixture = Create();
        var folder = Directory.CreateTempSubdirectory("numa-independent-goal-");
        try
        {
            async Task<StudioDraft> ReadAsync(string name,IStoryProvider provider,CancellationToken token=default) =>
                await InitiativeReview.EnrichAsync(fixture.Draft,fixture.Source,provider,Path.Combine(folder.FullName,name),null,token);
            var editor = new Editor();
            var reviewed = await ReadAsync("approved",editor);
            Check.That(editor is { Proposals:1, Reviews:1 } &&
                reviewed.Initiatives is { Version:1,Considered:1,Incomplete:0,Goals.Count:1 },
                "one verified goal from two local readings");
            var offline = await ReadAsync("approved",StudioModelCalls.CacheOnly);
            Check.That(JsonSerializer.Serialize(offline.Initiatives) == JsonSerializer.Serialize(reviewed.Initiatives),
                "the complete review can resume offline");
            foreach (var mode in new[] { "later","user","missing","fabricated","veto","known","wrong-contact" })
            {
                var invalid = new Editor(mode);
                var rejected = await ReadAsync(mode,invalid);
                await ReadAsync(mode,invalid);
                Check.That(invalid.Proposals == 1 && invalid.Reviews == (mode is "later" or "user" ? 0 : 1) &&
                    rejected.Initiatives is { Goals.Count:0 } status && status.Incomplete == (mode is "veto" or "known" ? 0 : 1),
                    "a wrong role, invented evidence or failed review withholds the plan and survives resume");
            }
            using var cancel = new CancellationTokenSource();
            await Check.ThrowsAsync<OperationCanceledException>(() => ReadAsync("pause",new Editor(cancel:cancel),cancel.Token),
                "an interrupted review cannot schedule a goal");
            var resume = new Editor();
            var continued = await ReadAsync("pause",resume);
            Check.That(resume is { Proposals:0, Reviews:1 } && continued.Initiatives!.Goals.Count == 1,
                "only unfinished work resumes");
            var changed = reviewed with { Scenes=reviewed.Scenes.Select(s => s.Viewpoint == fixture.Role && s.Order == 10
                ? s with { Passage=s.Passage.Replace(Clue,"The wall was blank.") } : s).ToList() };
            Check.That(InitiativeReview.Problems(changed,fixture.Source).Count != 0,
                "removing the cited clue invalidates the plan");
            var missing = reviewed with { Scenes=reviewed.Scenes.Select(s => s.Viewpoint == fixture.Role && s.Order == 10
                ? s with { Participants=s.Participants.Where(p => p.PersonId != fixture.Contact).ToList() } : s).ToList() };
            Check.That(InitiativeReview.Problems(missing,fixture.Source).Count != 0,
                "losing a confirmed speaker invalidates the contact");
            var qualified = Create("Anya opened the customs office. Rell wanted to ask Omi, the clerk, about the lunar tariff. " +
                "Tess handled fees. "+Clue);
            var spelled = await InitiativeReview.EnrichAsync(qualified.Draft,qualified.Source,new Editor("title"),
                Path.Combine(folder.FullName,"qualified"),null,default);
            Check.That(spelled.Initiatives!.Goals.Single() is { Delay:1,
                Objective:"wanted to ask Omi, the clerk, about the lunar tariff" } &&
                InitiativeReview.Problems(spelled,qualified.Source).Count == 0,
                "bind an omitted contact and title only to the complete, reviewed source phrase");
            var full = fixture.Draft with { EventRules=Enumerable.Range(0,BookEdition.EventRuleLimit)
                .Select(i => new StoryEventRule("r"+i,null,fixture.Actor,"site","A duty.")).ToList() };
            var noCapacity = new Editor();
            var retained = await InitiativeReview.EnrichAsync(full,fixture.Source,noCapacity,
                Path.Combine(folder.FullName,"full"),null,default);
            Check.That(noCapacity.Proposals == 0 && retained.Initiatives == null &&
                retained.EventRules.Count == BookEdition.EventRuleLimit,"reserve all authored rules before optional plans");
            await PublishAsync(folder.FullName,reviewed,fixture);
            Console.WriteLine("Passed independent goal import, private review, alternate contact, inspection, replay and privacy.");
        }
        finally { folder.Delete(true); }
    }

    private static async Task PublishAsync(string root,StudioDraft draft,Fixture fixture)
    {
        var directory = Path.Combine(root,"edition");
        EditionCompiler.Write(directory,"channel","1.0","The crossing","Writer",draft,fixture.Source,[fixture.Role]);
        var published = new BookCatalog(directory).Current("channel");
        var book = published.Book;
        var publicData = File.ReadAllText(Path.Combine(directory,"book.json"));
        Check.That(book.FormatVersion == BookEdition.AgencyFormat && book.EventRules.Count == 4 &&
            !publicData.Contains(Private) && !publicData.Contains("initiatives\":",StringComparison.OrdinalIgnoreCase),
            "publish only the reviewed actions and no private profile");
        var start = PreviewNavigation.Open(published,published.StartReading("as-"+fixture.Role));
        var present = await PreviewNavigation.AdvanceAsync(published,start,null,"wait 3 minutes",() => null);
        Check.That(present.State.CharacterMemories.Any(m => m.CharacterId == fixture.Role && m.Kind == "overheard-speech" &&
            m.SubjectId == fixture.Actor && m.Item == Question && m.ObservedAt == 2),
            "a present and attentive reader can actually hear an initiated conversation");
        var next = StoryEngine.Available(book,start.State).Single(ReadingControls.Continue);
        var away = await PreviewNavigation.AdvanceAsync(published,start,next.Id,null,() => null);
        var run = await PreviewNavigation.AdvanceAsync(published,away,null,"wait 12 minutes",() => null);
        var saved = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
        Check.That(saved.State.Events.Count == 3 && saved.State.Events.All(e => e.Outcome == EventOutcome.Applied) &&
            saved.State.SocialHistory.Count(c => c.Kind == "consultation" && c.Response == "unanswered") == 2 &&
            saved.State.CharacterMemories.Any(m => m.CharacterId == fixture.Actor && m.Item == Clue) &&
            saved.State.CharacterMemories.All(m => m.CharacterId != fixture.Role || m.Item != Question && m.Item != Second) &&
            saved.Moments.All(m => !m.Text.Contains(Question) && !m.Text.Contains(Second)),
            "two unanswered conversations lead to an independently observed clue while the reader is elsewhere");
    }

    private static async Task DiscoverAsync(IStoryProvider local,bool society=false)
    {
        string[] lines = ["“Good morning,” Mira said.","“Welcome aboard,” Doran answered.",
            society ? "Una nodded as Mira prepared to ask Doran about the island fare and tell Jules the answer, and Jules asked Una to wait beside a sign listing the island fare as four marks." :
                "Una nodded as Mira prepared to ask Doran, the conductor, about the island fare while a board by the gate listed the island fare as four marks."];
        var chapters = new ImportedChapter[]
        {
            new(1,"The pier",lines.Select((s,i) => new SourceParagraph($"f{i}",1,1,s)).ToArray()),
            new(2,"The crossing",[new("g1",2,2,"Una stepped onto the boat.")])
        };
        var source = new ImportedBook("ferry.md",ManuscriptCast.Hash(chapters),2,chapters,[]);
        var root = Directory.CreateTempSubdirectory("numa-initiative-discovery-");
        try
        {
            var cast = await ManuscriptCast.ReadAsync(source,null,local,root.FullName,readLiterature:true);
            var draft = FullBookCompiler.CreateDraft(source,new("The crossing","Writer","",[]),analysis:cast);
            draft = cast.Reconcile(draft,source) with { Literary=cast.Literary };
            foreach (var scene in draft.Scenes.Where(s => s.Viewpoint != FullBookCompiler.BaselineId && s.Chapter == 1))
                Console.WriteLine($"Scene for {draft.Cast.Single(p => p.Id == scene.Viewpoint).Name} · speakers {scene.Participants.Count(p => p.CanConverse)} · {scene.Passage}");
            var reviewed = await InitiativeReview.EnrichAsync(draft,source,local,root.FullName,null,default);
            var goals = reviewed.Initiatives?.Goals ?? [];
            var known = draft.Cast.ToDictionary(c => c.Id,c => c.Name);
            var match = goals.Count(g => known[g.ActorId] == "Mira" && known[g.SourceId] == "Doran" &&
                g.Topic.Contains("island fare",StringComparison.OrdinalIgnoreCase) && g.Observation.Quote.Contains("four marks"));
            Console.WriteLine($"Unattributed text · selected {reviewed.Initiatives?.Considered ?? 0}, retained {goals.Count}, exact goal {match}.");
            if (goals.Count != 0)
            {
                var ids = reviewed.Scenes.Select(s => s.Viewpoint).Distinct().ToArray();
                string path = Path.Combine(root.FullName,"edition");
                EditionCompiler.Write(path,"islands","1.0","The crossing","Writer",reviewed,source,ids);
                var book = new BookCatalog(path).Current("islands");
                var run = PreviewNavigation.Open(book,book.StartReading("as-"+goals[0].Viewpoint));
                run = await PreviewNavigation.AdvanceAsync(book,run,null,"wait 120 minutes",() => null);
                Console.WriteLine($"Applied {run.State.Events.Count(e => e.Outcome == EventOutcome.Applied)} events. " +
                    $"Inspection recorded {run.State.CharacterMemories.Any(m => m.CharacterId == goals[0].ActorId && m.Item == goals[0].Observation.Quote)}.");
                if (society)
                {
                    var relays = run.State.SocialHistory.Where(s => s.Kind == "relay").ToArray();
                    Console.WriteLine($"Approved sharing {goals.Count(g => g.Sharing != null)} · " +
                        $"received by Jules {relays.Count(r => known[r.ActorId] == "Mira" && known[r.SubjectId] == "Jules")} · " +
                        $"other deliveries {relays.Count(r => known[r.SubjectId] != "Jules")}");
                }
            }
        }
        finally { root.Delete(true); }
    }

    internal static async Task LocalAsync(string model,bool discover)
    {
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var local = new LiteraryAudit.LocalAnalysis(http,installed.Name);
        if (discover)
        {
            await DiscoverAsync(local);
            return;
        }
        foreach (var input in new[] { Passage,Quiet })
        {
            var fixture = Create(input);
            var root = Directory.CreateTempSubdirectory("numa-independent-local-");
            try
            {
                var result = await InitiativeReview.EnrichAsync(fixture.Draft,fixture.Source,local,root.FullName,null,default);
                Check.That(InitiativeReview.Problems(result,fixture.Source).Count == 0,"valid local goals");
                var study = result.Initiatives;
                var matched = study?.Goals.Count(g => g.ActorId == fixture.Actor && g.SourceId == fixture.Contact &&
                    g.Topic.Contains(Topic,StringComparison.OrdinalIgnoreCase) && Clue.Contains(g.Observation.Quote,StringComparison.Ordinal)) ?? 0;
                Console.WriteLine($"{installed.Name} · {(input == Passage ? "stated goal" : "ordinary greeting")} · " +
                    $"reviewed {study?.Considered ?? 0}, incomplete {study?.Incomplete ?? 0}, retained {study?.Goals.Count ?? 0}, " +
                    $"correct actor, contact, topic and observation {matched}.");
            }
            finally { root.Delete(true); }
        }
    }
}
