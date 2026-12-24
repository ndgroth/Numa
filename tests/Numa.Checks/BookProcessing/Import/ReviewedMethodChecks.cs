using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReviewedMethodChecks
{
    private const string Passage = "Inès peut faire vibrer la rune de brume sur la dalle.";
    private const string Label = "Faire vibrer la rune de brume";
    private const string Attempt = "Inès tente de faire vibrer la rune de brume.";
    private static readonly StudioEvidence Source = new("p1", Passage);

    internal static async Task RunAsync(string root)
    {
        var book = new ImportedBook("Brume.md","brume",1,[new(1,"La salle",[new("p1",1,1,Passage)])],[]);
        var scene = new AdaptedScene(1,1,"ines","La salle","La salle",Passage,[],[],[Source],[],
            [new("Repartir","Inès repart.","",null,null,"","")])
        {
            Capabilities = new(new() { CanCarry=false, Abilities=["Écouter le vent"] }, "source", Source)
        };
        var draft = new StudioDraft(new("Été","La salle",["Respecter le texte."],[],[Source]),
            [new("ines","Inès",[],"Une visiteuse.","","",[Source])],[scene]);
        var method = new { itemId = "new-rune", label = Label, attempt = Attempt, evidence = Source };
        var unapproved = method with { label = "Effleurer la rune de brume", attempt = "Inès tente d’effleurer la rune de brume." };
        Task<StudioDraft> Enrich(string cache, Planner provider, bool individual = false, AdaptedScene? input = null) =>
            WorldPreparation.EnrichAsync(input == null ? draft : draft with { Scenes = [input] },
                book,provider,Path.Combine(root,cache),fallbackToSource:individual);
        var provider = new Planner([method, unapproved], [true, false]);
        var prepared = await Enrich("methods",provider);
        var updated = prepared.Scenes.Single();
        var use = updated.ItemUses!.Single();
        Check.That(provider.Calls == 2 && use is { Basis: "source", Use.ConsumedOnUse: false,
                Use.Label: Label, Use.Passage: Attempt, Use.InferenceEvidence: Passage } &&
            use.Evidence == Source && use.Use.ItemId != method.itemId &&
            use.Use.ItemId == updated.Details.Single(d => d.Kind == "prop").PlacedItemId &&
            updated.Capabilities?.Profile is { CanCarry: false, Abilities: ["Écouter le vent", Label] },
            "only a reviewed local method and its exact ability are added, preserving the existing restriction");
        provider.Enabled = false;
        var cached = await Enrich("methods",provider);
        Check.That(provider.Calls == 2 && JsonSerializer.Serialize(cached) == JsonSerializer.Serialize(prepared),
            "both decisions replay from the same world preparation checkpoints");
        var path = Path.Combine(root,"brume");
        EditionCompiler.Write(path,"brume","1.0","Brume","Auteur",prepared,book,["ines"]);
        var package = StoryPackage.Load(path);
        var start = package.StartReading("as-ines");
        var action = StoryEngine.Available(package.Book,start).Single(a => a.Label == Label);
        var attempt = StoryEngine.Apply(package.Book,start,action.Id);
        Check.That(package.Book.FormatVersion == SceneItemUse.InferenceFormat && attempt.Turns[^1].Passage == Attempt &&
            attempt.PersonalItems is [{ Consumed: false, Placement.Surface: "dalle" }] &&
            StoryEngine.ResolveCustom(package.Book,attempt,unapproved.label) == null,
            "the offline fallback records an attempt without assigning an effect or custody");

        var missing = await Enrich("missing-verdict",new([method],null),individual:true);
        Check.That(missing.Scenes[0].ItemUses == null && missing.Scenes[0].Capabilities == scene.Capabilities,
            "a general approval cannot grant a method without an explicit individual verdict");
        var first = await Enrich("first-method",new([method],[true]),individual:true,input:scene with { Capabilities=null });
        Check.That(first.Scenes[0].Capabilities is { Basis: "source", Profile.Abilities: [Label] } binding &&
            binding.Evidence == Source, "an independently accepted method can establish a first, cited ability");
        var blocked = scene with { World = new() { OutOfReach = [new("new-rune","source",Source)] } };
        await Check.ThrowsAsync<InvalidDataException>(() => Enrich("blocked",
            new([method],[true]),input:blocked), "the proposal cannot bypass an existing reach restriction");
        await Check.ThrowsAsync<InvalidDataException>(() => Enrich("added-outcome",
            new([method with { attempt = Attempt + " La salle change." }],[true])),
            "an attempt cannot append an unsupported outcome");
        await Check.ThrowsAsync<InvalidDataException>(() => Enrich("unknown-target",
            new([method with { itemId = "missing" }],[true])), "a method requires one identified target");
        await Check.ThrowsAsync<InvalidDataException>(() => Enrich("unattributed",
            new([method with { evidence = new StudioEvidence("p1","la rune de brume") }],[true])),
            "a mention without the acting character cannot grant an ability");
        await Check.ThrowsAsync<InvalidDataException>(() => Enrich("too-many",
            new([method,method,method],[true,true,true])), "the optional method list is bounded");
    }

    private sealed class Planner(object[] methods, bool[]? verdicts) : IStoryProvider
    {
        public bool Enabled { get; set; } = true;
        public int Calls { get; private set; }

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken token = default)
        {
            Calls++;
            static Task<JsonElement?> Reply(object value) =>
                Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web));
            if (instruction.Contains("NUMA_WORLD_REVIEW", StringComparison.Ordinal))
            {
                var proposed = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web)
                    .GetProperty("proposed").GetProperty("scenes")[0];
                Check.That(instruction.Contains("methodVerdicts", StringComparison.Ordinal) &&
                    proposed.GetProperty("methods").GetArrayLength() == methods.Length &&
                    !proposed.TryGetProperty("itemUses", out _), "the second pass reviews the proposed methods before binding");
                return Reply(new { accepted = true, reason = "", methodVerdicts = verdicts });
            }
            Check.That(instruction.Contains("\"methods\"", StringComparison.Ordinal), "methods are part of the existing world call");
            object Element(string kind, string name, string? identity = null, string? surface = null) =>
                new { kind, name, identity, surface, basis = "source", description = name, paragraph = "p1", quote = Passage };
            var plan = new { scene = 0, elements = new[] { Element("surface","dalle"),
                Element("prop","rune de brume","new-rune","dalle") }, methods };
            return Reply(new { scenes = new[] { plan } });
        }
    }
}
