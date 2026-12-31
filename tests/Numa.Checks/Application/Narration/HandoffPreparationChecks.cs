using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class HandoffPreparationChecks
{
    private const string First = "Ruth held the second brass key out to Ada. Ada took it from her.";
    private const string Later = "Ada returned the second brass key to Ruth. Ruth looked at it and tucked it away.";

    internal static async Task RunAsync()
    {
        await SourceStorageChecks.RunAsync();
        var source=new ImportedBook("workshop.pdf","second-key",2,[
            new(1,"Saturday",[new("p1",1,1,First+" The clock struck one.")]),new(2,"Monday",[new("p2",2,2,Later)])],[]);
        var original=FullBookCompiler.CreateDraft(source,new("The workshop","Author","1911",["Ada","Ruth"]));
        var people=original.Cast.Where(p=>p.Id!=FullBookCompiler.BaselineId).ToDictionary(p=>p.Name,p=>p.Id);
        var first=new StudioEvidence("p1", First);
        var later=new StudioEvidence("p2", Later);
        var opening=new PreparedTurn("Confier la deuxième clé",["lui donner la clé"],"Ada prit la deuxième clé de Ruth.");
        var followup=new PreparedTurn("Rendre la clé",["récupérer la clé"],"Ruth remit la clé dans sa poche.");
        var connection=new ThreadConnection("p1","p2",opening,followup){Participant="Ruth"};
        var thread=new ManuscriptThread("trust","trust","Two keys",[
            new(1,"Ada accepts the key",first),new(2,"Ada gives it back",later)]){Connection=connection};
        var choice=new SceneChoice("Hand Ada the key",opening.Passage,"",null,null,"Take the key back",followup.Passage);
        var firstKey=new CitedPossession("cash-key","cash drawer key",people["Ada"],first);
        var secondKey=new CitedPossession("other-key","second brass key",people["Ada"],later);
        var scenes=original.Scenes.Select(s=>s.Viewpoint!=people["Ruth"] ?
            s.Viewpoint==people["Ada"] && s.Chapter==1 ? s with { InterventionAfter="p1", InterventionQuote=First } : s : s with
        {
            Present=[people["Ada"]],
            Evidence=[s.Chapter==1 ? first : later],
            Possessions=s.Chapter==1 ? [firstKey] : [firstKey,secondKey],
            InterventionAfter=s.Chapter==1 ? "p1" : null, InterventionQuote=s.Chapter==1 ? "out to Ada." : null,
            Choices=s.Chapter!=1 ? s.Choices : [choice]
        }).ToList();
        var scratch=Directory.CreateTempSubdirectory("numa-handoff-");
        try
        {
            var input=original with {Scenes=scenes,Threads=[thread]};
            var provider=new Reviewer(people);
            var draft=await TransferPreparation.EnrichAsync(input,source,provider,Path.Combine(scratch.FullName,"cache"));
            Check.That(provider.Calls>0 && draft.Threads.Single().Connection is {OpeningHandoff:not null,FollowupHandoff:not null},
                "model judgments bind a cross-chapter transfer and its return");
            Check.That(draft.SourceHandoffs.Count==2,"source handoffs are discovered independently of the suggested choices");
            string path=Path.Combine(scratch.FullName,"edition");
            EditionCompiler.Write(path,"the-workshop","1.0","The workshop","Author",draft,source,draft.Scenes.Select(s=>s.Viewpoint).Distinct().ToList());
            var safe=new PreparedExploration(new("Look at the clock",["see the clock"],"It was late."),
                new("Listen for the tick",["listen to it"],"The ticking went on."));
            var discoveries=new List<ChapterOpportunity>
            {
                new(1,"p1","Put away the key","Ruth put the key away.","Ruth has the key.","She remembered the key.","interior",true){Exploration=safe},
                new(2,"p2","Observe the return","Ruth watched Ada.","Ada returned it.","She remembered the handoff.","interior",true)
                    {Exploration=new(opening,followup)}
            };
            var reviewed=await new SourceOpportunities(provider).ReviewAsync(source,discoveries,Path.Combine(scratch.FullName,"chapters"));
            SourceOpportunities.Bind(path,source,reviewed);
            var pkg=StoryPackage.Load(path);
            Check.That(pkg.Book.Scenes.Where(s=>s.ViewpointId==FullBookCompiler.BaselineId && !s.Ending)
                .All(s=>s.SourceHandoffs.Count==1),"multiple citations of the same handoff produce one chronological event");
            Check.That(pkg.Book.Rules.All(r=>r.Action.Id!="consider-source-1") &&
                pkg.Book.Rules.Any(r=>r.Action.Id=="consider-source-2") &&
                pkg.Book.Scenes.Single(s=>s.ViewpointId==FullBookCompiler.BaselineId && s.Chapter==1&&!s.Ending)
                    .Actions.Any(a=>a.Label==safe.Opening.Label) &&
                pkg.Book.Scenes.Single(s=>s.ViewpointId==FullBookCompiler.BaselineId && s.Chapter==2&&!s.Ending)
                    .Actions.All(a=>a.Label!=opening.Label),
                "rejected chapter prose and optional explorations are independently omitted without removing approved siblings");
            foreach(var role in new[]{FullBookCompiler.BaselineId,people["Ruth"]})
            {
                var start=pkg.StartReading("as-"+role);
                var actor=role!=FullBookCompiler.BaselineId;
                var offer=actor ? choice.Label : opening.Label;
                var handoff=StoryEngine.Available(pkg.Book,start).Single(a=>a.Label==offer);
                var originalKey=start.PersonalItems.Single(p=>p.SourceId==handoff.Handoff!.ItemId);
                Check.That(originalKey.HolderId==people["Ruth"] && originalKey.SourceId=="other-key" &&
                    originalKey.OriginalOwnerId==people["Ruth"], "earlier giver and later observed holder share one specific key");
                var chosen=StoryEngine.Apply(pkg.Book,start,handoff.Id);
                if(!actor)
                {
                    var onward=StoryEngine.Available(pkg.Book,start).First(a=>a.To!=null && pkg.Book.Scenes.Any(s=>s.Id==a.To && s.Chapter==2 && s.ViewpointId==role));
                    var baseline=StoryEngine.Apply(pkg.Book,start,onward.Id);
                    Check.That(baseline.PersonalItems.Single(p=>p.Id==originalKey.Id).HolderId==people["Ada"] &&
                        StoryEngine.ResolveCustom(pkg.Book,baseline,followup.Label)==null,"finishing the source chapter commits its narrated handoff without earning an optional choice");
                    var toEnd=StoryEngine.Available(pkg.Book,baseline).First(a=>a.To!=null && pkg.Book.Scenes.Any(s=>s.Id==a.To && s.Ending));
                    var ended=StoryEngine.Apply(pkg.Book,baseline,toEnd.Id);
                    Check.That(ended.PersonalItems.Single(p=>p.Id==originalKey.Id).HolderId==people["Ruth"],"reading to the end commits the final return");
                    var moved=start with {PersonalItems=[originalKey with {HolderId=null,Placement=new("workshop","bench","on")} ]};
                    Check.That(StoryEngine.Apply(pkg.Book,moved,onward.Id).PersonalItems.Single().Placement!=null,
                        "an incompatible branch cannot take the missing key from the bench by advancing the source");
                    var marks=pkg.Book.Scenes.Single(s=>s.Id==start.SceneId).Interventions;
                    foreach(var (name,expected) in new[]{("Ruth","Ruth"),("Ada","Ada")})
                    {
                        var marker=marks.Single(m=>m.ActionId.Contains(people[name],StringComparison.Ordinal));
                        var observed=StoryEngine.Apply(pkg.Book,start,marker.ActionId,marker.Offset);
                        var fromPicker=StoryEngine.Apply(pkg.Book,start,marker.ActionId);
                        Check.That(observed.PersonalItems.Single(p=>p.Id==originalKey.Id).HolderId==people[expected],
                            $"switching to {name} at the actual source anchor respects the observed transfer boundary");
                        Check.That(fromPicker.PersonalItems.Single(p=>p.Id==originalKey.Id).HolderId==people[expected],
                            $"entering {name}'s encounter from the chapter picker uses its own source position");
                    }
                    chosen=StoryEngine.Apply(pkg.Book,chosen,onward.Id);
                    Check.That(chosen.CharacterMemories.Count(m=>m.Kind=="gave-item" && m.ItemId==originalKey.Id)==1,
                        "a handoff selected explicitly is not replayed on chapter completion");
                }
                var resumed=JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(chosen))!;
                var received=resumed.PersonalItems.Single(p=>p.Id==originalKey.Id);
                if(actor) Check.That(resumed.PersonalItems.Single(p=>p.SourceId=="cash-key").HolderId==people["Ada"],
                    "the similar first key stays with its original holder");
                Check.That(received.HolderId==people["Ada"] && resumed.CharacterMemories.Any(m=>m.CharacterId==people["Ada"] &&
                    m.Kind=="received-item" && m.ItemId==received.Id), "the recipient and item memory survive save and resume");
                var back=StoryEngine.Available(pkg.Book,resumed).Single(a=>a.Label==(actor ? choice.CallbackLabel : followup.Label));
                var misplaced=resumed with {PersonalItems=[received with {HolderId=null,Placement=new("workshop","bench","on")} ]};
                Check.That(!StoryEngine.Available(pkg.Book,misplaced).Any(a=>a.Id==back.Id),"an absent item cannot be handed back");
                var done=StoryEngine.Apply(pkg.Book,resumed,back.Id);
                Check.That(done.PersonalItems.Single(p=>p.Id==originalKey.Id).HolderId==people["Ruth"] &&
                    done.PersonalItems.Count(p=>p.SourceId==received.SourceId)==1 &&
                    done.CharacterMemories.All(m=>m.CharacterId!=FullBookCompiler.BaselineId),
                    "the named holder receives the original item and the narrator is never a participant");
            }
            var hypothetical=await TransferPreparation.EnrichAsync(input,source,new Reviewer(people,canonical:false),Path.Combine(scratch.FullName,"alternative"));
            string alternativeDir=Path.Combine(scratch.FullName,"optional");
            EditionCompiler.Write(alternativeDir,"the-workshop","2.0","The workshop","Author",hypothetical,source,hypothetical.Scenes.Select(s=>s.Viewpoint).Distinct().ToList());
            var variant=StoryPackage.Load(alternativeDir);
            var from=variant.StartReading("as-"+FullBookCompiler.BaselineId);
            var skip=StoryEngine.Available(variant.Book,from).First(a=>a.To!=null && variant.Book.Scenes.Any(s=>s.Id==a.To && s.Chapter==2 && s.ViewpointId==FullBookCompiler.BaselineId));
            Check.That(StoryEngine.Apply(variant.Book,from,skip.Id).PersonalItems.Single(p=>p.SourceId=="other-key").HolderId==people["Ruth"],
                "merely passing an optional exchange preserves custody when only context, not a narrated transfer, was confirmed");
            var refused=await TransferPreparation.EnrichAsync(input,source,new Reviewer(people,true),Path.Combine(scratch.FullName,"other"));
            Check.That(refused.Threads.Single().Connection==null && refused.Scenes.SelectMany(s=>s.Choices).All(c=>c.Label!=choice.Label),
                "ambiguous handoffs leave the main path available without promising a transfer");
            var neutral=input with {Threads=[],Scenes=input.Scenes.Select(s=>s with {Possessions=s.Possessions.Where(p=>p.Id!="other-key").ToList(),
                Choices=[new("Continue","The moment passed.","",null,null,"","")]}).ToList()};
            var solelySource=await TransferPreparation.EnrichAsync(neutral,source,new Reviewer(people),Path.Combine(scratch.FullName,"source-only"));
            string sourceOnlyPath=Path.Combine(scratch.FullName,"source-only-book");
            EditionCompiler.Write(sourceOnlyPath,"workshop","1.0","The workshop","Author",solelySource,source,solelySource.Scenes.Select(s=>s.Viewpoint).Distinct().ToList());
            var readOnly=StoryPackage.Load(sourceOnlyPath);
            var begin=readOnly.StartReading("as-"+FullBookCompiler.BaselineId);
            var firstScene=readOnly.Book.Scenes.Single(s=>s.Id==begin.SceneId);
            Check.That(firstScene.Actions.All(a=>a.Handoff==null) && firstScene.SourceHandoffs.Count==1 &&
                begin.PersonalItems.Single().HolderId==people["Ruth"],"a manuscript transfer needs no equivalent optional action");
            var nextSource=StoryEngine.Apply(readOnly.Book,begin,firstScene.Actions.First(a=>a.To!=null).Id);
            var lastSource=StoryEngine.Apply(readOnly.Book,nextSource,StoryEngine.Available(readOnly.Book,nextSource).First(a=>a.To!=null).Id);
            Check.That(nextSource.PersonalItems.Single().HolderId==people["Ada"] && lastSource.PersonalItems.Single().HolderId==people["Ruth"] &&
                lastSource.PersonalItems.Single().Id==begin.PersonalItems.Single().Id,
                "two source-only transfers preserve the same key across a plain reading");
            var catalog=new BookCatalog(sourceOnlyPath);
            var store=new MemoryStore();
            using var http=new HttpClient(new ProviderStub());
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,store,new TestIdentity("source-reader"),writer,menus);
            var published=catalog.Current("workshop");
            foreach(var (name,expected) in new[]{("Ruth","Ruth"),("Ada","Ada")})
            {
                var marker=firstScene.Interventions.Single(m=>m.ActionId.Contains(people[name],StringComparison.Ordinal));
                var run=await reader.StartAsync("workshop","as-source-narrator");
                run=await reader.InterveneAsync(run.Id,run.Revision,marker.Offset,marker.ActionId);
                var saved=(await store.GetAsync("source-reader",run.Id)).Save.State;
                var preview=PreviewNavigation.Open(published,published.StartReading("as-source-narrator"));
                preview=await PreviewNavigation.AdvanceAsync(published,preview,marker.ActionId,null,()=>null,intervention:marker.Offset);
                var target=begin.PersonalItems.Single().SourceId;
                Check.That(saved.PersonalItems.Single(p=>p.SourceId==target).HolderId==people[expected] &&
                    preview.State.PersonalItems.Single(p=>p.SourceId==target).HolderId==people[expected],
                    $"reader and preview commit only the source events observed before entering {name}'s perspective");
            }
        }
        finally {scratch.Delete(true);}
        Console.WriteLine("Passed generated item transfers, later returns, memories and saved custody.");
    }

    private sealed class Reviewer(Dictionary<string,string> people,bool unclear=false,bool canonical=true):IStoryProvider
    {
        public bool Enabled=>true;
        public int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if(instruction.Contains("NUMA_SOURCE_HANDOFF_REVIEW",StringComparison.Ordinal))
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new{accepted=new[]{0}}));
            if(instruction.Contains("NUMA_SOURCE_HANDOFFS",StringComparison.Ordinal))
            {
                if (!canonical || unclear) return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new{transfers=Array.Empty<object>()}));
                var saturday=data.GetProperty("chapter").GetInt32()==1;
                var existing=data.GetProperty("items").EnumerateArray().FirstOrDefault(i=>i.GetProperty("name").GetString()=="second brass key");
                var transfer=new { paragraph=saturday?"p1":"p2",quote=saturday?"Ada took it from her.":"Ada returned the second brass key to Ruth.",
                    item=existing.ValueKind==JsonValueKind.Undefined ? "new" : existing.GetProperty("id").GetString(),
                    name=existing.ValueKind==JsonValueKind.Undefined ? "second brass key" : null,
                    from=people[saturday?"Ruth":"Ada"],to=people[saturday?"Ada":"Ruth"] };
                // An existing object can be returned by ID alone. Only a new object needs a name.
                var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
                {
                    DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
                };
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new{transfers=new[]{transfer}},options));
            }
            if(instruction.Contains("NUMA_SECTION_OBSERVATION_REVIEW",StringComparison.Ordinal))
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new{sections=new[]{
                    new {chapter=1,observation=false,recall=false,exploration=true},
                    new {chapter=2,observation=true,recall=true,exploration=false}}}));
            object Audit(JsonElement step,string item,bool later)
            {
                if(step.GetProperty("label").GetString() is not ("Confier la deuxième clé" or "Rendre la clé" or "Hand Ada the key" or "Take the key back"))
                    return new {kind="none"};
                if(unclear)return new {kind="unresolved"};
                return new {kind="handoff",item,name="second brass key",from=people[later?"Ada":"Ruth"],to=people[later?"Ruth":"Ada"],quote=later?Later:First,inSource=canonical};
            }
            var items=data.GetProperty("items").EnumerateArray().ToArray();
            var id=items.FirstOrDefault(item=>item.GetProperty("name").GetString()=="second brass key");
            var decisions=data.GetProperty("decisions").EnumerateArray().Select(d=>new
            {
                key=d.GetProperty("key").GetString(),
                first=Audit(d.GetProperty("first"),id.ValueKind==JsonValueKind.Undefined ? "new" : id.GetProperty("id").GetString()!,false),
                later=d.GetProperty("later").ValueKind==JsonValueKind.Null ? null : Audit(d.GetProperty("later"),"first",true)
            });
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new{decisions},JsonSerializerOptions.Web));
        }
    }
}
