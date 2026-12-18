using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class InputModeChecks
{
    internal static async Task RunAsync()
    {
        foreach (var french in new[] { false, true })
        {
            var book = IntentCorpus.Edition(french);
            var edition = new PublishedBook(book, new(), "example", new Dictionary<string, string>());
            var start = PreviewNavigation.Open(edition, StoryEngine.Start(book));
            var before = JsonSerializer.Serialize(start);
            var menu = start.Moments[^1].Menu!;
            var index = menu.FindIndex(c => c.Id == "walk");
            var card = menu[index];
            var spoken = ReaderActions.SpokenChoice(menu, index, card.Label);
            Check.That(spoken == card && ReaderActions.SpokenChoice(menu, index, "Another choice") is null &&
                ReaderActions.SpokenChoice(menu, (index + 1) % menu.Count, card.Label) is null &&
                ReaderActions.SpokenChoice(menu, -1, card.Label) is null,
                "Voice read-back must still match the displayed position and wording.");

            using var provider = new ProviderStub
            {
                Reply = (_, input) =>
                {
                    var choice = input.GetProperty("choices").EnumerateArray()
                        .Single(c => c.GetProperty("label").GetString() == card.Label);
                    return JsonSerializer.Serialize(new { action = choice.GetProperty("id").GetString() });
                }
            };
            using var http = new HttpClient(provider);
            var (writer, _) = ProviderStub.Services(http, true);
            string approved;
            try
            {
                await PreviewNavigation.AdvanceAsync(edition, start, null,
                    french ? "Un peu d'air frais me ferait du bien." : "A breath of fresh air would do me good.", () => writer);
                throw new InvalidOperationException("The provider cannot authorize the walk.");
            }
            catch (ClarificationNeeded question)
            {
                approved = question.Options.Single();
            }
            Check.That(provider.Calls == 1 && approved == card.Label && before == JsonSerializer.Serialize(start),
                "The proposed action requires explicit confirmation and leaves the original reading untouched.");

            Task<SavedRun> Submit(string? id, string? text) =>
                PreviewNavigation.AdvanceAsync(edition, start, id, text, () => null);
            var clicked = await Submit(card.Id, null);
            var typed = await Submit(null, card.Label);
            var dictated = await Submit(spoken!.Id, null);
            var confirmed = await Submit(null, approved);
            foreach (var run in new[] { clicked, typed, dictated, confirmed })
                Check.That(run.State.SceneId == "yard" && run.State.Turns.Single().ActionId == card.Id &&
                    run.State.Minute == clicked.State.Minute && run.State.Facts.SequenceEqual(clicked.State.Facts) &&
                    run.State.PersonalItems.SequenceEqual(clicked.State.PersonalItems) &&
                    run.Moments[^1].Text == clicked.Moments[^1].Text,
                    "All input modes apply exactly one identical resolved outcome.");
            await Check.ThrowsAsync<InvalidOperationException>(
                () => PreviewNavigation.AdvanceAsync(edition, clicked, card.Id, null, () => null),
                "A previously read-back choice cannot run again after its scene has ended.");
        }
        Console.WriteLine("Passed bilingual click, typing, voice read-back and confirmed provider proposals.");
    }
}
