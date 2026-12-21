using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class RequestPrecisionChecks
{
    internal static async Task RunAsync()
    {
        var book = IntentCorpus.Edition(true);
        var walk = book.Scenes[0].Actions.Single(a => a.Id == "walk");
        var alarm = new StoryAction { Id = "alarm", Label = "Sonner la sirène de l’atelier", Passage = "La sirène retentit." };
        var follow = new StoryAction { Id = "follow", Label = "Suivre Ren", Passage = "Je rejoins Ren." };
        var scene = book.Scenes[0] = new Scene
        {
            Id = book.StartScene, Title = "La pause", Location = "Atelier de peinture", ViewpointName = "Alix",
            Passage = "La sirène est près de la sortie. Ren regarde la cour.", Actions = [walk, alarm, follow]
        };
        var edition = new PublishedBook(book, new(), "precision", new Dictionary<string, string>());
        var opening = PreviewNavigation.Open(edition, StoryEngine.Start(book));
        foreach (var request in new[] { "Je vais à pied dans la cour.", "Va dans la cour à pied.", "Entrez dans la cour." })
        {
            var result = await PreviewNavigation.AdvanceAsync(edition, opening, null, request, () => null);
            Check.That(result.State.SceneId == walk.To && result.State.Turns.Single().ActionId == walk.Id,
                "ordinary entry and explicit walking keep the authored destination");
        }
        var sound = await PreviewNavigation.AdvanceAsync(edition, opening, null, "Sonne la sirène.", () => null);
        Check.That(sound.State.Turns.Single().ActionId == alarm.Id, "a unique visible object can omit the current setting");
        foreach (var request in new[] { "Entrez dans la cour en voiture.", "Je vais à pied dans la cour nord.",
                     "Sonne la sirène rouge.", "Sonne la sirène si Ren part." })
            await Check.ThrowsAsync<InvalidOperationException>(
                () => PreviewNavigation.AdvanceAsync(edition, opening, null, request, () => null),
                "qualifiers and conditions cannot silently disappear");
        try
        {
            await PreviewNavigation.AdvanceAsync(edition, opening, null, "Je suis Ren.", () => null);
            throw new InvalidDataException("A potential introduction became an action.");
        }
        catch (ClarificationNeeded query)
        {
            Check.That(query.Options.SequenceEqual([follow.Label]) && query.Message.Contains("suivre") &&
                opening.State.Revision == 0, "the reader asks whether a first-person statement means following");
            var confirmed = await PreviewNavigation.AdvanceAsync(edition, opening, null, query.Options[0], () => null);
            Check.That(confirmed.State.Turns.Single().ActionId == follow.Id, "only confirmation follows Ren");
        }
        scene.Actions.AddRange([
            new() { Id = "other", Label = "Sonner la sirène de la gare", Requires = ["locked"] },
            new() { Id = "ride", Label = "Rouler dans la cour", To = walk.To, Requires = ["locked"] }
        ]);
        foreach (var request in new[] { "Sonne la sirène.", "Entre dans la cour." })
            Check.Throws<ClarificationNeeded>(() => ReaderIntentions.Complete(scene, opening.State, [walk, alarm], request),
                "competing locked actions prevent automatic selection");
        foreach (var french in new[] { false, true }) await CheckMeansAsync(french);
        Console.WriteLine("Passed French entry, explicit walking, visible objects, identity clarification and bilingual tool constraints.");
    }

    private static async Task CheckMeansAsync(bool french)
    {
        var book = IntentCorpus.Edition(french);
        var action = book.Scenes[0].Actions.Single(a => a.Id == "open-blue");
        action.Aliases.Add(french ? "Ouvrir le coffret bleu avec la clé" : "Open the blue box with the key");
        var edition = new PublishedBook(book, new(), "tools", new Dictionary<string, string>());
        var opening = PreviewNavigation.Open(edition, StoryEngine.Start(book));
        var request = french ? "J’ouvre le coffret bleu avec un tournevis." : "I open the blue box with a screwdriver.";
        try
        {
            await PreviewNavigation.AdvanceAsync(edition, opening, null, request, () => null);
            throw new InvalidDataException("An unsupported tool was discarded.");
        }
        catch (InvalidOperationException failure) when (failure is not ClarificationNeeded) { }
        var supported = french ? "J’ouvre le coffret bleu avec la clé." : "I open the blue box with the key.";
        var result = await PreviewNavigation.AdvanceAsync(edition, opening, null, supported, () => null);
        Check.That(result.State.Turns.Single().ActionId == action.Id && opening.State.Revision == 0,
            "an exact supported method still works after a refusal");
    }
}
