using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AtlasChecks
{
    internal static async Task AuditAsync(string[] ids)
    {
        await IndependentAsync();
        await AgentDirectoryChecks.RunAsync();
        var config=new ConfigurationBuilder().Build();
        await using var db=new PostgresReadingStore(NumaLocalConnection.Resolve(config,Environment.CurrentDirectory));
        foreach (var id in ids)
        {
            var path=Program.LatestBookPath(id);
            var (edition,package)=BookCatalog.LoadEditionFolder(path);
            var row=(await db.LoadTitleAsync(id)).Single();
            var bytes=await File.ReadAllBytesAsync(Path.Combine(path,"catalog.json"));
            Check.That(edition.Digest==row.Digest && row.Metadata.SequenceEqual(bytes),
                "The installed edition and PostgreSQL have identical digests and catalogue metadata.");
            var prepared=await GeographyAgent.PrepareAsync(package,Directory.GetParent(path)!.FullName,default);
            var map=prepared.Map??throw new InvalidDataException($"No map for {id}.");
            var target=GeographyAgent.Attach(row.Metadata,package,map);
            var live=row.Metadata.SequenceEqual(target);
            var catalog=new BookCatalog();
            var old=System.Text.Json.Nodes.JsonNode.Parse(row.Metadata)!.AsObject();
            old.Remove("readingMap");
            catalog.Replace([row with { Metadata=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(old) }]);
            var original=catalog.Current(id);
            var store=new MemoryStore();
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var library=new ReaderLibrary(catalog,store,await store.BookOwnerAsync(Owner,id),writer,menus);
            var picker=await library.StartAsync(id);
            var opened=await library.ChoosePersonaAsync(picker.Id,picker.Revision,
                picker.Personas.Single(p=>p.IsManuscript).ActionId,picker.SubmissionId);
            var before=await library.BookmarkAsync(opened.Id,opened.Revision);
            var saved=System.Text.Json.JsonSerializer.Serialize((await store.GetAsync(Owner,before.Id)).Save);
            catalog.Replace([live ? row : row with { Metadata=target }]);
            var current=catalog.Current(id);
            var after=await library.GetAsync(before.Id);
            Check.That(current.Digest==original.Digest && current.SharedStories.Select(s=>s.Fingerprint)
                .SequenceEqual(original.SharedStories.Select(s=>s.Fingerprint)) && after.Geography?.Value?.Here!=null &&
                before.Revision==after.Revision && before.Choices.SequenceEqual(after.Choices) &&
                before.Paragraphs.SequenceEqual(after.Paragraphs) && before.Minute==after.Minute &&
                saved==System.Text.Json.JsonSerializer.Serialize((await store.GetAsync(Owner,before.Id)).Save),
                "Map maintenance preserves solo and shared save compatibility.");
            Console.WriteLine($"{id} {row.Edition} · {(live?"live":"dry run")} · {prepared.Coverage}");
            await OpeningsAsync(catalog,current);
            if (prepared.Coverage.ReturnWalks>0) await WalksAsync(catalog,current);
        }
    }

    private const string Owner="atlas-check";

    internal static async Task OpeningsAsync(BookCatalog catalog,PublishedBook edition)
    {
        var store=new MemoryStore();
        using var provider=new ProviderStub();
        using var http=new HttpClient(provider);
        var (writer,menus)=ProviderStub.Services(http,false);
        var reader=new ReaderLibrary(catalog,store,await store.BookOwnerAsync(Owner,edition.Book.Id),writer,menus);
        var picker=await reader.StartAsync(edition.Book.Id,PovChoices.PickerScenario(edition.Book));
        Check.That(picker.Geography?.Value==null,"The character picker exposes no positions.");
        int openings=0,visible=0,expected=0;
        var unmapped=new List<string>();
        var missing=new List<string>();
        foreach (var role in picker.Personas)
        {
            var start=await reader.StartAsync(edition.Book.Id,PovChoices.PickerScenario(edition.Book));
            var selected=await reader.ChoosePersonaAsync(start.Id,start.Revision,role.ActionId,start.SubmissionId);
            var state=(await store.GetAsync(Owner,selected.Id)).Save.State;
            var site=edition.Geography!.At(state.SceneId);
            if (site!=null) expected++;
            else unmapped.Add(role.Name);
            openings++;
            if (selected.Geography?.Value is { Here:not null } first)
            {
                visible++;
                Check.That(first.Here==site?.PlaceId && first.Places.Any(p=>p.Id==first.Here && p.Visited),
                    $"Incorrect opening for {role.Name}, expected {site?.PlaceId??"unknown"}, saw {first.Here}.");
                Check.That(first.Connections.All(c=>first.Places.Any(p=>p.Id==c.From) && first.Places.Any(p=>p.Id==c.To)),
                    "Route estimates cannot disclose hidden endpoints.");
            }
            else if (site!=null) missing.Add(role.Name);
        }
        Console.WriteLine($"Visible openings {visible}/{openings}, anchored {expected}. Unresolved: {string.Join(", ",unmapped)}. Hidden: {string.Join(", ",missing)}");
        Check.That(visible==expected && missing.Count==0, "Mapped openings must display their own cited location.");
        var narrator=picker.Personas.Single(p=>p.IsManuscript);
        var view=await reader.ChoosePersonaAsync(picker.Id,picker.Revision,narrator.ActionId,picker.SubmissionId);
        int named=0,chapters=0,paths=0;
        var failed=new List<int>();
        while (!view.Ended && chapters<edition.TotalChapters)
        {
            var row=await store.GetAsync(Owner,view.Id);
            var site=edition.Geography!.At(row.Save.State.SceneId);
            var chart=view.Geography?.Value;
            if (site==null || chart==null || chart.Here!=site.PlaceId) failed.Add(view.Chapter);
            else
            {
                named=Math.Max(named,chart.Places.Count);
                paths=Math.Max(paths,chart.Connections.Count);
                Check.That(chart.Journeys.Count==0,"A reference journey cannot advance a manuscript.");
            }
            chapters++;
            var next=view.ContinueReading??throw new InvalidOperationException($"Missing chapter control at {view.Chapter}.");
            view=await reader.ChooseAsync(view.Id,view.Revision,next.Id,view.SubmissionId);
        }
        Console.WriteLine($"Complete route {chapters-failed.Count}/{chapters} positions, up to {named} named places and {paths} reference routes. Hidden: {string.Join(", ",failed)}");
        Check.That(view.Ended && chapters==edition.TotalChapters && failed.Count==0 && provider.Calls==0,
            "The complete route reaches every mapped chapter offline.");
    }

    internal static async Task WalksAsync(BookCatalog catalog,PublishedBook edition)
    {
        using var provider=new ProviderStub();
        using var http=new HttpClient(provider);
        var (writer,menus)=ProviderStub.Services(http,false);
        var store=new MemoryStore();
        var reader=new ReaderLibrary(catalog,store,await store.BookOwnerAsync(Owner,edition.Book.Id),writer,menus);
        var atlas=edition.Geography!;
        var walks=0;
        foreach (var site in atlas.Scenes.Where(s=>s.WalkDestinations.Count!=0))
        {
            var origin=edition.Scene(site.SceneId);
            var plan=ChapterReplay.Plan(edition.Book,origin.Chapter,origin.ViewpointId,edition.StartReading,default,
                targetScene:origin.Id)??throw new InvalidDataException($"No playable route to {origin.Id}.");
            var run=PreviewNavigation.Open(edition,edition.StartReading(plan.ScenarioId));
            foreach (var action in plan.Actions) run=await PreviewNavigation.AdvanceAsync(edition,run,action,null,()=>null);
            await store.WriteAsync(Owner,edition,run,null);
            var view=await reader.GetAsync(run.State.Id);
            var chart=view.Geography?.Value??throw new InvalidOperationException($"No map at {origin.Id}.");
            foreach (var destination in site.WalkDestinations)
            {
                var trip=chart.Journeys.SingleOrDefault(j=>j.PlaceId==destination) ??
                    throw new InvalidOperationException($"Missing reviewed walk at {origin.Id} to {destination}.");
                var outward=await reader.ChooseAsync(view.Id,view.Revision,trip.ActionId,view.SubmissionId);
                var retry=await reader.ChooseAsync(view.Id,view.Revision,trip.ActionId,view.SubmissionId);
                var reloaded=await reader.GetAsync(outward.Id);
                var arrival=reloaded.Geography!.Value!;
                Check.That(reloaded.Minute==view.Minute+trip.Minutes && retry.Revision==reloaded.Revision &&
                    arrival.Here==destination && outward.Chapter==origin.Chapter &&
                    outward.ViewpointId==view.ViewpointId && trip.Metres>0,
                    "An approved walk charges the travel time once and survives reload.");
                await Check.ThrowsAsync<InvalidOperationException>(()=>reader.ChooseAsync(reloaded.Id,reloaded.Revision,
                    trip.ActionId,reloaded.SubmissionId),"a stale walk cannot repeat from the destination");
                var back=arrival.Journeys.Single(j=>j.PlaceId==site.PlaceId);
                var home=await reader.ChooseAsync(reloaded.Id,reloaded.Revision,back.ActionId,reloaded.SubmissionId);
                var fork=await reader.ForkAsync(home.Id,view.History.Count-1);
                Check.That(home.Geography?.Value!=null && fork.Geography?.Value!=null,
                    $"A return or a fork lost its anchor at {site.SceneId}. Home={home.Geography?.Value?.Here}, fork={fork.Geography?.Value?.Here}.");
                Check.That(home.Minute==view.Minute+2*trip.Minutes && home.Location==view.Location &&
                    home.Geography!.Value!.Here==site.PlaceId && home.Geography.Value.Places.Single(p=>p.Id==destination).Visited &&
                    fork.Minute==view.Minute && fork.Geography!.Value!.Places.Single(p=>p.Id==destination).Visited==
                        chart.Places.Single(p=>p.Id==destination).Visited, "A fork restores the original time and visited markers.");
                Console.WriteLine($"Chapter {origin.Chapter} · {origin.ViewpointName} · {site.PlaceId} to {destination} · {trip.Metres} m / {trip.Minutes} min and back.");
                walks++;
            }
        }
        Check.That(walks>0 && provider.Calls==0,"Reviewed walks are playable offline.");
    }

    internal static async Task IndependentAsync()
    {
        var island=new MapPoint(48,2);
        Check.That(GeographicTravel.Offset(island,0,0)==island &&
            GeographicTravel.Offset(island,1000,90) is { Latitude:48, Longitude:>2.013 and <2.014 },
            "Co-located rooms share a pin and a cited kilometre east uses the local latitude.");
        Check.Throws<InvalidDataException>(()=>GeographicTravel.Offset(island,1000,361),"invalid geographic bearing");
        static Scene At(string id,string text,string to,string action) => new()
        {
            Id=id,Title="Island",Location="The island",Chapter=1,Passage=text,
            Actions=[new() { Id="move-"+id,Label=action,To=to,Passage="The morning passes.",Minutes=7 }]
        };
        var fixture=new BookEdition
        {
            Id="tides",Edition="1.0",Title="The tide",Author="Writer",Cover="cover.png",StartScene="quay",
            Description="Harbour and hillside.",
            Scenes=[
                At("quay","The harbour rope bell rings in the fog.","ridge","Walk to Summit"),
                At("ridge","The summit pine mountain snow glitters.","jetty","Return"),
                At("jetty","The harbour rope bell sounds during the watch.","pass","Cross the square"),
                At("pass","The summit pine mountain snow softens.","new-site","Rest"),
                At("new-site","The harbour rope bell swings in the wind.","finish","Go inside"),
                new() { Id="finish", Title="Home", Chapter=1, Location="Interior", Passage="The end.", Ending=true }
            ]
        };
        var package=StoryPackage.Load(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(fixture,
            System.Text.Json.JsonSerializerOptions.Web),"""{"entries":[]}"""u8.ToArray());
        var root=Directory.CreateTempSubdirectory("numa-map-");
        try
        {
            var folder=root.CreateSubdirectory("WorldDetails");
            var path=Path.Combine(folder.FullName,"reading-map.json");
            var places=new[] {
                new {id="bay",name="Harbour",kind="waterfront",point=new MapPoint(48,2),precision="fictional",
                    hierarchy=new[]{"Island","West shore"},source="private editorial note"},
                new {id="peak",name="Summit",kind="vista",point=new MapPoint(48.005,2),precision="approximate",
                    hierarchy=new[]{"Island","Hills"},source="A measured approximation"}
            };
            async Task<GeographyAgent.Result> Prepare(string bay,string peak,string? overrideQuote=null)
            {
                var anchors=fixture.Scenes.Take(4).Select((s,i)=>new {
                    sceneId=s.Id,chapter=s.Chapter,placeId=i%2==0?bay:peak,
                    quote=i==0 && overrideQuote!=null ? overrideQuote : s.Passage,
                    knownPlaces=i==0 ? new[]{peak} : Array.Empty<string>() });
                var document=new {version=1,credit="Synthetic locations",places,anchors};
                await File.WriteAllBytesAsync(path,System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(document,
                    System.Text.Json.JsonSerializerOptions.Web));
                return await GeographyAgent.PrepareAsync(package,root.FullName,default);
            }
            var result=await Prepare("bay","peak");
            var map=result.Map!;
            Check.That(map.Connections.Single() is { Mode:"walk",Minutes:7,Metres:>550 and <560 } &&
                map.Destination("quay","move-quay")=="peak" && map.Journeys.Count==1 &&
                map.At("new-site")==null && result.Suggestions.Single() is {SceneId:"new-site",PlaceId:"bay"},
                "Only a timed named trip is bound. A learned match stays private.");
            var corrected=await Prepare("peak","bay");
            Check.That(corrected.Suggestions.Single().PlaceId=="peak" && corrected.Map!.Journeys.Count==0,
                "The learner refits corrected place labels without making a suggestion playable.");
            var published=GeographyAgent.Attach("""{"unknownField":73}"""u8.ToArray(),package,map);
            var json=System.Text.Encoding.UTF8.GetString(published);
            Check.That(!json.Contains("private editorial note") && !json.Contains("harbour rope bell") &&
                json.Contains("unknownField") && CatalogMetadata.Parse(published).ReadingMap!.Places.Count==2,
                "Publishing retains other metadata while withholding quotes and private notes.");
            await Check.ThrowsAsync<InvalidDataException>(()=>Prepare("bay","peak","An unsupported transport claim."),
                "a changed citation must fail closed");
            Check.Throws<BookValidationException>(()=>GeographyCoverage.RequireRetention(map,corrected.Map),
                "a disappearing route cannot pass publication");
            var stale=new StoryGeography {Version=3,Credit=map.Credit,Places=map.Places,
                Scenes=[map.Scenes[0] with { PassageSha256=new string('0',64) }]};
            Check.Throws<BookValidationException>(()=>stale.Validate(package.Book),"stale source hash");
            Console.WriteLine("Passed independent geographic learning, corrections, evidence, coverage, travel and publication.");
        }
        finally {root.Delete(true);}
    }
}
