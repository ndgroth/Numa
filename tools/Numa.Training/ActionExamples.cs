using Numa.BookStudio;
using Numa.Checks;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Training;

internal sealed record ActionExample(string Split, string Language, PublishedBook Book, SavedRun Start,
    string Request, string? Expected)
{
    internal IReadOnlyList<StoryAction> Candidates =>
        StoryEngine.Available(Book.Book, Start.State);
}

internal static class ActionExamples
{
    internal static IReadOnlyList<ActionExample> Load(BookCatalog catalog)
    {
        var rows = new List<ActionExample>();
        foreach (var french in new[] { false, true })
        {
            var book = IntentCorpus.Edition(french);
            Add("train", new(book, new(), book.Id, new Dictionary<string, string>()), StoryEngine.Start(book),
                IntentCorpus.Prompts(french).Select(q => (french ? "fr" : "en", q.Input, q.Expected)).ToArray());
        }

        var gold = catalog.Current("gold-rush");
        var arrival = gold.StartReading("opening");
        var hall = StoryEngine.Apply(gold.Book, arrival, "open-gate");
        var path = StoryEngine.Apply(gold.Book, hall, "take-room");
        var charts = StoryEngine.Apply(gold.Book, path, "reach-thursday");
        var letter = StoryEngine.Apply(gold.Book, charts, "read-letter");
        Add("train", gold, arrival,
            ("en", "Unlock the side gate with its key", "open-gate"),
            ("fr", "Ouvrir le portail latéral avec la clé", "open-gate"),
            ("en", "Open the front gate with the key", null),
            ("fr", "Ne pas utiliser la clé du portail", null));
        Add("train", gold, hall,
            ("en", "Check the schedule for the cleaning", "read-round"),
            ("fr", "Consulter le planning du ménage", "read-round"),
            ("en", "Set his bag down in the room", "take-room"),
            ("fr", "Déposer le sac dans la chambre", "take-room"),
            ("en", "Dispose of the bag in the garden", null));
        Add("train", gold, charts,
            ("en", "Open the folded letter to see what it says", "read-letter"),
            ("fr", "Lire la lettre pliée", "read-letter"),
            ("en", "Put the letter in the bin", null));
        Add("validation", gold, letter,
            ("en", "Snap a photo of the note for myself", "photograph-letter"),
            ("en", "Look for the join in the charts", "try-map"),
            ("fr", "Tourner le globe sur son support", "turn-globe"),
            ("fr", "Chercher une couture dans les cartes", "try-map"),
            ("en", "Send the letter to the gardener", null),
            ("fr", "Lire la carte sans bouger le globe", null),
            ("en", "Don't disturb the charts", null));
        Add("validation", gold, path,
            ("en", "Go to Thursday's library appointment after the rounds", "reach-thursday"),
            ("fr", "Envoyer à Karla le message d’arrivée", "send-arrival"),
            ("en", "Call the library and cancel the visit", null),
            ("fr", "Couper moi-même l’eau de l’irrigation", null));
        Add("gold-rush", gold, arrival with { SceneId = "view-karla-reich-4" },
            ("en", "Look through the old photos again", "view-karla-reich-4-b"),
            ("fr", "Regarder de nouveau les photographies", "view-karla-reich-4-b"),
            ("en", "Delete those photographs", null),
            ("fr", "Demander à quelqu’un d’envoyer les photos", null));
        Add("gold-rush", gold, arrival with { SceneId = "view-karla-reich-6" },
            ("en", "Bring up the scarf", "view-karla-reich-6-a"),
            ("fr", "Observer la main qui descend", "view-karla-reich-6-b"),
            ("en", "Take the scarf away", null),
            ("fr", "Ne pas parler du foulard", null));
        Add("gold-rush", gold, gold.StartReading("away-dependent"),
            ("en", "Get some rest somewhere private", "rest-in-private"),
            ("fr", "Me reposer en privé", "rest-in-private"),
            ("en", "Use my phone to call the house", null),
            ("fr", "Mettre le rapport dans la boîte aux lettres", null));

        var war = catalog.Current("war-and-peace");
        Add("war-and-peace", war, war.StartReading("as-pierre-bezukhov"),
            ("en", "Cross over to Prince Andrei when I see him", "role.pierre-bezukhov.1.choice.1"),
            ("fr", "Traverser le salon vers le prince André", "role.pierre-bezukhov.1.choice.1"),
            ("en", "Stay by the little princess and make conversation", "role.pierre-bezukhov.1.choice.2"),
            ("fr", "Donner la lettre à la petite princesse", null),
            ("en", "Avoid the little princess", null));
        Add("war-and-peace", war, war.StartReading("as-andrei-bolkonsky"),
            ("en", "Let my rank answer for me", "role.andrei-bolkonsky.1.choice.1"),
            ("fr", "Me tourner vers Lise quand on évoque la campagne", "role.andrei-bolkonsky.1.choice.2"),
            ("en", "Turn towards Pierre at the mention of the country", null),
            ("fr", "Quitter la pièce avec Lise", null));

        var overlapping = rows.GroupBy(row => (row.Book.Book.Id, row.Start.State.SceneId))
            .Any(group => group.Select(row => row.Split).Distinct().Count() > 1);
        if (overlapping) throw new InvalidDataException("A benchmark scene appears in more than one split.");
        return rows;

        void Add(string split, PublishedBook book, Reading state, params (string Language, string Request, string? Expected)[] labels)
        {
            var start = PreviewNavigation.Open(book, state);
            foreach (var label in labels)
            {
                var row = new ActionExample(split, label.Language, book, start, label.Request, label.Expected);
                if (row.Expected is { } id && row.Candidates.All(action => action.Id != id))
                    throw new InvalidDataException($"Label {id} is ineligible in {state.SceneId}.");
                rows.Add(row);
            }
        }
    }
}
