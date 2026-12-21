using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class WorldPreparationChecks
{
    internal static async Task RunAsync()
    {
        const string first = "At West Lock, Aline held a notebook against her apron pocket. A loose yellow spool stood on the bench.";
        const string later = "Aline returned to West Lock in the same apron. The yellow spool still stood on the bench. She called it her mending bobbin. A separate blue spool stood beside it.";
        var source = new ImportedBook("workroom.pdf",new string('f',64),2,[
            new(1,"At the lock",[new("opening",1,1,first)]), new(2,"Return",[new("return",2,2,later)])],[]);
        var baseline = FullBookCompiler.CreateDraft(source,new("The lock","Writer","1904",["Aline"]));
        var person = baseline.Cast.Single(c => c.Name=="Aline");
        var draft = baseline with { IncludesCompleteSource=false, Scenes=baseline.Scenes.Where(s=>s.Viewpoint==person.Id).ToList() };
        var temp = Directory.CreateTempSubdirectory("numa-world-prep-");
        try
        {
            var provider = new Planner();
            var cache = Path.Combine(temp.FullName,"cache");
            var prepared = await WorldPreparation.EnrichAsync(draft,source,provider,cache);
            Check.That(prepared.Scenes.All(s=>s.WorldPrepared) && prepared.Scenes.Select(s=>s.PlaceId).Distinct().Count()==1 &&
                prepared.Scenes[0].PlaceId is not null, "a reviewed, recurring site has one persistent place identity");
            Check.That(prepared.Scenes[0].Possessions.Single().Name=="notebook",
                "prior to continuity planning, ordinary manuscript possessions have stable identities");
            await WorldPreparation.EnrichAsync(draft,source,provider,cache);
            Check.That(provider.Calls==4,"accepted proposals and reviews resume from source-keyed checkpoints");
            var deferred = new Planner();
            var compactPath = Path.Combine(temp.FullName,"compact");
            var compact = await WorldPreparation.EnrichAsync(draft,source,deferred,compactPath,deferStudyDetails:true);
            await WorldPreparation.EnrichAsync(draft,source,deferred,compactPath,deferStudyDetails:true);
            Check.That(deferred.Calls==4 && compact.Scenes.All(s=>s.WorldPrepared) &&
                compact.Scenes[0].Details.Count<prepared.Scenes[0].Details.Count &&
                compact.Scenes[0].Possessions.Single().Name=="notebook" &&
                compact.Scenes[0].Details.Any(d=>d.PlacedItemId!=null),
                "deferred investigations leave custody and placement intact and reuse approved checkpoints");
            await CheckInferredStorageAsync(temp.FullName,source,prepared,person.Id);
            var directory=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"the-lock","1.0","The lock","Writer",prepared,source,[person.Id]);
            var package=StoryPackage.Load(directory);
            var reading=package.StartReading("as-"+person.Id);
            Check.That(reading.PersonalItems.Single().Name=="notebook" && IncidentalActions.SurfaceObjects(
                package.Book.Scenes.Single(s=>s.Id==reading.SceneId),reading).Contains(("loose yellow spool","bench")) && package.Guide.Entries.Any(e=>e.Name=="wood shaving" &&
                e.Kind=="prop" && e.Source.StartsWith("Invented enrichment")),"compiled world metadata retains provenance and initial ownership");
            var edition=package.Book;
            (StoryAction Action,Reading State) Pick(Reading state,string request)=>
                IncidentalActions.PickUp(edition,state,IncidentalActions.ParsePickup(request)!);
            reading=Pick(reading,"put the yellow spool in my pocket").State;
            Check.That(reading.PersonalItems.Single(i=>i.Name=="loose yellow spool").Container=="apron pocket",
                "an imported prop can be stored in a supported garment");
            var carryOn=StoryEngine.Apply(edition,reading,StoryEngine.Available(edition,reading).First(a=>a.To!=null).Id);
            var revisited=edition.Scenes.Single(s=>s.Id==carryOn.SceneId);
            Check.That(!IncidentalActions.CanRetrieve(revisited,carryOn,new("mending bobbin",null,"bench")) &&
                IncidentalActions.SurfaceObjects(revisited,carryOn).SequenceEqual([("blue spool","bench")]),
                "a later synonym does not restore a moved source object to its original surface");
            carryOn=Pick(carryOn,"pick up the blue spool").State;
            carryOn=IncidentalActions.TryPlace(edition,revisited,carryOn,"leave the mending bobbin on the bench")!.Value.State;
            Check.That(carryOn.PersonalItems.Single(i=>i.Name=="loose yellow spool").Placement?.Surface=="bench" &&
                carryOn.PersonalItems.Single(i=>i.Name=="blue spool").HolderId==person.Id,
                "the local alias identifies the right object when the reader carries two spools");
            reading=IncidentalActions.TryPlace(edition,edition.Scenes.Single(s=>s.Id==reading.SceneId),reading,
                "leave the yellow spool on the bench")!.Value.State;
            var advance=StoryEngine.Available(edition,reading).First(a=>a.To!=null);
            reading=StoryEngine.Apply(edition,reading,advance.Id);
            reading=JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(reading))!;
            var found=Pick(reading,"retrieve the mending bobbin from the bench").State;
            Check.That(found.PersonalItems.Count(i=>i.Name=="loose yellow spool")==1 && found.PersonalItems.Single(i=>i.Name=="loose yellow spool").HolderId==person.Id,
                "after returning to the lock and resuming, the same object can be retrieved");
            var legacy = prepared with { Scenes = prepared.Scenes.Select(s => s with
            {
                Details = s.Details.Select(d => d.Name=="mending bobbin" ? d with
                    { Name="yellow spool", PlacedItemId=null, Evidence=[new("return","The yellow spool still stood on the bench.")] }
                    : d with { PlacedItemId=null }).ToList()
            }).ToList() };
            var legacyDir=Path.Combine(temp.FullName,"older-draft");
            EditionCompiler.Write(legacyDir,"old-lock","1.0","The lock","Writer",legacy,source,[person.Id]);
            var placements=StoryPackage.Load(legacyDir).Book.Scenes.SelectMany(s=>s.InitialPlacements).ToArray();
            Check.That(placements.Single(p=>p.Name=="loose yellow spool").Id == placements.Single(p=>p.Name=="yellow spool").Id &&
                placements.Single(p=>p.Name=="blue spool").Id != placements.Single(p=>p.Name=="yellow spool").Id,
                "existing drafts resolve uniquely cited continuing props and retain the separate item");
            await Check.ThrowsAsync<InvalidDataException>(()=>WorldPreparation.EnrichAsync(draft,source,new Planner(reject:true),
                Path.Combine(temp.FullName,"reject")), "unaccepted world preparation is explicitly incomplete");
        }
        finally { temp.Delete(true); }
    }

    private static async Task CheckInferredStorageAsync(string root,ImportedBook source,StudioDraft draft,string person)
    {
        var first=draft.Scenes[0] with {Containers=[]};
        draft=draft with { Scenes=[first,..draft.Scenes.Skip(1)] };
        var path=Path.Combine(root,"inferred-storage");
        EditionCompiler.Write(path,"the-lock","1.1","The lock","Writer",draft,source,[person]);
        var catalog=new BookCatalog(path);
        var book=catalog.Current("the-lock");
        var store=new MemoryStore();
        using var stub=new ProviderStub();
        using var http=new HttpClient(stub);
        var (writer,menus)=ProviderStub.Services(http,true);
        const string owner="lock-reader";
        ReaderLibrary Reader()=>new(catalog,store,new TestIdentity(owner),writer,menus);
        var reader=Reader();
        var run=await reader.StartAsync("the-lock","as-"+person);
        var state=book.StartReading("as-"+person);
        var scene=book.Scene(state.SceneId);
        var pocket=IncidentalActions.ParsePickup("put the yellow spool in my pocket")!;
        int checks=0;
        stub.Reply=(prompt,input)=>
        {
            if(!input.TryGetProperty("requestedStorage",out var storage))return "{}";
            checks++;
            Check.That(prompt.Contains("personal storage",StringComparison.Ordinal) && storage.GetString()=="pocket" &&
                input.GetProperty("viewpointName").GetString()=="Aline","ask about the actual character, item and requested storage");
            return input.GetProperty("item").GetString()=="yellow spool"
                ? """{"plausible":true,"storageEvidence":"apron pocket"}""" : """{"plausible":false}""";
        };
        Check.That(!IncidentalActions.CanAttempt(book.Book,scene,state,pocket) &&
            IncidentalActions.CanAttempt(book.Book,scene,state,pocket,inferPersonalStorage:true),
            "a newly prepared scene can seek confirmation for an unlisted personal pocket");
        run=await reader.CustomAsync(run.Id,run.Revision,"put the yellow spool in my pocket");
        var restored=(await store.GetAsync(owner,run.Id)).Save.State;
        Check.That(checks==1 && (await Reader().GetAsync(run.Id)).Revision==run.Revision &&
            restored.PersonalItems.Single(i=>i.Name=="loose yellow spool") is {HolderId:var holder,Container:"pocket",SourceId:not null} && holder==person &&
            !IncidentalActions.SurfaceObjects(scene,restored).Any(p=>p.Name=="loose yellow spool"),
            "a single model check can stow a grounded item while preserving its identity, location and resumed reading");
        await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(run.Id,run.Revision,"put the grandfather clock in my pocket"),
            "a physically impossible object or unsuitable outfit cannot be approved by default");
        stub.Reply=(_,_)=>"""{"plausible":true,"storageEvidence":"a newly discovered cloak"}""";
        await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(run.Id,run.Revision,"put the wood shaving in my pocket"),
            "fabricated grounding for personal storage cannot commit a turn");
        var legacy=new Scene { Id=scene.Id, ViewpointId=person,AllowIncidentalItems=true };
        var narrator=new Scene { Id=scene.Id, ViewpointId="source-narrator",AllowIncidentalItems=true,AllowInferredPersonalStorage=true };
        var ambiguous=new Scene { Id=scene.Id, ViewpointId=person,AllowIncidentalItems=true,AllowInferredPersonalStorage=true,Containers=["left pocket","right pocket"] };
        Check.That(new[]{legacy,narrator,ambiguous}.All(s=>!IncidentalActions.CanAttempt(book.Book,s,state,pocket,true)) &&
            !IncidentalActions.CanAttempt(book.Book,scene,state,pocket with {Container="vault"},true),
            "legacy editions, narrator routes, ambiguous pockets and remote storage keep their existing limits");
    }

    private sealed class Planner(bool reject=false) : IStoryProvider
    {
        public int Calls { get; private set; }
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            if(instruction.Contains("NUMA_WORLD_REVIEW",StringComparison.Ordinal))
                return Reply(new {accepted=!reject,reason=reject?"Unsupported place.":""});
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if(data.TryGetProperty("input",out var prior))data=prior;
            var s=data.GetProperty("scenes")[0];
            var source=s.GetProperty("source")[0];
            var id=source.GetProperty("id").GetString();
            var quote=source.GetProperty("spans")[0].GetProperty("ref").GetString();
            var previous=data.GetProperty("identities").EnumerateArray().FirstOrDefault(i=>i.GetProperty("kind").GetString()=="place");
            var identity=previous.ValueKind==JsonValueKind.Undefined ? "new-west-lock" : previous.GetProperty("id").GetString();
            object Element(string kind,string name,string basis,string? key=null,string? surface=null) =>
                new {kind,name,basis,identity=key,description=name+" in the lamplight.",paragraph=id,quote,surface};
            var elements = new List<object>{ Element("place","West Lock","source",identity),
                Element("surface","bench","source"),Element("container","apron pocket","source") };
            if(s.GetProperty("chapter").GetInt32()==1)
            {
                elements.Add(Element("prop","loose yellow spool","source","new-spool","bench"));
                if (!instruction.Contains("NUMA_STUDY_ON_DEMAND",StringComparison.Ordinal))
                    elements.Add(Element("prop","wood shaving","invented"));
            }
            else
            {
                var previousProp=data.GetProperty("identities").EnumerateArray().Single(i=>i.GetProperty("kind").GetString()=="prop");
                elements.Add(Element("prop","mending bobbin","source",previousProp.GetProperty("id").GetString(),"bench"));
                elements.Add(Element("prop","blue spool","source","new-blue-spool","bench"));
            }
            return Reply(new {scenes=new[]{new {scene=s.GetProperty("scene").GetInt32(), elements}}});
        }
        private static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value));
    }
}
