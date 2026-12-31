using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class WorldImportChecks
{
    private const string Focus = "Ido could hear and smell only. Jae wore earplugs. Lemon oil scented the step. The ledger lay exposed to rain on the step. The bell was beyond reach on a beam. Crossing the fifty yards to the loft took four minutes except in fog.";
    private const string Later = "A secret ladder appeared by evening.";
    private const string Travel = "Cross to the loft";
    private static readonly StudioEvidence Anchor = new("step",Focus);

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-world-rules-");
        try
        {
            var book = new ImportedBook("Landing.pdf", "landing", 2, [
                new(1,"The step",[new("step",1,1,Focus + " " + Later)]),
                new(2,"The loft",[new("loft",2,2,"Ido arrived at the loft.")])], []);
            SceneChoice Choice(string label,bool here = false) => new(label,"Time passed.","",null,null,"","") { Local=here };
            var step = new AdaptedScene(1,1,"ido","At the step","Step", Focus,["jae"],[],[Anchor],[],
                [Choice("Sound the bell",true),Choice("Dry the ledger",true),Choice(Travel),Choice("Take the stairs")]);
            var loft = new AdaptedScene(2,2,"ido","At the loft","Loft","Ido arrived at the loft.",[],[],
                [new("loft","Ido arrived at the loft.")],[],[Choice("Stay")]) {WorldPrepared=true,SituationEvidence=[]};
            var draft = new StudioDraft(new("A summer","Landing",["Follow the source."],[],[Anchor]),
                [new("ido","Ido",[],"A visitor.","","",[Anchor]),new("jae","Jae",[],"A guide.","","",[Anchor])],[step,loft]);
            var provider = new Planner();
            var cache = Path.Combine(temp.FullName,"cache");
            var result = await WorldPreparation.EnrichAsync(draft,book,provider,cache);
            var proposed = result.Scenes[0];
            var world = proposed.World!;
            var ledger = world.Exposures.Single().Rule.ItemId;
            Check.That(provider.Reviewed && ledger != "new-ledger" &&
                proposed.Details.Single(d => d.Name=="ledger").PlacedItemId == ledger &&
                world.Requirements.Single(r=>r.Rule.RestoreItemId!=null).Rule.RestoreItemId == ledger &&
                world.ReviewDetails(proposed).Count() == 8,
                "reviewed proposals bind temporary object identities to the same stable object in every rule");
            provider.Enabled = false;
            var cached = await WorldPreparation.EnrichAsync(draft,book,provider,cache);
            Check.That(provider.Calls==2 && cached.Scenes[0].World?.Exposures.Single().Rule.ItemId == ledger,
                "the complete world plan and independent review resume without network access");
            var verboseReview = new Planner { Rejections = 2 };
            var repaired = await WorldPreparation.EnrichAsync(draft, book, verboseReview, Path.Combine(temp.FullName, "verbose-review"));
            Check.That(verboseReview.Calls == 6 && repaired.Scenes[0].WorldPrepared &&
                verboseReview.Corrections.SequenceEqual([new string('x', 500), "Reuse the existing ledger identity."]),
                "the planner receives bounded feedback from each rejection before independent approval");

            // A reordering must retain the gate on its own action.
            var shuffled = proposed with { Choices=[..proposed.Choices.AsEnumerable().Reverse()] };
            var folder = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(folder,"landing","1.0","Landing","Writer",result with { Scenes=[shuffled,loft] },book,["ido"]);
            var package=StoryPackage.Load(folder);
            var virtualReaders = await VirtualReaders.RunAsync(package);
            Check.That(virtualReaders.Paths.All(p=>p.Failure==null) &&
                virtualReaders.Pairs.Any(p=>p.Right=="weather-changed" && p.Comparison.Contains("object condition")),
                "virtual readers compare physical exposure on two independent copies of the imported scene");
            var edition=package.Book;
            var before=package.StartReading("as-ido");
            var scene=edition.Scenes.Single(s=>s.Id==before.SceneId);
            Check.That(edition.FormatVersion==8 && scene.World?.Routes.Single().ActionId==scene.Actions.Single(a=>a.Label==Travel).Id &&
                scene.World!.Routes.Single().Distance=="fifty yards" &&
                !File.ReadAllText(Path.Combine(folder,"book.json")).Contains("paragraphId") &&
                !WorldRules.CanSense(scene,"ido","sight") && !WorldRules.CanSense(scene,"jae","hearing") &&
                WorldRules.Observations(scene,before).Contains("A lemon scent hung over the step.") &&
                StoryEngine.ResolveCustom(edition,before,"Sound the bell")==null,
                "edition v8 carries perception and reach rules but keeps source metadata in Studio");
            Check.That(SceneObservation.TryObserve(edition,package.Guide,before,"What can I smell?")?.Action.Passage
                .Contains("lemon scent") == true, "the imported sensory cue reaches the ordinary observation command");
            Check.Throws<InvalidOperationException>(() => SceneObservation.TryObserve(edition,package.Guide,before,"look around"),
                "a sightless viewpoint cannot read the visual survey");
            var move = StoryEngine.ResolveCustom(edition,before,Travel)!;
            var there=StoryEngine.Apply(edition,before,move);
            Check.That(there.Minute==before.Minute+4 && there.SceneId != before.SceneId,
                "the intended travel choice advances story time by its total duration");
            var fog=StoryEnvironment.Change(edition,before,new("Fog","Fog lingers.","Fog gathered.",null,null,1){Kind="fog"}).State;
            Check.That(StoryEngine.ResolveCustom(edition,fog,Travel)==null &&
                StoryEngine.ResolveCustom(edition,fog,"Take the stairs")!=null, "a blocked path leaves an alternative");
            var rain=StoryEnvironment.Change(edition,before,new("Rain","Rain falls.","Rain began.","rain",null,1){Kind="rain"}).State;
            var after=StoryEnvironment.Change(edition,rain,null).State;
            var dry=StoryEngine.ResolveCustom(edition,after,"Dry the ledger")!;
            Check.That(WorldRules.ItemCondition(after,ledger)=="wet" && WorldRules.ItemCondition(before,ledger)==null &&
                WorldRules.ItemCondition(StoryEngine.Apply(edition,after,dry),ledger)==null,
                "the effect of exposure survives clearing and only the affected branch needs restoration");

            bool Invalid(CitedSceneWorld changed) => EditionCompiler.Check(result with { Scenes=[proposed with { World=changed },loft] },
                book,["ido"]).Count>0;
            Check.That(Invalid(world with {Senses=world.Senses! with { Evidence=new("step",Later) }}) &&
                Invalid(world with {Perceptions=[Cite(new PerceptionCue("smell",Focus){BlockedBy=["wind"]})]}) &&
                Invalid(world with {Exposures=[Cite(new ExposureRule("missing","rain","wet","There was a stain."))]}) &&
                Invalid(world with {Routes=[Cite(new SpatialRoute("Dry the ledger",4))]}) &&
                Invalid(world with {Routes=[Cite(new SpatialRoute(Travel,4){Distance="three miles"})]}) &&
                Invalid(world with {Requirements=[..world.Requirements,Cite(new ActionRequirement("Take the stairs"){ Sense="sight" })]}) &&
                Invalid(world with {WitnessSenses=new Dictionary<string,CitedWorldRule<IReadOnlyList<string>>> { ["stranger"]=world.Senses! }}),
                "edited rules cannot cite later disclosures, missing items, absent bystanders, local travel or block every way forward");
            var invalid = new Planner { Unsupported=true };
            await Check.ThrowsAsync<InvalidDataException>(() => WorldPreparation.EnrichAsync(draft,book,invalid,
                Path.Combine(temp.FullName,"broken")), "the model cannot grant later evidence through a sensory cue");
            Check.That(invalid.Calls == 2 && !invalid.Reviewed, "a malformed plan has one repair attempt before rejection");
            var fallbackCache = Path.Combine(temp.FullName,"source-fallback");
            var fallback = await WorldPreparation.EnrichAsync(draft,book,invalid,fallbackCache,fallbackToSource:true);
            var beforeResume = invalid.Calls;
            invalid.Enabled = false;
            var offlineFallback = await WorldPreparation.EnrichAsync(draft,book,invalid,fallbackCache,fallbackToSource:true);
            Check.That(offlineFallback.Scenes[0].WorldPrepared && offlineFallback.Scenes[0].World is null &&
                offlineFallback.Scenes[0].Choices.SequenceEqual(step.Choices) &&
                offlineFallback.Scenes[0].WorldPreparationNote == fallback.Scenes[0].WorldPreparationNote &&
                offlineFallback.Scenes[0].ReviewFindings.Count == 0 && invalid.Calls == beforeResume &&
                EditionCompiler.Check(offlineFallback,book,["ido"]).Count == 0,
                "an unapproved enrichment leaves the source scene playable and saves the fallback for a retry");
            var legacyNote = fallback.Scenes[0].WorldPreparationNote!;
            var legacy = fallback with
            {
                Scenes = [fallback.Scenes[0] with { WorldPreparationNote = null, ReviewFindings = [legacyNote, "Review the opening."] },loft]
            };
            var restored = WorldPreparation.RestoreFallbackNotes(legacy);
            Check.That(restored.Scenes[0].WorldPreparationNote == legacyNote &&
                restored.Scenes[0].ReviewFindings.SequenceEqual(["Review the opening."]) &&
                EditionCompiler.Check(restored,book,["ido"]).Any(issue => issue.Contains("Review the opening.")),
                "earlier source fallback notes become informational while genuine review findings keep blocking compilation");
            await CheckIndependentReviewsAsync(draft, book, temp.FullName);
            await CheckMethodBindingsAsync(temp.FullName);
            await ReviewedMethodChecks.RunAsync(temp.FullName);
            Console.WriteLine("Passed cited perception, exposure and travel import, draft review, cache recovery and v8 publication.");
        }
        finally { temp.Delete(true); }
    }

    private static async Task CheckMethodBindingsAsync(string root)
    {
        const string opportunity = "Neri can windfold the copper disc on the sill";
        AdaptedScene Local(string passage)
        {
            var evidence = new StudioEvidence("p1", passage);
            var scene = new AdaptedScene(1,1,"neri","At the window","Landing",passage,[],[],[evidence],[],
                [new("Wait","Neri waited.","",null,null,"","")]);
            return CapabilityPreparation.Local(scene, new("neri","Neri",[],"A visitor.","","",[evidence]));
        }
        Task<StudioDraft> Enrich(string folder, AdaptedScene scene, CitedItemUse proposal)
        {
            var book = new ImportedBook("Landing.md","landing",1,
                [new(1,"Landing",[new("p1",1,1,scene.Passage)])],[]);
            var draft = new StudioDraft(new("A summer","Landing",["Follow the source."],[],scene.Evidence),
                [new("neri","Neri",[],"A visitor.","","",scene.Evidence)],[scene]);
            return WorldPreparation.EnrichAsync(draft,book,new MethodPlanner(proposal),Path.Combine(root,folder));
        }

        var unresolved = Local(opportunity + ".");
        var method = unresolved.ItemUses!.Single();
        bool Valid(CitedItemUse entry) => CapabilityPreparation.Problem(unresolved, unresolved.Capabilities,
            [entry], CapabilityPreparation.Reachable(unresolved), _ => unresolved.Passage) == null;
        Check.That(Valid(method) && !Valid(method with { Basis = "inferred" }) &&
            !Valid(method with { Use = method.Use with { InferenceEvidence = "the copper disc" } }),
            "an unresolved result is bound to the exact source quotation");
        await Check.ThrowsAsync<InvalidDataException>(() =>
            Enrich("untrusted", unresolved with { ItemUses = null }, method),
            "a provider cannot opt an item into dynamic outcomes even with a valid source quote");
        await Check.ThrowsAsync<InvalidDataException>(() =>
            Enrich("duplicate", unresolved, method with { Use = method.Use with { InferenceEvidence = null } }),
            "a fixed provider response cannot replace a local unresolved method");

        var conditional = Local(opportunity + ", making the copper disc luminous.");
        var examine = new SceneItemUse(conditional.Details.Single().PlacedItemId!, "Examine the disc",
            "Neri examined the copper disc.", false);
        var retained = await Enrich("retained", conditional, new(examine, "source", conditional.Evidence.Single()));
        Check.That(retained.Scenes.Single() is { World.Laws: [{ Rule.Operation.Condition: "luminous" }],
            ItemUses: [{ Use.Label: "Examine the disc" }] }, "a separate action preserves the cited effect on the object");
        var shortcut = examine with { Aliases = [method.Use.Label] };
        await Check.ThrowsAsync<InvalidDataException>(() =>
            Enrich("shortcut", conditional, new(shortcut, "source", conditional.Evidence.Single())),
            "an item alias cannot turn a conditional world operation into an unconditional one");
    }

    private sealed class MethodPlanner(CitedItemUse proposal) : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken token = default)
        {
            if (instruction.Contains("NUMA_WORLD_REVIEW", StringComparison.Ordinal))
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { accepted = true, reason = "" }));
            var plan = new { scene = 0, elements = Array.Empty<object>(), itemUses = new[] { proposal } };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { scenes = new[] { plan } }, JsonSerializerOptions.Web));
        }
    }

    private static async Task CheckIndependentReviewsAsync(StudioDraft draft, ImportedBook book, string root)
    {
        var scene = draft.Scenes[0];
        var input = draft with { Scenes = [scene, scene with { Order = 2 }, scene with { Order = 3 }] };
        var cache = Path.Combine(root, "independent");
        var planner = new IndividualPlanner();
        var prepared = await WorldPreparation.EnrichAsync(input, book, planner, cache, fallbackToSource: true);
        Check.That(prepared.Scenes[0].Details.Select(d => d.Name).SequenceEqual(["ledger", "bell"]) &&
            prepared.Scenes[0].World?.Senses?.Evidence.Quote.StartsWith("Ido could hear", StringComparison.Ordinal) == true &&
            prepared.Scenes[1].Details.Select(d => d.Name).SequenceEqual(["ledger"]) &&
            prepared.Scenes[1].WorldPreparationNote?.StartsWith(WorldPreparation.PartialReview, StringComparison.Ordinal) == true &&
            prepared.Scenes[2].Details.Count == 0 && prepared.Scenes[2].WorldPreparationNote!
                .StartsWith(WorldPreparation.SourceFallback, StringComparison.Ordinal),
            "an invalid item is repaired, a rejected item is removed and an unrelated scene can fall back");
        Check.That(planner.Reviews.SequenceEqual([0, 1, 1]) && planner.Repairs == 3,
            "only the remaining scene parts are repaired and the reduced plan is independently reviewed");
        planner.Enabled = false;
        var replay = await WorldPreparation.EnrichAsync(input, book, planner, cache, fallbackToSource: true);
        Check.That(JsonSerializer.Serialize(prepared) == JsonSerializer.Serialize(replay),
            "scene-specific approvals, repairs and fallbacks replay without a provider");
    }

    private sealed class IndividualPlanner : IStoryProvider
    {
        public bool Enabled { get; set; } = true;
        public List<int> Reviews { get; } = [];
        public int Repairs { get; private set; }

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken token = default)
        {
            static Task<JsonElement?> Reply(object value) =>
                Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web));
            var json = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            var context = json.TryGetProperty("input", out var inner) ? inner : json;
            var scene = context.GetProperty("scenes").EnumerateArray().Single().GetProperty("scene").GetInt32();
            Check.That(context.GetProperty("scenes")[0].GetProperty("source")[0].GetProperty("spans")
                .EnumerateArray().All(span => !span.GetProperty("text").GetString()!.Contains("secret ladder", StringComparison.Ordinal)),
                "later evidence is absent");
            object Detail(string name, string quote) => new
            {
                kind = "detail", name, description = name + " on the step.", basis = "source", paragraph = "step", quote
            };
            if (json.TryGetProperty("studies", out var topics))
            {
                Check.That(scene == 0 && topics.EnumerateArray().Single().GetString() == "physical",
                    "only studies grounded in this encounter can request rule analysis");
                var senses = new { rule = new[] { "hearing", "smell" }, basis = "source",
                    evidence = new { paragraphId = "step", quote = "q1" } };
                return Reply(new { scenes = new[] { new { scene, elements = Array.Empty<object>(), world = new { senses } } } });
            }
            if (instruction.Contains("NUMA_WORLD_REVIEW", StringComparison.Ordinal))
            {
                Reviews.Add(scene);
                var count = json.GetProperty("proposed").GetProperty("scenes")[0].GetProperty("elements").GetArrayLength();
                if (scene == 1 && count == 2)
                    return Reply(new { accepted = false, reason = "The bell is not accessible.",
                        issues = new[] { new { field = "elements", index = 1 } } });
                return Reply(new { accepted = true, reason = "" });
            }
            if (json.TryGetProperty("corrections", out var corrections))
            {
                Repairs++;
                Check.That(instruction.Contains($"\"scene\":{scene},", StringComparison.Ordinal) &&
                    (scene == 0 || !instruction.Contains("\"scene\":0,", StringComparison.Ordinal)),
                    "the repair example must name the actual scene even when the first plan failed");
                Check.That(corrections[0].GetProperty("field").GetString() == "elements",
                    "a bad detail is isolated from other fields");
                return Reply(new { scenes = new[] { new { scene,
                    elements = new[] { Detail("bell", scene == 0 ? "q1" : Later) } } } });
            }
            var elements = new List<object>();
            if (scene != 2) elements.Add(Detail("ledger", "q1"));
            elements.Add(Detail("bell", scene == 1 ? "q1" : Later));
            var studies = new[] { new { kind = "physical", paragraphId = "step", quote = scene == 0 ? "q1" : Later } };
            return Reply(new { scenes = new[] { new { scene, elements, studies } } });
        }
    }

    private static CitedWorldRule<T> Cite<T>(T rule) => new(rule,"inferred",Anchor);

    private sealed class Planner : IStoryProvider
    {
        public bool Enabled {get;set;}=true;
        public bool Unsupported {get;init;}
        public int Rejections { get; set; }
        public List<string> Corrections { get; } = [];
        public int Calls {get;private set;}
        public bool Reviewed {get;private set;}
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (instruction.Contains("NUMA_WORLD_REVIEW"))
            {
                if (Unsupported) return Reply(new { accepted = false, reason = "The bell is out of reach." });
                if (Rejections > 0)
                {
                    var reason = Rejections-- == 2 ? new string('x', 600) : "Reuse the existing ledger identity.";
                    return Reply(new { accepted = false, reason });
                }
                Reviewed=instruction.Contains("world rules") && json.GetProperty("proposed").GetProperty("scenes")[0]
                    .GetProperty("world").GetProperty("routes").GetArrayLength()==1;
                return Reply(new {accepted=true,reason=""});
            }
            if (json.TryGetProperty("corrections", out _)) json = json.GetProperty("input");
            if (json.TryGetProperty("correction", out var correction))
            {
                Corrections.Add(correction.GetString()!);
                json = json.GetProperty("input");
            }
            Check.That(instruction.Contains("worldContext") && json.GetProperty("worldContext")[0].GetProperty("actions")[2]
                .GetProperty("canTravel").GetBoolean(), "world planning receives existing eligible travel links");
            object Element(string kind,string name,string? identity=null,string? surface=null) =>
                new {kind,name,identity,surface,basis="source",description=Corrections.Count switch
                    { 1 => name + " on the step.", 2 => name + " at the step.", _ => name + " by the step." },paragraph="step",quote=Focus};
            var world=new CitedSceneWorld
            {
                Senses=new(["hearing","smell"],"source",Unsupported ? new("step",Later) : Anchor),
                WitnessSenses=new Dictionary<string,CitedWorldRule<IReadOnlyList<string>>> { ["jae"]=Cite<IReadOnlyList<string>>(["sight"]) },
                Perceptions=[Cite(new PerceptionCue("smell","A lemon scent hung over the step.") {BlockedBy=["wind"]})],
                OutOfReach=[Cite("new-bell")],
                Exposures=[Cite(new ExposureRule("new-ledger","rain","wet","A dark stain spread over the page."))],
                Routes=[Cite(new SpatialRoute(Travel,4){BlockedBy=["fog"],Distance="fifty yards"})],
                Requirements=[Cite(new ActionRequirement("Sound the bell"){ItemId="new-bell"}),
                    Cite(new ActionRequirement("Dry the ledger"){RestoreItemId="new-ledger"})]
            };
            var plan = new {scene=0,world,elements=new[]{ Element("place","Landing","new-step"),Element("surface","step"),
                Element("surface","beam"),Element("prop","ledger","new-ledger","step"), Element("prop","bell","new-bell","beam") }};
            return Reply(new {scenes=new[]{plan}});
        }

        private static Task<JsonElement?> Reply(object result) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(result,JsonSerializerOptions.Web));
    }
}
