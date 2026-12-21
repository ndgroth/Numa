using System.Text.Json;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class EmergentChecks
{
    private const string Evidence="The seal hums once when struck. Two hums bind an echo. The echo can be released.";
    private const string Cue="A fine tremor travels along the cord.";
    private const string Secret="The courier has crossed the ridge.";
    private static BookEdition Edition(bool cycle=false) => new()
    {
        FormatVersion=12,Id="echo",Edition="1.0",Title="Ridge",Author="Writer",Cover="cover.png",StartScene="hut",
        Description="A day at the signal hut.",NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
        IncidentalPolicy=new() { CommonObjects=["coin","leaf"] },AllowIncidentalItems=true,
        Situations=[new("breath","protagonist","Breath") { InitialValue=4,Minimum=0,Maximum=8 }],
        Facts=[new() { Id="signal",Kind="event",Label="A signal sounded." },
            new() { Id="crossed",Kind="event",Label=Secret }],
        EventRules=[
            new("signal",cycle ? null : new("hut","ring"),"keeper","hut","Relay the note.")
            {
                AfterEvent=cycle ? "journey" : null,Delay=4,Add=["signal"],Hint=new(2,"hearing",Cue,"seal hums")
            },
            new("journey",null,"keeper","hut","Send a courier.") { AfterEvent="signal",Delay=6,Requires=["signal"],Add=["crossed"] }
        ],
        Scenes=[
            new()
            {
                Id="hut",Title="The cord",Location="Hut",ViewpointName="Sol",Passage=Evidence,
                AllowIncidentalItems=true,Surfaces=["shelf"],IncidentalItems=["coin","leaf"],
                People=[new() { Id="keeper",Name="Val",ObservesActions=true }],
                World=new()
                {
                    Body=new("traveller","Standing",1,2,[
                        new("kneel"){EndPosture="Kneeling"},new("reach"){Posture="Standing",Clothing="Cape",Effort=2,FreeGrips=1},
                        new("rise"){EndPosture="Standing"},new("crawl"){Clearance=30},
                        new("change"){EndClothing="Coat"},new("hold"){EndOccupancy=1},new("let-go"){EndOccupancy=0}
                    ]) { Clothing="Cape",Width=42,Unit="cm",RestMinutes=2 }
                },
                Actions=[
                    new() { Id="ring",Label="Ring the bell",Passage="One note carries across the ridge." },
                    new() { Id="kneel",Label="Kneel",Passage="I lower myself." },
                    new() { Id="rise",Label="Stand",Passage="I stand up." },
                    new() { Id="reach",Label="Reach the shelf",Passage="I stretch." },
                    new() { Id="change",Label="Change clothes",Passage="I put my coat on." },
                    new() { Id="hold",Label="Grip the rail",Passage="My fingers close on the rail." },
                    new() { Id="let-go",Label="Release the rail",Passage="I let go." },
                    new() { Id="crawl",Label="Squeeze through",Passage="I crawl." },
                    new() { Id="rest",Label="Look at the sky",Passage="Clouds cross the ridge.",Quiet=true },
                    new() { Id="go",Label="Depart",Passage="I leave.",To="end",SituationRequires=[new("breath") { AtLeast=2 }] },
                    new() { Id="stay",Label="Stay inside",Passage="I wait inside." }
                ]
            },
            new() { Id="end",Title="Home",Location="Home",Passage="I am back.",Ending=true }
        ]
    };

    private static ConceptRule Rule() => new("Bound echo",Evidence,"Loose",
        [new("Loose"),new("Bound") { Blocked=["Ring the bell"] }],
        [new("Loose","Hum twice","Bound","Two notes bind the echo."),new("Bound","Release the echo","Loose","The echo fades.")]);

    internal static async Task RunAsync(IReadingStore? database=null)
    {
        var root=Directory.CreateTempSubdirectory("numa-emergent-");
        var owner="echo-"+Guid.NewGuid().ToString("N");
        var store=database ?? new MemoryStore();
        var ids=new HashSet<Guid>();
        try
        {
            var book=Edition();
            await File.WriteAllBytesAsync(Path.Combine(root.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName,"world.json"),"""{"entries":[]}""");
            var assets=root.CreateSubdirectory("assets");
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,book.Cover));
            var catalog=new BookCatalog(root.FullName);
            var published=catalog.Current(book.Id);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,true);
            var (local,offline)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,store,new TestIdentity(owner),writer,menus);
            var resume=new ReaderLibrary(catalog,store,new TestIdentity(owner),local,offline);
            var start=await resume.StartAsync(book.Id);
            ids.Add(start.Id);
            var result=Rule();
            var approved=false;
            provider.Reply=(instruction,input)=>
            {
                Check.That(!input.GetRawText().Contains(Secret) && !input.GetRawText().Contains("Relay the note."),
                    "unseen consequences stay out of concept and prose prompts");
                if (input.TryGetProperty("proposed",out _))
                    return JsonSerializer.Serialize(new { grounded=approved,safe=true,consistent=true });
                if (input.TryGetProperty("allowDiscovery",out var allowed) && allowed.GetBoolean())
                    return JsonSerializer.Serialize(new {concept=result},JsonSerializerOptions.Web);
                return "{}";
            };
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(start.Id,0,"Hum twice"),
                "an unsupported new mechanism cannot enter a reading");
            approved=true;
            result=Rule() with { Evidence="A future secret" };
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(start.Id,0,"Hum twice"),
                "evidence must be in the actual visible passage");
            result=Rule();
            if (database==null)
            {
                var active=PreviewNavigation.Open(published,published.StartReading(null));
                var planned=await PreviewNavigation.AdvanceAsync(published,active,null,"goal: Learn the seal",()=>null);
                var tracked=await PreviewNavigation.AdvanceAsync(published,planned,null,"track: Hum twice",()=>writer);
                Check.That(tracked.State.Concepts.Single().Rule?.Evidence==Evidence,
                    "the tracking prompt still uses the disclosed manuscript after a planning command");
            }
            var discovered=await reader.CustomAsync(start.Id,0,"Hum twice",start.SubmissionId);
            var count=provider.Calls;
            var replay=await reader.CustomAsync(start.Id,0,"Hum twice",start.SubmissionId);
            Check.That(discovered.Revision==1 && replay.Revision==1 && provider.Calls==count &&
                replay.KnownFacts.Any(f=>f.Contains("Bound echo") && f.Contains("reviewed inference")) &&
                !replay.Choices.Any(c=>c.Id=="ring"),"a new concept has local effects and a single saved receipt");
            await Check.ThrowsAsync<InvalidOperationException>(()=>resume.CustomAsync(start.Id,1,"Ring the bell"),
                "a learned restriction applies to typed actions");
            var released=await resume.CustomAsync(start.Id,1,"Release the echo");
            var edited=await resume.ForkAsync(start.Id,1);
            ids.Add(edited.Id);
            var key=edited.CorrectionTargets.Single(t=>t.Label=="Bound echo").Key;
            var fixedEcho=await resume.CustomAsync(edited.Id,edited.Revision,"correct:"+key+"=Loose");
            var corrected=await resume.CustomAsync(edited.Id,fixedEcho.Revision,"correct:amount.breath=1");
            Check.That(corrected.Situations.Contains("Breath — 1") && corrected.KnownFacts.Any(f=>f.Contains("reader correction")) &&
                released.Situations.Contains("Breath — 4"),"corrections affect only the chosen fork and preserve their origin");
            await Check.ThrowsAsync<InvalidOperationException>(()=>resume.CustomAsync(edited.Id,corrected.Revision,"Depart"),
                "correcting a quantity changes downstream feasibility");
            await Check.ThrowsAsync<InvalidOperationException>(()=>resume.CustomAsync(edited.Id,corrected.Revision,"correct:amount.breath=99"),
                "reader corrections obey existing bounds");
            var earlier=await resume.ForkAsync(edited.Id,0);
            ids.Add(earlier.Id);
            Check.That(!(await store.GetAsync(owner,earlier.Id)).Save.State.Concepts.Any() &&
                !earlier.CorrectionTargets.Any(c=>c.Key.StartsWith("concept.")),"forking before discovery drops the mechanism");
            var rung=await resume.CustomAsync(start.Id,released.Revision,"Ring the bell");
            var foreshadowed=await resume.CustomAsync(start.Id,rung.Revision,"wait 2 minutes");
            Check.That(foreshadowed.Paragraphs.Contains(Cue) && !JsonSerializer.Serialize(foreshadowed).Contains(Secret),
                "a local clue can appear before the outcome, without revealing it");
            var advanced=await resume.CustomAsync(start.Id,foreshadowed.Revision,"wait 9 minutes");
            var saved=(await store.GetAsync(owner,advanced.Id)).Save.State;
            Check.That(!advanced.Paragraphs.Contains(Cue) && saved.Events.Count==2 &&
                StoryEvents.Causes(saved,1).Select(c=>c.RuleId).SequenceEqual(["signal","journey"]) &&
                saved.Events[1].ResolvedMinute==rung.Minute+10 && saved.Facts.Contains("crossed"),
                "a long wait resolves downstream causes exactly once at their own times");
            var before=await resume.ForkAsync(start.Id,foreshadowed.Revision);
            ids.Add(before.Id);
            Check.That((await store.GetAsync(owner,before.Id)).Save.State.Events.Single().Outcome==EventOutcome.Pending,
                "an earlier fork cannot inherit a downstream effect");
            if (database==null)
            {
                Check.Throws<BookValidationException>(()=>Edition(true).Validate(),"cyclic consequences cannot be scheduled");
                await TestBodyAndProse(published,provider,writer);
                TestMemory(published);
                MemoryTransfer();
            }
            Console.WriteLine($"Passed reading-specific concepts, evidence, causal chains and corrections using {store.GetType().Name}.");
        }
        finally
        {
            foreach (var id in ids) await store.DeleteAsync(owner,id);
            root.Delete(true);
        }
    }

    private static async Task TestBodyAndProse(PublishedBook book,ProviderStub provider,StoryWriter writer)
    {
        var run=PreviewNavigation.Open(book,book.StartReading(null));
        Task<SavedRun> Do(SavedRun s,string request)=>PreviewNavigation.AdvanceAsync(book,s,null,request,()=>null);
        bool Allowed(SavedRun s,string id)=>StoryEngine.Available(book.Book,s.State).Any(a=>a.Id==id);
        var kneel=await Do(run,"Kneel");
        var grip=await Do(run,"Grip the rail");
        var partial=await Do(run,"I would like to grip rail");
        Check.That(partial.State.Turns[^1].ActionId=="hold","ordinary first-person phrasing keeps the intended action");
        await Check.ThrowsAsync<ClarificationNeeded>(()=>Do(run,"Grip the rail very carefully"),
            "weak similarity asks a question instead of silently performing the nearest action");
        var fatigued=await Do(run,"Reach the shelf");
        Check.That(!Allowed(run,"crawl") && Allowed(run,"reach") && !Allowed(kneel,"reach") &&
            !Allowed(grip,"reach") && !Allowed(fatigued,"reach") && !Allowed(await Do(run,"Change clothes"),"reach") &&
            Allowed(await Do(fatigued,"wait 4 minutes"),"reach"),"simultaneous space, posture, garments, grips and rest affect feasibility");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Do(grip,"pick up the coin"),"a busy grip cannot pick up another object");
        var accepted=false;
        int reviews=0;
        provider.Reply=(instruction,input)=>
        {
            if (input.TryGetProperty("candidatePassage",out _))
            {
                reviews++;
                return JsonSerializer.Serialize(new {outcome=true,continuity=true,disclosure=true,
                    literary=new {voice=true,dialogue=true,emotion=accepted,specificity=true}});
            }
            if (input.TryGetProperty("localStyle",out _)) return """{"passage":"A cloud trails across the ridge."}""";
            return "{}";
        };
        var first=await PreviewNavigation.AdvanceAsync(book,run,null,"Look at the sky",()=>writer);
        accepted=true;
        var second=await PreviewNavigation.AdvanceAsync(book,run,null,"Look at the sky",()=>writer);
        Check.That(first.Moments[^1].Source=="authored" && second.Moments[^1].Source=="ai" && reviews==3,
            "a literary review checks emotion as well as facts and requires a fresh verdict");
        var repeated=LiteraryReview.Evaluate(LiteraryReview.Profile(book.Scene("hut"),run.State),
            "As before the narrow circle of light moved across the floor in silence.",
            ["At dawn the narrow circle of light moved across the floor in silence."]);
        Check.That(repeated.Repeated && repeated.SharedPhrases>=3,"overlapping description is detected despite changed opening words");
    }

    private static void TestMemory(PublishedBook book)
    {
        var id=Guid.NewGuid();
        var scene=book.Scene("hut");
        var state=book.StartReading(null) with
        {
            CharacterMemories=[
                new("protagonist","keeper","observed-detail","The quay is closed.","hut",1){ItemId=id},
                new("protagonist","keeper","observed-detail","A delivery arrived.","hut",2){Topic="freight",ItemId=id},
                new("protagonist","keeper","observed-detail","An amber bottle.","hut",3){Topic="freight"},
                new("keeper","protagonist","observed-detail","The hidden berth.","hut",4){Topic="freight"},
                ..Enumerable.Range(5,3000).Select(n=>new CharacterMemory("protagonist","keeper","observed-detail","Routine entry "+n,"hut",n))
            ]
        };
        var recalled=CharacterRecall.For(scene,state,"amber").ToArray();
        Check.That(recalled.Length<=8 && recalled.Any(s=>s.Contains("quay")) && recalled.All(s=>!s.Contains("hidden")),
            "a shared topic and an object connect remote experiences without disclosing another person's memory");
        var pattern=ReaderPattern.Learn(state with {Turns=[..Enumerable.Range(1,12).Select(i=>new Turn
            {Revision=i,Typed=true,Offered=["observe","walk"],FromSceneId="hut",SceneId="hut",ActionId="survey-scene"})]});
        Check.That(pattern.Pace=="reflective" && pattern.Guidance=="light","sustained reader behavior adapts pacing and guidance");
    }

    private static void MemoryTransfer()
    {
        const string line="I remember a pale shell.";
        const string evidence="At this table a memory may be passed to another person.";
        const string opening="At this table a memory may be passed to another person. The three settle by the water.";
        var cast=new[]{"a","b","c"};
        var book=new BookEdition
        {
            Id="tides",Edition="1.0",FormatVersion=12,Cover="cover.png",StartScene="a",
            Title="Tides",Author="Writer",Description="A table beside the sea.",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Scenes=cast.Select((id,i)=>new Scene
            {
                Id=id,ViewpointId=id,ViewpointName="Reader "+id,PlaceId="beach",Location="Beach",Title="Table",Passage=opening,
                People=cast.Where(p=>p!=id).Select(p=>new ScenePerson { Id=p,Name="Reader "+p }).ToList(),
                Actions=[new() { Id="switch",Label="Switch seats",Passage="Another seat.",To=cast[(i+1)%3] }]
            }).ToList()
        };
        var state=StoryEngine.Start(book) with { CharacterMemories=[new("a","a","observed-detail",line,"a",0)] };
        var rule=new ConceptRule("Shell memory",evidence,"First",
            [new("First","a"),new("Second","b"),new("Third","c")],
            [new("First","Give the memory","Second","The recollection leaves me."),
             new("Second","Pass it on","Third","I give up the recollection.")]) { Memory=line };
        var proposed=ReadingConcepts.Propose(book,state,rule,opening);
        var transfer=ReadingConcepts.Commit(book,state,proposed,opening);
        var second=StoryEngine.Apply(book,transfer,"switch");
        Check.That(!ReadingCorrections.Targets(book,second).Any(t=>t.Current==line) &&
            CharacterRecall.For(book.FindScene("b")!,second).Contains(line),"the recipient cannot edit a bound memory into another claim");
        var third=StoryEngine.Apply(book,second,StoryEngine.ResolveCustom(book,second,"Pass it on")!);
        var restored=JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(third))!;
        Check.That(!CharacterRecall.For(book.FindScene("a")!,restored).Contains(line) &&
            !CharacterRecall.For(book.FindScene("b")!,restored).Contains(line) &&
            CharacterRecall.For(book.FindScene("c")!,restored).Contains(line) &&
            CharacterRecall.For(book.FindScene("a")!,state).Contains(line),
            "memory stays with the final holder through a three-person chain while the original is untouched");
    }
}
