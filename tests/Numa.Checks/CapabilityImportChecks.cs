using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CapabilityImportChecks
{
    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-capability-");
        try
        {
            Offline(temp.FullName);
            await ReviewedAsync(temp.FullName);
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed viewpoint discovery, grounded capabilities, stable uses and source review.");
    }

    private static void Offline(string root)
    {
        var source = new ImportedBook("Sky.pdf","sky",1,[new(1,"The quay",[
            new("p1",1,1,"Lio waited by the mast."),
            new("p2",1,1,"Aru, a cloud skimmer, could eat the last pear from the mat."),
            new("p3",1,1,"The quiet glider sniffed the air."),
            new("p4",1,1,"Bram could not carry anything."),
            new("p5",1,1,"Kera could eat the pie from the ledge if the bars were lifted.")
        ])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("Sky","Writer","",["Lio"]));
        var lead = draft.Cast.Single(c => c.Name=="Lio");
        var actor = draft.Cast.Single(c => c.Name=="Aru");
        var observer = draft.Cast.Single(c => c.Name=="The quiet glider");
        var constrained = draft.Cast.Single(c => c.Name=="Bram");
        Check.That(draft.Scenes.Any(s => s.Viewpoint == observer.Id) &&
            draft.Scenes.Single(s => s.Viewpoint == constrained.Id).Capabilities?.Profile.CanCarry == false &&
            draft.Scenes.Where(s => s.Viewpoint != actor.Id).All(s => s.ItemUses is null),
            "strong non-dialogue actions and explicit limits create roles, conditional use remains unavailable");
        var directory = Path.Combine(root,"sky");
        EditionCompiler.Write(directory,"sky","1.0","Sky","Writer",draft,source,[lead.Id]);
        var package = StoryPackage.Load(directory);
        var book = package.Book;
        var state = package.StartReading("as-source-narrator");
        var scene = book.Scenes.Single(s => s.Id == state.SceneId);
        var route = book.Scenes.Single(s => s.ViewpointId == actor.Id && !s.Ending);
        var enter = scene.Actions.Single(a => a.To == route.Id);
        var active = StoryEngine.Apply(book,state,enter.Id);
        var use = StoryEngine.ResolveCustom(book,active,"I eat the last pear");
        Check.That(book.FormatVersion == 7 && scene.Passage == string.Join("\n\n", source.Chapters[0].Paragraphs.Select(p => p.Text)) &&
            route.ItemUses is [{ConsumedOnUse:true}] && use != null && route.Capabilities?.Abilities.Contains("eat")==true,
            "a newly discovered viewpoint can be followed from the original route and can act on its immediate surroundings");
        var result = StoryEngine.Apply(book,active,use!);
        Check.That(result.PersonalItems.Single().Consumed && StoryEngine.ResolveCustom(book,result,"I eat the last pear") is null &&
            SceneContinuity.Passage(route,result) != route.Passage, "the same item cannot be used up twice or reappear in the opening");
    }

    private const string Focus = "Vale sensed the ripe seed on the slab. Its beak reached the edge.";
    private const string Later = "A harness arrived at dusk.";
    private static async Task ReviewedAsync(string root)
    {
        const string first = "Vale was a cloud skimmer.";
        const string ancestry = "Vale's ancestry was Arven.";
        const string past = "Vale could balance on the mast.";
        const string future = "Vale became a moonfly.";
        var source = new ImportedBook("Survey.pdf","survey",3,[
            new(1,"The mast",[new("prior",1,1,first+" "+ancestry+" "+past)]),
            new(2,"The ledge",[new("opening",2,2,Focus+" "+Later)]),
            new(3,"Afterwards",[new("later",3,3,future)])],[]);
        var evidence = new StudioEvidence("opening",Focus);
        var encounter = new AdaptedScene(2,2,"vale","The ledge","Lookout",Focus,["lin"],[],[evidence],[],
            [new("Wait","The air cooled.","",null,null,"","")]);
        var previous = new AdaptedScene(1,1,"vale","The mast","Mast",past,[],[],[new("prior",past)],[],
            [new("Continue","Vale moved on.","",null,null,"","")])
        {
            WorldPrepared = true, Capabilities = new(new(){Abilities=["balance on the mast"]},"source",new("prior",past))
        };
        var actor = new CastProfile("vale","Vale",[],"A watcher.","","Private plan.",[new("prior",first)])
        {
            CharacterDetails = [new("Species","cloud skimmer",new("prior",first)), new("Ancestry","Arven",new("prior",ancestry)),
                new("Body form","moonfly",new("later",future))]
        };
        var draft = new StudioDraft(new("A summer","Lookout",["Stay at the ledge."],[],[evidence]),
            [actor,new("lin","Lin",[],"A visitor.","","",[evidence])],[previous,encounter]);
        var provider = new Planner();
        var cache = Path.Combine(root,"cache");
        var result = await WorldPreparation.EnrichAsync(draft,source,provider,cache);
        var prepared = result.Scenes.Last();
        var proposal = prepared.ItemUses!.Single();
        Check.That(provider.Reviewed && proposal.Use.ItemId != "new-seed" &&
            prepared.Details.Single(d => d.Kind == "prop").PlacedItemId == proposal.Use.ItemId,
            "the reviewed object use resolves its provisional identity to the placed object");
        await WorldPreparation.EnrichAsync(draft,source,provider,cache);
        Check.That(provider.Calls == 2,"capabilities and object uses resume with the physical world and its review");
        var directory = Path.Combine(root,"survey");
        EditionCompiler.Write(directory,"survey","1.0","Survey","Writer",result,source,["vale"]);
        var package = StoryPackage.Load(directory);
        var scene = package.Book.Scenes.Single(s => s.Id=="role.vale.2");
        var next = package.Book.Scenes.Single(s => s.Id=="role.vale.1").Actions.Single(a => a.Label=="Continue");
        var state = StoryEngine.Apply(package.Book,package.StartReading("as-vale"),next.Id);
        var action = StoryEngine.ResolveCustom(package.Book,state,"I crack the ripe seed");
        Check.That(scene.Capabilities is { CanCarry:false, CanUseStorage:false, CanExchange:false } &&
            !scene.AllowInferredPersonalStorage && action != null && StoryEngine.Apply(package.Book,state,action).PersonalItems.Single().Consumed,
            "a role can use a particular object in place without carrying it away or gaining invented storage");
        bool Invalid(AdaptedScene edited) => EditionCompiler.Check(result with { Scenes=[previous,edited] },source,["vale"]).Count != 0;
        var changed = prepared.Capabilities! with { Evidence=new("opening",Later) };
        Check.That(Invalid(prepared with { Capabilities=changed }) && Invalid(prepared with { ItemUses=[proposal with
            { Use=proposal.Use with { Label="I wait" } }] }) && Invalid(prepared with { Possessions=[new("other","token","lin",evidence)],
                ItemUses=[proposal with { Use=proposal.Use with { ItemId="other" } }] }),
            "edited plans reject future evidence, equivalent prepared commands and inaccessible possessions");
    }

    private sealed class Planner : IStoryProvider
    {
        public int Calls { get; private set; }
        public bool Enabled => true;
        public bool Reviewed { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Calls++;
            if (instruction.Contains("NUMA_WORLD_REVIEW"))
            {
                Reviewed = instruction.Contains("capability") && JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web)
                    .GetProperty("proposed").GetProperty("scenes")[0].GetProperty("itemUses").GetArrayLength()==1;
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { accepted=true, reason="" }));
            }
            Check.That(instruction.Contains("capabilities") && instruction.Contains("itemUses"), "existing world call plans local abilities and uses");
            var inputText = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web).GetProperty("capabilityContext")[0].ToString();
            Check.That(inputText.Contains("cloud skimmer") && inputText.Contains("balance on the mast") &&
                !inputText.Contains("Arven") && !inputText.Contains("moonfly") && !inputText.Contains("Private plan"),
                "prior physical cues and capabilities guide the new plan without private profiles, sensitive identity or later forms");
            var evidence = new StudioEvidence("opening",Focus);
            var profile = new ViewpointCapabilities { Abilities=["Can crack a seed on the slab."], Limits=["The beak reaches only the edge."],
                CanCarry=false,CanUseStorage=false,CanExchange=false };
            var use = new SceneItemUse("new-seed","Crack the ripe seed","The shell split under the beak.");
            object Element(string kind,string name,string? identity=null,string? surface=null) =>
                new {kind,name,identity,surface,basis="source",description=name+" at the ledge.",paragraph="opening",quote=Focus};
            var plan = new { scene=1,elements=new[]{ Element("place","Lookout","new-ledge"),Element("surface","slab"),
                Element("prop","ripe seed","new-seed","slab") }, capabilities=new CitedCapabilities(profile,"inferred",evidence),
                itemUses=new[]{new CitedItemUse(use,"inferred",evidence)} };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {scenes=new[] {plan}},JsonSerializerOptions.Web));
        }
    }
}
