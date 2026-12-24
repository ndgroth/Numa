using System.Text;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class HandledObjectImportChecks
{
    internal static void Run()
    {
        const string self = "Arlen rested the violet flux-loom on its brass runners.";
        const string separate = "Nera placed the amber fazet on the basalt dais.";
        const string balance = "Test the violet flux-loom’s balance";
        const string position = "Check how the amber fazet sits on the basalt dais";
        var (source, draft) = Import("Mira watched Arlen.", self, separate);
        var arlen = draft.Cast.Single(p => p.Name == "Arlen").Id;
        var nera = draft.Cast.Single(p => p.Name == "Nera").Id;
        var observer = draft.Cast.Single(p => p.Name == "Mira").Id;
        var first = draft.Scenes.Single(s => s.Viewpoint == arlen);
        var detail = first.Details.Single(d => d.Kind == "prop");
        Check.That(detail is { Name: "violet flux-loom", InitialSurface: "brass runners", Basis: "source" } &&
            detail.Evidence.Single() == first.Evidence.Single() && detail.Evidence.Single().Quote == self &&
            first.Possessions.Count == 0 && first.ItemUses == null &&
            draft.Scenes.Where(s => s.Viewpoint == observer || s.Viewpoint == FullBookCompiler.BaselineId)
                .All(s => s.Details.All(d => d.PlacedItemId == null)),
            "a newly discovered actor has a cited placement without giving the object to a witness");

        var folder = Directory.CreateTempSubdirectory("numa-handling-");
        try
        {
            var path = Path.Combine(folder.FullName, "edition");
            EditionCompiler.Write(path, "prisms", "1.0", "Prisms", "Writer", draft, source, [observer]);
            var package = StoryPackage.Load(path);
            var book = package.Book;
            var narrator = package.StartReading("as-source-narrator");
            var opening = book.FindScene(narrator.SceneId)!;
            Check.That(opening.Passage == string.Join("\n\n", source.Chapters.Single().Paragraphs.Select(p => p.Text)) &&
                StoryEngine.ResolveCustom(book, narrator, balance) == null,
                "discovering a physical relation preserves the manuscript and narrator route");
            Reading Follow(string id) => StoryEngine.Apply(book, narrator,
                opening.Actions.Single(a => a.To != null && book.FindScene(a.To)?.ViewpointId == id).Id);
            var actor = Follow(arlen);
            var other = Follow(nera);
            var scene = book.FindScene(actor.SceneId)!;
            Check.That(scene.InitialPlacements.Single() == new InitialPlacement(detail.PlacedItemId!, "violet flux-loom", "brass runners") &&
                !actor.PersonalItems.Any(i => i.SourceId == detail.PlacedItemId) &&
                IncidentalActions.SurfaceObjects(scene, actor).Single() == ("violet flux-loom", "brass runners") &&
                !IncidentalActions.CanAttempt(book, scene, actor, IncidentalActions.ParsePickup("take the violet flux-loom")!),
                "a placed object is visible in place and has no inferred permission to carry it away");
            Check.That(StoryEngine.ResolveCustom(book, actor, balance) != null &&
                StoryEngine.ResolveCustom(book, other, position) != null && StoryEngine.ResolveCustom(book, other, balance) == null &&
                StoryEngine.ResolveCustom(book, Follow(observer), position) == null,
                "ordinary supports and an item's own supports are available to their respective actors");
        }
        finally { folder.Delete(true); }

        var (_, uncertain) = Import("Mira waited inside the dome.",
            "Rin rested the copper fleer on its iron feet.", "Ivo set the copper fleer on the ribbed platen.",
            "Orra steadied the idea on its foundations.", "Lian never set the pebble on the dais.",
            "Mira said, “Alba placed the fire pearl on the sill.”", "If she asked, Alba balanced the vessel on its tips.",
            "Drea pictured Luca setting the orrery on the knoll.", "Sera stood on the terrace.",
            "Luca placed the guarded casket on the dais.", "Elsewhere, a blue tablet rested on a slab.");
        Check.That(uncertain.Scenes.All(s => s.Details.All(d => d.PlacedItemId == null)) &&
            uncertain.PhysicalItems.Count == 0 && uncertain.Cast.All(p => p.Name != "Sera"),
            "ambiguous items, figures of speech, negation, reports, conditions and mere presence grant no placement");
    }

    private static (ImportedBook, StudioDraft) Import(params string[] paragraphs)
    {
        var markdown = "# Prisms\n\n## Chapter 1: Arrival\n\n" + string.Join("\n\n", paragraphs);
        var source = ManuscriptImporter.ImportMarkdown(Encoding.UTF8.GetBytes(markdown), "prisms.md", default);
        return (source, FullBookCompiler.CreateDraft(source, new("Prisms", "Writer", "", ["Mira"])));
    }
}
