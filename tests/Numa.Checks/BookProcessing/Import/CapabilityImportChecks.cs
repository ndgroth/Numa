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
            await UploadedPropsAsync(temp.FullName);
            DeclaredEffects(temp.FullName);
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
        Check.That(ReasoningQuestions.Suggestions(book, active).Any(p => p.ActionId == use && p.Excerpt == route.Passage),
            "a basic format 7 import can explain its available action without a live review");
        var result = StoryEngine.Apply(book,active,use!);
        Check.That(result.PersonalItems.Single().Consumed && StoryEngine.ResolveCustom(book,result,"I eat the last pear") is null &&
            SceneContinuity.Passage(route,result) != route.Passage, "the same item cannot be used up twice or reappear in the opening");
    }

    private static async Task UploadedPropsAsync(string root)
    {
        var source = ManuscriptImporter.ImportMarkdown("""
            # The Observatory

            ## Chapter 1: Arrival
            Lio waited beneath the dome.

            Yara can consume the violet gleam-pod 7 on the west cooling lattice 3.

            Eno can read the orbit folio from the brass cradle.

            Jori can phase-tune the fog crystal on the bloom pad.

            Sena could vesperize the drift prism on the wind loom.
            """u8.ToArray(), "observatory.md", default);
        var draft = FullBookCompiler.CreateDraft(source, new("The Observatory", "Writer", "", ["Lio"]));
        var actor = draft.Cast.Single(p => p.Name == "Yara");
        var found = draft.Scenes.Single(s => s.Viewpoint == actor.Id);
        const string item = "violet gleam-pod 7", surface = "west cooling lattice 3";
        Check.That(found.Details.Any(d => d.Name == item && d.InitialSurface == surface) &&
            found.ItemUses is [{ Use.ConsumedOnUse: true }], "the uploaded text supplies its own object and surface names");

        var citation = found.Evidence[0];
        var prop = new SceneDetail("prop", item, "A numbered pod.", "source", [citation with { Quote = item }])
            { InitialSurface = surface, PlacedItemId = "reviewed-pod" };
        var described = found with { Details = [prop], Capabilities = null, ItemUses = null };
        var prepared = CapabilityPreparation.Local(described, actor);
        Check.That(prepared.Details is [{ PlacedItemId: "reviewed-pod", Description: "A numbered pod." }] &&
            prepared.ItemUses is [{ Use.ItemId: "reviewed-pod" }] && prepared.Surfaces.Count == 1,
            "an exact local prop citation preserves the prepared identity without duplicating its placement");

        var folder = Path.Combine(root, "observatory");
        var updated = draft with { Scenes = draft.Scenes.Select(s => s == found ? prepared : s).ToList() };
        EditionCompiler.Write(folder, "observatory", "1.0", "The Observatory", "Writer", updated, source,
            [draft.Cast.Single(p => p.Name == "Lio").Id]);
        var package = StoryPackage.Load(folder);
        var book = package.Book;
        var opening = package.StartReading("as-source-narrator");
        var start = book.Scenes.Single(s => s.Id == opening.SceneId);
        Reading Enter(string who) => StoryEngine.Apply(book, opening,
            start.Actions.Single(a => a.To != null && book.FindScene(a.To)?.ViewpointName == who).Id);
        var state = Enter("Yara");
        var scene = book.FindScene(state.SceneId)!;
        var use = StoryEngine.Available(book, state).Single(a => a.Label == $"Consume the {item}");
        Check.That(StoryEngine.ResolveCustom(book, state, $"I consume the {item}") == use.Id &&
            StoryEngine.ResolveCustom(book, opening, use.Label) == null, "only the cited viewpoint can perform the use");
        var used = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(StoryEngine.Apply(book, state, use.Id)))!;
        var prompt = ReasoningQuestions.Suggestions(book, state).Single(p => p.ActionId == use.Id);
        Check.That(book.FormatVersion == SceneItemUse.InferenceFormat && prompt.Excerpt == scene.Passage &&
            !ReasoningQuestions.Suggestions(book, used).Any(p => p.ActionId == use.Id) &&
            !ReasoningQuestions.Suggestions(book, opening).Any(p => p.ActionId == use.Id),
            "basic uploaded editions offer only currently accessible methods, with their local evidence");
        var published = new PublishedBook(book, package.Guide, "checks", new Dictionary<string, string>());
        var preview = PreviewNavigation.Open(published, state);
        var examined = await PreviewNavigation.AdvanceAsync(published, preview, null, prompt.Question, () => null);
        Check.That(examined.State.Turns[^1].Passage == prompt.Answer && prompt.Answer.Contains(use.Label) &&
            examined.State.SceneId == state.SceneId && examined.State.Minute == state.Minute &&
            StoryEngine.ResolveCustom(book, examined.State, use.Label) == use.Id,
            "asking what is possible in Studio neither spends the object nor requires a provider");
        Check.That(used.PersonalItems.Single(i => i.SourceId == "reviewed-pod").Consumed &&
            StoryEngine.ResolveCustom(book, used, use.Label) == null && SceneContinuity.Passage(scene, used) != scene.Passage &&
            !IncidentalActions.SurfaceObjects(scene, used).Any(i => i.Name == item),
            "the uploaded prop stays absent after consumption and reload");
        var observer = Enter("Eno");
        var read = StoryEngine.ResolveCustom(book, observer, "Read the orbit folio");
        Check.That(read != null && StoryEngine.ResolveCustom(book, StoryEngine.Apply(book, observer, read),
            "Read the orbit folio") == read, "reading does not consume an explicitly accessible prop");

        var tuner = Enter("Jori");
        var method = StoryEngine.Available(book, tuner).Single(a => a.Label == "Phase-tune the fog crystal");
        Check.That(StoryEngine.ResolveCustom(book, tuner, "I phase-tune the fog crystal.") == method.Id &&
            StoryEngine.ResolveCustom(book, tuner, "Try to phase-tune the fog crystal") == method.Id &&
            StoryEngine.ResolveCustom(book, observer, method.Label) == null &&
            StoryEngine.ResolveCustom(book, tuner, "Phase-tune the orbit folio") == null,
            "an unfamiliar method belongs only to its attributed viewpoint and object");
        var attempt = StoryEngine.Apply(book, tuner, method.Id);
        var same = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(attempt))!;
        var crystal = same.PersonalItems.Single(i => i.Name == "fog crystal");
        Check.That(attempt.Turns.Last().Passage == "Jori tries to phase-tune the fog crystal." &&
            crystal is { Consumed: false, HolderId: null, Placement.Surface: "bloom pad" } &&
            StoryEngine.ResolveCustom(book, same, method.Label) == method.Id &&
            StoryEngine.Apply(book, same, method.Id).PersonalItems.Single(i => i.Name == "fog crystal") == crystal,
            "a newly named use records the attempt and keeps one unchanged object after replay");
        var taken = same with { PersonalItems = [crystal with { Placement = null, HolderId = actor.Id }] };
        Check.That(StoryEngine.ResolveCustom(book, taken, method.Label) == null &&
            !StoryEngine.Available(book, taken).Any(a => a.Id == method.Id),
            "a method disappears when the particular object leaves the viewpoint's reach");
        var prior = Enter("Sena");
        var experiment = StoryEngine.ResolveCustom(book, prior, "Vesperize the drift prism");
        Check.That(experiment != null && StoryEngine.Apply(book, prior, experiment).Turns.Last().Passage ==
            "Sena tried to vesperize the drift prism.", "a coined method retains the source spelling and tense");

        bool Offered(AdaptedScene s) => CapabilityPreparation.Local(s, actor).ItemUses is { Count: > 0 };
        Check.That(!Offered(described with { Details = [prop with { Kind = "object" }] }) &&
            !Offered(described with { Details = [prop with { InitialSurface = "elsewhere" }] }) &&
            !Offered(described with { Details = [prop with { Evidence = [citation with { ParagraphId = "other" }] }] }) &&
            !Offered(described with { Details = [prop, prop with { PlacedItemId = "second-pod" }] }) &&
            !Offered(described with { Possessions = [new("held", item, "other", citation)] }) &&
            !Offered(described with { World = new() { OutOfReach = [new("reviewed-pod", "source", citation)] } }) &&
            !Offered(described with { SourceContext = $"Someone said, “{citation.Quote}”" }),
            "a fixed, conflicting, stale, ambiguous or held prop cannot become a loose second object");
        foreach (var claim in new[] { "Yara saw the pod on the lattice.", "Yara could eat the pod on the lattice if permitted.",
            "Yara can eat the pod on the lattice tomorrow.", "Yara can eat the pod on the lattice behind the screen.",
            "Yara can unlock the pod on the lattice.", "Lio can eat the pod on the lattice.",
            "Yara can imagine the pod on the lattice.", "Yara can destroy the pod on the lattice.",
            "Yara could phase-tune the pod on the lattice if permitted.", "Yara cannot phase-tune the pod on the lattice.",
            "Yara can phase-tune the guarded pod on the lattice.", "Yara can phase-tune the pod on the keeper’s lattice.",
            "Yara can phase-tune the prism.", "Yara can see the pod on the lattice." })
            Check.That(!Offered(described with { Passage = claim, SourceContext = claim, Details = [], Evidence = [citation with { Quote = claim }] }),
                "a mention, condition, inaccessible object, unsupported use or other actor cannot establish access");
    }

    private static void DeclaredEffects(string root)
    {
        var source = ManuscriptImporter.ImportMarkdown("""
            # Resonance

            ## Chapter 1: Workbench
            Jori can phase-tune the fog crystal on the bloom pad, making the fog crystal resonant, then gliss the fog crystal, making the fog crystal opaline.

            Sena could vesperize the drift prism from the wind loom, making the drift prism sunlit.

            Tova can phase-tune the fog crystal on the bloom pad, making the fog crystal dim, then phase-tune the fog crystal, making the fog crystal luminous.
            """u8.ToArray(), "resonance.md", default);
        var draft = FullBookCompiler.CreateDraft(source, new("Resonance", "Writer", "", ["Jori"]));
        var actor = draft.Cast.Single(p => p.Name == "Jori");
        var cited = draft.Scenes.Single(s => s.Viewpoint == actor.Id);
        Check.That(cited.ItemUses == null && cited.World?.Laws is
            [{ Rule.Operation.Condition: "resonant" }, { Rule.Operation.From: "resonant", Rule.Operation.Condition: "opaline" }] &&
            cited.World.Laws.All(l => l.Evidence == cited.Evidence[0] && l.Basis == "source"),
            "a stated two-step effect has one exact local citation and no competing unconditional use");
        var folder = Path.Combine(root, "resonance");
        EditionCompiler.Write(folder, "resonance", "1.0", "Resonance", "Writer", draft, source, [actor.Id]);
        var package = StoryPackage.Load(folder);
        var book = package.Book;
        var state = package.StartReading("as-" + actor.Id);
        const string first = "Phase-tune the fog crystal", next = "Gliss the fog crystal";
        var action = StoryEngine.Available(book, state).Single(a => a.Label == first);
        var id = book.FindScene(state.SceneId)!.InitialPlacements.Single().Id;
        Check.That(StoryEngine.ResolveCustom(book, state, "I phase-tune the fog crystal.") == action.Id &&
            StoryEngine.ResolveCustom(book, state, next) == null && WorldRules.ItemCondition(state, id) == null,
            "the first method is available before the dependent one and inspecting it changes nothing");
        var tuned = StoryEngine.Apply(book, state, action.Id);
        var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(tuned))!;
        var follow = StoryEngine.ResolveCustom(book, saved, next);
        Check.That(follow != null && WorldRules.ItemCondition(saved, id) == "resonant" &&
            saved.Turns.Last().Passage == "The fog crystal becomes resonant." &&
            StoryEngine.ResolveCustom(book, saved, first) == null,
            "the effect survives reload and changes which action is eligible on that item");
        Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, saved, action.Id),
            "a stale command cannot repeat the first transition");
        var finished = StoryEngine.Apply(book, saved, follow!);
        Check.That(WorldRules.ItemCondition(finished, id) == "opaline" && WorldRules.ItemCondition(state, id) == null &&
            StoryEngine.ResolveCustom(book, finished, next) == null &&
            StoryEngine.ResolveCustom(book, state, first) == action.Id,
            "the second transition is local to this branch and does not invent an extra use");
        var other = package.StartReading("as-" + draft.Cast.Single(p => p.Name == "Sena").Id);
        var alternative = StoryEngine.ResolveCustom(book, other, "Vesperize the drift prism");
        Check.That(StoryEngine.ResolveCustom(book, other, first) == null && alternative != null &&
            StoryEngine.Apply(book, other, alternative).Turns.Last().Passage == "The drift prism became sunlit.",
            "another viewpoint uses its own source method, condition and tense");
        var third = package.StartReading("as-" + draft.Cast.Single(p => p.Name == "Tova").Id);
        var dim = StoryEngine.Apply(book, third, StoryEngine.ResolveCustom(book, third, first)!);
        var lit = StoryEngine.Apply(book, dim, StoryEngine.ResolveCustom(book, dim, first)!);
        Check.That(dim.Turns[^1].Attempt?.Condition == "dim" && lit.Turns[^1].Attempt?.Condition == "luminous" &&
            StoryEngine.ResolveCustom(book, lit, first) == null && tuned.Turns[^1].Attempt?.Condition == "resonant",
            "the identical method and target derive distinct effects from the actor and the prior state");

        foreach (var suffix in new[] { "making it resonant.", "making the bloom pad resonant.",
            "making the fog crystal resonant in rain.", "making the fog crystal resonant if charged.",
            "making the fog crystal consumed.", "making the fog crystal hers.",
            "making the fog crystal resonant, then gliss the frost pearl, making the frost pearl opaline." })
        {
            var claim = "Jori can phase-tune the fog crystal on the bloom pad, " + suffix;
            var changed = cited with { Passage = claim, SourceContext = claim, Evidence = [new("example", claim)],
                Details = [], World = null, Capabilities = null };
            var rejected = CapabilityPreparation.Local(changed, actor);
            Check.That(rejected.World == null && rejected.ItemUses == null && rejected.Details.Count == 0,
                "an unclear, conditional, irreversible or cross-item effect cannot create an unconditional attempt");
        }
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
