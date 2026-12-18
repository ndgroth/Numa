using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class FrenchReferenceChecks
{
    internal static async Task RunAsync()
    {
        var book = UnseenIntentHarbour.Edition(true);
        var room = book.Scenes[0];
        const string motive = "Ada prépare son départ clandestin";
        book.Characters.Add(new() { Id = "ada", Name = "Ada", ViewpointTraits = [motive] });
        room.Actions.Add(new() { Id = "secret", Label = "Examiner pourquoi " + motive,
            Aliases = ["Examiner le dossier"], Passage = "Je referme le dossier." });
        room.Actions.Add(new() { Id = "third", Label = "Lire la lettre du médecin",
            Requires = ["seen-east"], Passage = "Une invitation." });
        var edition = new PublishedBook(book, new(), "references", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(edition, StoryEngine.Start(book));
        var snapshot = JsonSerializer.SerializeToUtf8Bytes(start);
        var available = StoryEngine.MenuPool(book,start.State);

        async Task Ask(string input, params string[] expected)
        {
            try { await PreviewNavigation.AdvanceAsync(edition,start,null,input,() => null); }
            catch (ClarificationNeeded query)
            {
                var ids = query.Options.Select(o => StoryEngine.MatchAction(available,o)).ToArray();
                Check.That(ids.Length is > 0 and <= StoryEngine.MaximumSuggestions &&
                    (expected.Length > 0 ? ids.SequenceEqual(expected) : ids.All(id =>
                        id != null && available.Single(a => a.Id == id).Label.StartsWith("Lire "))) &&
                    !query.Options.Any(o => o.Contains(motive)),
                    $"Incorrect clarification for {input} ({string.Join(", ",ids)})");
                return;
            }
            throw new InvalidDataException($"The reader acted before confirmation for {input}");
        }

        await Ask("Je veux le lire.");
        await Ask("J’aimerais l’examiner.", "seal", "compass", "ticket");
        await Ask("Je voudrais la suivre.", "follow-ada", "follow-nina");
        await Ask("Je lis l’une des lettres.", "pilot", "captain");
        await Ask("Suis l’une des deux.", "follow-ada", "follow-nina");
        await Ask("Ouvrir l’un des volets.", "east", "west");
        await Ask("Celui de l’ouest, s’il vous plaît.", "west");
        await Ask("Lire la table des marées, non, je voulais dire lire le bulletin météo.", "weather");
        await Ask("Quelle lettre dois-je lire, celle du capitaine ou celle du pilote ?", "captain", "pilot");
        await Ask("Dois-je suivre Nina ou Ada ?", "follow-nina", "follow-ada");
        await Ask("Ouvre le volet ouest ou le volet est.", "west", "east");
        foreach (var request in new[] { "Dois-je suivre Nina ou Nina ?", "Dois-je suivre Ada ou Nina si elle part ?",
            "Quelle lettre dois-je lire, celle du médecin ou celle du pilote ?",
            "Ouvrir le volet ouest ou le volet est avec une pince.",
            "Lire le bulletin météo, non, je voulais dire examiner le dossier." })
        {
            try { await PreviewNavigation.AdvanceAsync(edition,start,null,request,() => null); }
            catch (InvalidOperationException failure) when (failure is not ClarificationNeeded &&
                !failure.Message.Contains(motive,StringComparison.OrdinalIgnoreCase)) { continue; }
            throw new InvalidDataException($"A repeated, conditional, gated or private option was accepted for {request}");
        }
        Check.That(snapshot.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(start)),
            "clarifying references preserves the original state and passage");
        var unlocked = await PreviewNavigation.AdvanceAsync(edition,start,"east",null,() => null);
        try { await PreviewNavigation.AdvanceAsync(edition,unlocked,null,"Je lis l’une des lettres.",() => null); }
        catch (ClarificationNeeded query) when (query.Options.Contains("Lire la lettre du médecin"))
        {
            var confirmed = await PreviewNavigation.AdvanceAsync(edition,unlocked,null,"Lire la lettre du médecin",() => null);
            Check.That(confirmed.State.Turns[^1].ActionId == "third", "confirmation resolves against the new public pool");
            Console.WriteLine("Passed French pronouns, groups, directions, revised choices and shared verbs.");
            return;
        }
        throw new InvalidDataException("A new public option was missing after the action unlocked it.");
    }
}
