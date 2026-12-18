using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class WorldRuleChecks
{
    private const string Echo = "Two taps bounce back from the arch.";
    private const string Smell = "Salt and warm tar rise from the planks.";
    private const string Damp = "The ink runs on the damp sheet.";
    private const string Rain = "Thunder starts rolling and it begins to rain";

    private static SceneWorld Rules() => new()
    {
        Senses = ["sight","hearing","echo"],
        Perceptions = [new("echo",Echo) { BlockedBy=["storm"] },new("smell",Smell)],
        WitnessSenses = new Dictionary<string,IReadOnlyList<string>> { ["liv"]=["smell"], ["rei"]=["hearing"], ["kit"]=["sight"] },
        OutOfReach = ["bell"],
        Exposures = [new("letter","rain","wet",Damp)],
        Routes = [new("cross",7) { RequiresFact="open", BlockedBy=["storm"], Distance="half a cable" }],
        Requirements = [new("read") { Sense="sight",ItemId="letter",BlockedCondition="wet" },
            new("dry") { RestoreItemId="letter" }, new("track") { Sense="smell" },
            new("scan") { Sense="echo", BlockedBy=["storm"] }]
    };

    private static BookEdition Build(SceneWorld? rules=null,int version=8)
    {
        static ScenePerson Witness(string id,string name) =>
            new() { Id=id, Name=name, CanConverse=true, ObservesActions=true, HearsSpeech=true };
        return new()
        {
            Id="estuary", Edition="1.0", FormatVersion=version, Title="Estuary", Author="Writer",
            Description="Crossing at low tide", StartScene="yard", Cover="cover.png",
            NarrativeStyle=new() { Perspective="Third person", Tense="Present", Tone="Quiet" }, IncidentalPolicy=new(),
            Facts=[new() { Id="open", Kind="event", Label="The gate is open.", ReaderVisible=true }],
            Scenes=[
                new() {
                    Id="yard", Title="The quay", Location="Wharf", PlaceId="quay", ViewpointName="Ada",
                    Passage="The tide turns.", Image="quay.png", World=rules ?? Rules(),
                    AllowIncidentalItems=true, Surfaces=["rail","arch"],
                    InitialPlacements=[new("letter","letter","rail"),new("bell","bell","arch")],
                    ItemUses=[new("bell","Ring the bell","A note sounds.",false)],
                    People=[Witness("liv","Liv"),Witness("rei","Rei"),Witness("kit","Kit")],
                    Actions=[
                        new() { Id="open-gate", Label="Unhook the gate", Passage="The gate opens.", Add=["open"],
                            WitnessSummary="opened the gate" },
                        new() { Id="cross", Label="Cross the bridge", Passage="The far bank draws near.", Minutes=1,To="bank" },
                        new() { Id="read", Label="Read the letter", Passage="The ink is legible." },
                        new() { Id="dry", Label="Dry the letter", Passage="The sheet dries." },
                        new() { Id="scan", Label="Sense the arch", Passage=Echo },
                        new() { Id="track", Label="Track the smell", Passage=Smell },
                        new() { Id="follow", Label="Follow Liv", Passage="A change of viewpoint.", To="liv" }
                    ]
                },
                new() {
                    Id="liv", Title="The quay", Location="Wharf", PlaceId="quay", ViewpointId="liv", ViewpointName="Liv",
                    Passage="The air changes.", World=new() { Senses=["smell"], Perceptions=[new("echo",Echo),new("smell",Smell)] },
                    InitialPlacements=[new("letter","letter","rail")], Surfaces=["rail"],
                    Actions=[new() { Id="back", Label="Return", Passage="The tide turns.",To="yard" }]
                },
                new() { Id="bank", Title="East bank", Location="East bank", PlaceId="bank", Passage="The crossing is over.", Ending=true }
            ]
        };
    }

    internal static async Task RunAsync(IReadingStore? database=null)
    {
        if (database == null) CheckRules();
        var root = Directory.CreateTempSubdirectory("numa-world-rules-");
        var store = database ?? new MemoryStore();
        var owner = "world-rules-" + Guid.NewGuid().ToString("N");
        var created = new List<Guid>();
        try
        {
            var book = Build();
            var assets = Directory.CreateDirectory(Path.Combine(root.FullName,"assets"));
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,book.Cover));
            File.Copy(Path.Combine(assets.FullName,book.Cover),Path.Combine(assets.FullName,"quay.png"));
            await File.WriteAllBytesAsync(Path.Combine(root.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName,"world.json"),"""{"entries":[]}""");
            var catalog = new BookCatalog(root.FullName);
            var published = catalog.Current(book.Id);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menu) = ProviderStub.Services(http,false);
            ReaderLibrary Reader() => new(catalog,store,new TestIdentity(owner),writer,menu);
            var start = await Reader().StartAsync(book.Id);
            created.Add(start.Id);
            Check.That(start.Paragraphs.Contains(Echo) && !start.KnownFacts.Contains(Smell),
                "only an available perception reaches the opening and inventory");
            await Check.ThrowsAsync<InvalidOperationException>(()=>Reader().CustomAsync(start.Id,0,"Cross the bridge"),
                "a named route cannot bypass the barrier");
            var unhook = await Reader().CustomAsync(start.Id,0,"Unhook the gate");
            Check.That(start.KnownFacts.All(f=>!f.Contains("half a cable")) &&
                unhook.KnownFacts.Contains("Cross the bridge · half a cable · 7 min"),
                "the route retains the source measure and becomes known only when eligible");
            var rain = await Reader().ChangeEnvironmentAsync(start.Id,unhook.Revision,Rain);
            Check.That(rain.Paragraphs.Contains(Damp) && !rain.KnownFacts.Contains(Echo) &&
                !rain.KnownFacts.Any(f=>f.Contains("half a cable")) &&
                !rain.Choices.Any(c=>c.Id is "read" or "cross" or "scan"),"weather alters actual actions and what can be detected");
            var clear = await Reader().ChangeEnvironmentAsync(start.Id,rain.Revision,"clear");
            Check.That(clear.KnownFacts.Contains(Damp) && clear.KnownFacts.Contains(Echo),"clearing the weather restores perception, not the item");
            await Check.ThrowsAsync<InvalidOperationException>(()=>Reader().CustomAsync(start.Id,clear.Revision,"Read the letter"),
                "a wet object remains gated after reset");
            var repaired = await Reader().CustomAsync(start.Id,clear.Revision,"Dry the letter");
            var dry = await Reader().GetAsync(start.Id);
            Check.That(!dry.KnownFacts.Contains(Damp) && dry.Revision == repaired.Revision,"restoration survives reload");
            Check.That(start.ImageUrl?.EndsWith("/quay.png",StringComparison.Ordinal) == true &&
                rain.ImageUrl is null && clear.ImageUrl is null && dry.ImageUrl == start.ImageUrl,
                "the scene plate stays hidden after the weather clears until the visible object is restored");
            var fork = await Reader().ForkAsync(start.Id,clear.Revision);
            created.Add(fork.Id);
            Check.That(fork.ImageUrl is null && fork.KnownFacts.Contains(Damp) && (await Reader().GetAsync(start.Id)).KnownFacts.All(f=>f!=Damp),
                "forking before restoration keeps only the fork's own item condition");
            var carried = await Reader().CustomAsync(fork.Id,fork.Revision,"Pick up the letter");
            Check.That(carried.Inventory.Contains("letter (wet)"),"condition follows the object into custody");
            var travel = await Reader().CustomAsync(start.Id,dry.Revision,"Cross the bridge");
            Check.That(travel.Minute == dry.Minute+7 && travel.Ended,"travel charges the route duration exactly once");

            var preview = PreviewNavigation.Open(published,published.StartReading(null));
            var changed = await PreviewNavigation.AdvanceAsync(published,preview,null,Rain,()=>null,environment:true);
            var other = await PreviewNavigation.AdvanceAsync(published,changed,null,"Follow Liv",()=>null);
            var scene = published.Scene(other.State.SceneId);
            Check.That(other.Moments[^1].Text.Contains(Smell) && !other.Moments[^1].Text.Contains(Echo) &&
                !other.Moments[^1].Text.Contains(Damp) && !IncidentalActions.VisiblePlacements(scene,other.State).Any() &&
                SoundFrame.FromReading(published,other).AtRest &&
                !published.ContextFor(scene,other.State).Any(c=>c.Contains(Echo) || c.Contains(Damp)),
                "switching perspective keeps the physical change but filters sounds, condition and cue disclosure");
            var perceived = await PreviewNavigation.AdvanceAsync(published,other,null,"I sniff",()=>null);
            Check.That(perceived.Moments[^1].Text.Contains(Smell) && provider.Calls==0,
                "direct sensory prompts work offline through Studio");
            Console.WriteLine($"Passed sensory access, spatial gates and persistent environmental effects using {store.GetType().Name}.");
        }
        finally
        {
            foreach (var id in created) await store.DeleteAsync(owner,id);
            root.Delete(true);
        }
    }

    private static void CheckRules()
    {
        var book = Build();
        var initial = StoryEngine.Start(book);
        var scene = book.Scenes[0];
        var allowed = StoryEngine.Available(book,initial);
        Check.That(allowed.Any(a=>a.Id=="scan") && allowed.All(a=>a.Id is not ("track" or "cross" or "dry") &&
            a.Label!="Ring the bell") && !IncidentalActions.CanRetrieve(scene,initial,new("bell",null)) &&
            !IncidentalActions.CanAttempt(book,scene,initial,new("bell",null)),
            "visible, usable and physically reachable are independent");
        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,initial,"track"),"a supplied action ID cannot bypass missing perception");
        Check.That(!PassageSafety.Allows(book,scene,initial,Smell),"a hidden sensory cue cannot be invented by generated prose");
        var opened = StoryEngine.Apply(book,initial,"open-gate");
        Check.That(opened.CharacterMemories.Any(m=>m.CharacterId=="kit" && m.Kind=="witnessed-action") &&
            !opened.CharacterMemories.Any(m=>m.CharacterId=="rei" || m.CharacterId=="liv"),
            "an observed change is recorded only within a sightline");
        var timed = Build();
        timed.EventRules.Add(new("relock",new("yard","open-gate"),"kit","yard","Secure the gate.")
            { Delay=4,Remove=["open"] });
        var leave = StoryEngine.Apply(timed,StoryEngine.Start(timed),"open-gate");
        var across = StoryEngine.Apply(timed,leave,"cross");
        Check.That(across.Events.Single() is { Outcome:EventOutcome.Applied,ResolvedMinute:4 } &&
            across.Minute==7 && !across.Facts.Contains("open"),"travel resolves events due during the crossing");
        var spoken = CharacterDialogue.Speak(book,opened,"rei","Wait here.",null);
        Check.That(!spoken.State.CharacterMemories.Any(m=>m.Kind=="overheard-speech") &&
            !CharacterDialogue.Partners(scene).Any(p=>p.Id=="kit"),
            "presence alone never confers hearing");
        var rescued = IncidentalActions.PickUp(book,initial,new("letter",null)).State;
        var rain = new EnvironmentCondition("Storm","Rain falls.","It rains.","rain","thunder",rescued.Revision+1) { Kind="storm" };
        var sheltered = StoryEnvironment.Change(book,rescued,rain).State;
        Check.That(sheltered.ItemConditions == null,"an object removed before a storm avoids exposure");
        Check.Throws<InvalidOperationException>(()=>SceneObservation.TryObserve(book,new(),sheltered,"use echo"),
            "a blocked sensory action cannot bypass the current conditions through a typed request");
        var replaced = IncidentalActions.TryPlace(book,scene,sheltered,"put the letter on the rail")!.Value.State;
        Check.That(WorldRules.ItemCondition(replaced,"letter")=="wet" &&
            WorldRules.ConditionsAt(replaced,sheltered.Revision)==null &&
            StoryEngine.ResolveCustom(book,replaced,"Dry the letter")==null,
            "returning the object to its exposed place in the storm applies the condition exactly then");
        var placedElsewhere = IncidentalActions.TryPlace(book,scene,sheltered,"put the letter on the arch")!.Value.State;
        Check.That(placedElsewhere.ItemConditions==null,
            "a different placement never inherits the original surface's exposure");
        Check.Throws<BookValidationException>(()=>Build(version:7).Validate(),"old formats cannot silently use new rules");
        Check.Throws<BookValidationException>(()=>Build(Rules() with { Routes=[new("cross",0)] }).Validate(),"invalid travel time");
        Check.Throws<BookValidationException>(()=>Build(Rules() with { Routes=[new("cross",3) { Distance=" " }] }).Validate(),"empty route distance");
        Check.Throws<BookValidationException>(()=>Build(Rules() with { Routes=[new("follow",7)] }).Validate(),"changing viewpoint is not travelling");
        Check.Throws<BookValidationException>(()=>Build(Rules() with { OutOfReach=["absent"] }).Validate(),"unbound reach restriction");
        Check.Throws<BookValidationException>(()=>Build(Rules() with { Requirements=[new("read") { RestoreItemId="bell" }] }).Validate(),
            "a restoration must correspond to an actual exposure");
        Check.Throws<BookValidationException>(()=>Build(Rules() with { Perceptions=[new("sight","A gate.") { BlockedBy=["invented"] }] }).Validate(),
            "undefined environmental triggers cannot activate or conceal observations");
    }
}
