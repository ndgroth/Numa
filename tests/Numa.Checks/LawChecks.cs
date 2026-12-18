using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LawChecks
{
    private const string Principle="A low note hardens the clay.";
    private const string Present="The clay rests on the board. A low note hardens the clay. I can hum.";
    private const string Future="The stranger inside the tower is the mayor.";
    private const string Method="Hum a low note over the clay";
    private const string Discovery="""{"operation":"operation-1","method":"Hum a low note over the clay","evidence":"I can hum"}""";

    private static BookEdition Edition(int version=11,bool uncertain=false,string target="clay",bool exposed=false,bool sight=true) => new()
    {
        FormatVersion=version,Id="resonance",Edition="1.0",Title="Sound",Description="A potter's workshop.",Author="Writer",
        StartScene="work",Cover="cover.png",NarrativeStyle=new() { Perspective="First person",Tense="Present",Tone="Quiet" },
        IncidentalPolicy=new(),
        Situations=[new("stamps","protagonist","Stamps") { InitialValue=1,Minimum=0 }],
        Facts=[new() { Id="lesson",Label="The lesson is over.",ReaderVisible=true,Kind="event" },
            new() { Id="delivery",Label="A crate waits outside.",Kind="event" }],
        EventRules=[new("arrive",new("work","learn"),"helper","work","Deliver the crate.")
            { Delay=3,Add=["delivery"],Discoveries=[new("work","A crate waits outside.")] }],
        Scenes=[
            new() { Id="work",Title="The board",Location="Studio",Passage=Present,ViewpointName="Ren",
                People=[new() { Id="helper",Name="Val" }],Surfaces=["board"],InitialPlacements=[new("clay","clay","board")],
                World=new()
                {
                    Senses=sight ? ["sight","hearing"] : ["hearing"],
                    Exposures=exposed ? [new("clay","rain","wet","Rain darkens the clay.")] : [],
                    Laws=[
                        new("resonance",Principle)
                        {
                            RequiresSense="hearing",BlockedBy="storm",
                            Operation=new([target],"hard","The {item} hardens.") { From=exposed ? "wet" : null,
                                Command=uncertain ? "Resonate the {item}" : null,
                                Trial=uncertain ? new(40,30,"firm","The {item} firms along the rim.","The {item} stays soft.")
                                    { AdverseEnvironment="wind" } : null }
                        },
                        new("custom","Only a trained potter can join the guild.") { RequiresFact="lesson",Governs=["join"] },
                        new("fee","One stamp covers a firing.") { RequiresFact="lesson",
                            Adjustment=new("stamps",-1,"I surrender a stamp.",Command:"Pay for the firing") }
                    ]
                },
                Actions=[
                    new() { Id="learn",Label="Take the lesson",Passage="I learn the signs.",Minutes=1,Add=["lesson"],Forbids=["lesson"] },
                    new() { Id="join",Label="Join the guild",Passage="I sign the register.",To="tower" },
                    new() { Id="study",Label="Study the board",Passage="I look down.",Quiet=true,Minutes=1 },
                    new() { Id="leave",Label="Leave the room",Passage="I leave.",To="tower" }
                ] },
            new() { Id="tower",Title="Tower",Location="Tower",Passage=Future,Ending=true }
        ]
    };

    internal static async Task RunAsync(IReadingStore? database=null)
    {
        var root=Directory.CreateTempSubdirectory("numa-law-");
        var owner="laws-"+Guid.NewGuid().ToString("N");
        var store=database ?? new MemoryStore();
        var ids=new List<Guid>();
        try
        {
            var book=Edition();
            var assets=root.CreateSubdirectory("assets");
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,book.Cover));
            await File.WriteAllBytesAsync(Path.Combine(root.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName,"world.json"),"""{"entries":[]}""");
            var catalog=new BookCatalog(root.FullName);
            var published=catalog.Current(book.Id);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,true);
            var (offline,local)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,store,new TestIdentity(owner),writer,menus);
            var resume=new ReaderLibrary(catalog,store,new TestIdentity(owner),offline,local);
            var start=await resume.StartAsync(book.Id);
            ids.Add(start.Id);
            var review=false;
            var proposal=Discovery;
            provider.Reply=(instruction,input)=>
            {
                Check.That(!input.GetRawText().Contains(Future) && !input.GetRawText().Contains("Deliver the crate.") &&
                    !input.GetRawText().Contains("The clay hardens."),"proposals receive no hidden motive, result or next passage");
                if (input.TryGetProperty("method",out _)) return JsonSerializer.Serialize(new { methodSupported=review });
                if (input.TryGetProperty("operations",out var options) && options.GetArrayLength()==1) return proposal;
                return "{}";
            };
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(start.Id,0,"Join the guild"),
                "an authored choice gated by a world law cannot be typed early");
            Check.That(provider.Calls==0 && !start.Choices.Any(c=>c.Id=="join"),"the same law gates suggestions before generation");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(start.Id,0,Method),"novel methods need independent approval");
            review=true;
            proposal=Discovery.Replace("I can hum","I can fly");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(start.Id,0,Method),"evidence must be exact");
            proposal=Discovery;
            var first=await reader.CustomAsync(start.Id,0,Method,start.SubmissionId);
            var calls=provider.Calls;
            var replay=await reader.CustomAsync(start.Id,0,Method,start.SubmissionId);
            var record=(await store.GetAsync(owner,start.Id)).Save.State;
            Check.That(first.Revision==1 && replay.Revision==1 && provider.Calls==calls &&
                first.Paragraphs.Contains("The clay hardens.") && first.KnownFacts.Contains("clay — hard") &&
                record.Turns.Single() is { Attempt.Result:"success", Audit:not null } &&
                record.Turns.Single().Audit!.Changes.Any(c=>c.Kind=="condition" && c.Subject=="clay"),
                "a verified novel action creates a permanent reviewed effect once, with an audit receipt");
            Check.That(!WorldLaws.Opportunities(published.Book,record).Any(),"the same effect cannot be claimed twice");
            var fork=await resume.ForkAsync(start.Id,0);
            ids.Add(fork.Id);
            var storm=await resume.ChangeEnvironmentAsync(fork.Id,fork.Revision,"Rain and thunder");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(storm.Id,storm.Revision,Method),
                "a different environment blocks the method on a fork");
            var learned=await resume.CustomAsync(start.Id,first.Revision,"Take the lesson");
            var projected=(await store.GetAsync(owner,start.Id)).Save.State;
            var forecast=projected.Turns[^1].Audit!.Forecast!;
            Check.That(learned.Choices.Any(c=>c.Id=="join") && forecast.Enabled.Contains("work/join") &&
                forecast.Consequences.Contains("arrive") && !projected.Facts.Contains("delivery") &&
                projected.Events.Single().Outcome==EventOutcome.Pending && !JsonSerializer.Serialize(learned).Contains("crate"),
                "forecast compares with inaction without disclosing or firing a later event");
            if (database==null)
            {
                var test=PreviewNavigation.Open(published,projected);
                var savedReply=provider.Reply;
                provider.Reply=(instruction,input)=>
                {
                    if (!input.TryGetProperty("operations",out _) || !input.TryGetProperty("choices",out var options)) return "{}";
                    var option=options.EnumerateArray().Single(c=>c.GetProperty("label").GetString()=="Pay for the firing");
                    return JsonSerializer.Serialize(new { action=option.GetProperty("id").GetString() });
                };
                await Check.ThrowsAsync<ClarificationNeeded>(()=>PreviewNavigation.AdvanceAsync(published,test,null,"Cover my firing fee",()=>writer),
                    "a provider proposal alone cannot spend the last stamp");
                var paraphrase=await PreviewNavigation.AdvanceAsync(published,test,null,"Pay for the firing",()=>null);
                Check.That(paraphrase.State.SituationHistory.Last().Value==0,"a paraphrase uses the eligible command's bound effect");
                provider.Reply=savedReply;
            }
            await resume.CustomAsync(start.Id,learned.Revision,"wait 3 minutes");
            var due=(await store.GetAsync(owner,start.Id)).Save.State;
            Check.That(due.Events.Single().Outcome==EventOutcome.Applied && due.Facts.Contains("delivery") &&
                due.Turns[^1].Audit!.Changes.Any(c=>c.Kind=="fact" && c.Subject=="delivery" && c.CauseRevision==2),
                "a later consequence traces back to its actual trigger");
            var paid=await resume.CustomAsync(start.Id,due.Revision,"Pay for the firing");
            Check.That(paid.Situations.Contains("Stamps — 0") && !paid.Choices.Any(c=>c.Label=="Pay for the firing"),
                "a manuscript-defined cost consumes the actor's known balance and removes the exhausted opportunity");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(start.Id,paid.Revision,"Pay for the firing"),
                "exhaustion cannot be bypassed by interpretation");
            if (database==null)
            {
                Check.Throws<BookValidationException>(()=>Edition(10).Validate(),"old formats cannot silently ignore world laws");
                Check.Throws<BookValidationException>(()=>Edition(target:"remote").Validate(),"unavailable targets cannot be published");
                await Outcomes();
                await Repair(published);
                await Routing();
                await Import(root);
            }
            Console.WriteLine($"Passed novel methods, graded outcomes and private forecasts using {store.GetType().Name}.");
        }
        finally
        {
            foreach (var id in ids) await store.DeleteAsync(owner,id);
            root.Delete(true);
        }
    }

    private static async Task Outcomes()
    {
        var book=Edition(uncertain:true);
        var state=StoryEngine.Start(book);
        var duplicate = state with { PersonalItems=[new(Guid.NewGuid(),"clay","protagonist",state.SceneId)] };
        Check.That(!WorldLaws.Opportunities(book,duplicate).Any(),"an indistinguishable carried item blocks ambiguous methods");
        var exposed=Edition(exposed:true);
        var dry=StoryEngine.Start(exposed);
        var rainy=StoryEnvironment.Change(exposed,dry,new("Rain","Rain falls.","Rain begins.","rain",null,1) { Kind="rain" }).State;
        var cleared=StoryEnvironment.Change(exposed,rainy,null).State;
        Check.That(!WorldLaws.Opportunities(exposed,rainy).Any() && WorldLaws.Opportunities(exposed,cleared).Single().Condition=="wet",
            "an ongoing exposure cannot silently undo a successful attempt");
        var unsighted=Edition(exposed:true,sight:false);
        var other=StoryEngine.Start(unsighted) with { ItemConditions=cleared.ItemConditions,
            PersonalItems=[new(Guid.NewGuid(),"clay","protagonist","work") { SourceId="clay" }] };
        Check.That(!WorldLaws.Opportunities(unsighted,other).Any(),"possession alone does not disclose an unseen condition");
        var edition=new PublishedBook(book,new(),"trial",new Dictionary<string,string>());
        var run=PreviewNavigation.Open(edition,state);
        var results=new HashSet<string>();
        var label="Resonate the clay";
        for (int i=0;i<80 && results.Count<3;i++)
        {
            var id=StoryEngine.ResolveCustom(book,run.State,label)!;
            var chosen=StoryEngine.Apply(book,run.State,id);
            var typed=await PreviewNavigation.AdvanceAsync(edition,run,null,label+" then leave the room",()=>null);
            var receipt=chosen.Turns[^1].Attempt!;
            results.Add(receipt.Result);
            Check.That(receipt==typed.State.Turns[^1].Attempt && WorldRules.ItemCondition(typed.State,"clay")==receipt.Condition &&
                (receipt.Result=="success")== (typed.Moments[^1].Sequence!.Next!=null),
                "replay and typed attempts agree, with no automatic follow-up after failure or partial success");
            run=await PreviewNavigation.AdvanceAsync(edition,run,null,"Study the board",()=>null);
        }
        Check.That(results.SetEquals(["success","partial","failure"]),"all three graded outcomes occur under stable replay");
        var windy=StoryEnvironment.Change(book,state,new("Wind","The wind rises.","A gust blows.","wind",null,1) { Kind="wind" }).State;
        Check.That(StoryEngine.Apply(book,windy,StoryEngine.ResolveCustom(book,windy,label)!).Turns[^1].Attempt!.Chance==20,
            "a declared adverse condition alters the trial");
    }

    private static async Task Repair(PublishedBook edition)
    {
        using var provider=new ProviderStub();
        using var http=new HttpClient(provider);
        var (writer,_)=ProviderStub.Services(http,true);
        var opening=PreviewNavigation.Open(edition,edition.StartReading(null));
        int drafts=0,reviews=0;
        var accept=true;
        provider.Reply=(instruction,input)=>
        {
            if (input.TryGetProperty("candidatePassage",out _))
                return ++reviews%2==0 && accept ? WritingQualityChecks.Literary :
                    WritingQualityChecks.Literary.Replace("\"continuity\":true","\"continuity\":false");
            drafts++;
            Check.That(!input.GetRawText().Contains("I leave the room.") && input.TryGetProperty("rhythm",out _),
                "a rejected passage is not recycled as evidence");
            return instruction.Contains("Recompose") ? """{"passage":"My eyes rest on the board."}""" :
                """{"passage":"I leave the room."}""";
        };
        var changed=await PreviewNavigation.AdvanceAsync(edition,opening,null,"Study the board",()=>writer);
        Check.That(changed.Moments[^1] is { Source:"ai",Text:"My eyes rest on the board." } && drafts==2 && reviews==2,
            "a material mismatch gets one fresh draft with independent revalidation");
        accept=false;
        var fallback=await PreviewNavigation.AdvanceAsync(edition,opening,null,"Study the board",()=>writer);
        Check.That(fallback.Moments[^1] is { Source:"authored",Text:"I look down." } && drafts==4 && reviews==4,
            "a second failure keeps the prepared outcome without a retry loop");
        var sent=provider.Calls;
        provider.Reply=(instruction,input)=>input.TryGetProperty("candidatePassage",out var candidate)
            ? candidate.GetString()=="I check the board." ? WritingQualityChecks.Literary :
                throw new InvalidOperationException("An unearned operation was forwarded for review.")
            : instruction.Contains("Recompose") ? """{"passage":"I check the board."}""" : """{"passage":"The clay hardens."}""";
        var fixedClaim=await PreviewNavigation.AdvanceAsync(edition,opening,null,"Study the board",()=>writer);
        Check.That(fixedClaim.Moments[^1].Text=="I check the board." && provider.Calls==sent+3 &&
            fixedClaim.State.ItemConditions==null,"a locally detected false effect is repaired and checked without changing state");
        var lingering=await PreviewNavigation.AdvanceAsync(edition,changed,null,"Study the board",()=>null);
        Check.That(NarrativeRhythm.For(edition.Book,edition.Scene("work"),opening.State).Pace=="steady" &&
            NarrativeRhythm.For(edition.Book,edition.Scene("work"),lingering.State).Pace=="observant",
            "repeated quiet play makes room for sensory description");
    }

    private static async Task Routing()
    {
        using var stub=new ProviderStub();
        using var http=new HttpClient(stub);
        const string prefix="Numa:Ai:Adaptive:";
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Numa:Ai:Enabled"]="true",["Numa:Ai:ApiKey"]="stub",["Numa:Ai:Endpoint"]="https://numa.invalid/test",
            [prefix+"Enabled"]="true",[prefix+"TargetMs"]="3000",[prefix+"TargetUsd"]="0.03"
        }).Build();
        foreach (var tier in new[]{"Fast","Deep"})
        {
            var section=config.GetSection(prefix+"Reasoning:"+tier);
            section["Model"]="local/"+tier;
            section["ReasoningEffort"]=tier=="Fast" ? "low" : "high";
            section["InputPerMillion"]="1";
            section["OutputPerMillion"]="5";
            section["ExpectedMs"]="800";
        }
        var settings=new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>
            { [StoryTask.Reasoning]=new("preferred","medium",null),[StoryTask.Prose]=new("writer","low",null) });
        var router=new OpenRouterClient(http,config,settings,NullLogger<OpenRouterClient>.Instance);
        await router.AskAsync(StoryTask.Reasoning,"Select",new { choices=new[]{1,2} },200);
        Check.That(stub.LastModel=="local/Fast" && stub.LastEffort=="low","small requests use the configured fast variant");
        await router.AskAsync(StoryTask.Reasoning,"Review",new { candidatePassage="Draft" },200);
        Check.That(stub.LastModel=="local/Deep" && stub.LastEffort=="high","review selects the more careful variant");
        config[prefix+"Reasoning:Deep:ExpectedMs"]="4000";
        await router.AskAsync(StoryTask.Reasoning,"Review",new { candidatePassage="Draft" },200);
        Check.That(stub.LastModel=="preferred","a slow variant leaves the preferred model untouched");
        config[prefix+"Reasoning:Fast:OutputPerMillion"]="500";
        await router.AskAsync(StoryTask.Reasoning,"Select",new { choices=new[]{1,2} },200);
        Check.That(stub.LastModel=="preferred","a costly variant is skipped");
        await router.AskAsync(StoryTask.Prose,"Write",new { },200);
        Check.That(stub.LastModel=="writer","unrelated tasks retain their own models");
    }

    private static async Task Import(DirectoryInfo root)
    {
        var anchor=new StudioEvidence("work",Present);
        var source=new ImportedBook("Resonance.pdf","sound",1,[new(1,"The board",[new("work",1,1,Present)])],[]);
        var scene=new AdaptedScene(1,1,"ren","The board","Workshop",Present,[],[],[anchor],[],
            [new("Observe","I study the board.","",null,null,"",""),new("Leave","I leave.","",null,null,"","")]);
        var draft=new StudioDraft(new("A season","Workshop",["Respect the setting."],[],[anchor]),
            [new("ren","Ren",[],"A potter.","","",[anchor])],[scene]);
        var model=new ImportModel();
        var prepared=await WorldPreparation.EnrichAsync(draft,source,model,root.CreateSubdirectory("cache").FullName);
        var folder=root.CreateSubdirectory("compiled").FullName;
        EditionCompiler.Write(folder,"sound","1.0","Sound","Writer",prepared,source,["ren"]);
        var package=StoryPackage.Load(folder);
        var reading=package.StartReading("as-ren");
        var law=package.Book.FindScene(reading.SceneId)!.World!.Laws!.Single();
        Check.That(package.Book.FormatVersion==11 && model.Reviewed && law.Operation!.Targets.Single()!="new-clay" &&
            !File.ReadAllText(Path.Combine(folder,"book.json")).Contains("paragraphId") &&
            WorldLaws.Opportunities(package.Book,reading).Single().Target=="clay",
            "a source-based world rule is reviewed, rebound and published without private citations");
        var stress=await VirtualReaders.StressAsync(package);
        Check.That(stress.Paths.Any(p=>p.Id.EndsWith("-stress") && p.Steps.Any(s=>s.Kind=="reject-choice")) &&
            stress.Paths.All(p=>p.Failure==null),"the new edition runs live-path rejection probes offline");
        foreach (var path in stress.Paths)
            Check.That((await VirtualReaders.ReplayAsync(package,stress,path.Id)).Failure==null,"stress paths reproduce");
    }

    private sealed class ImportModel : IStoryProvider
    {
        public bool Enabled=>true;
        public bool Reviewed { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            if (instruction.Contains("NUMA_WORLD_REVIEW"))
            {
                Reviewed=instruction.Contains("world law") && JsonSerializer.Serialize(input,JsonSerializerOptions.Web).Contains(Principle);
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { accepted=true,reason="" }));
            }
            Check.That(instruction.Contains("world.laws"),"Studio requests grounded laws");
            object Element(string kind,string name,string? identity=null,string? surface=null) =>
                new { kind,name,identity,surface,basis="source",description=name+" in the workshop.",paragraph="work",quote=Present };
            var world=new CitedSceneWorld { Laws=[new(new("resonance",Principle)
                { Operation=new(["new-clay"],"hard","The {item} hardens.") },"source",new("work",Present))] };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { scenes=new[]{new { scene=0,world,
                elements=new[] { Element("place","Workshop","new-studio"),Element("surface","board"),Element("prop","clay","new-clay","board") } }}},
                JsonSerializerOptions.Web));
        }
    }
}
