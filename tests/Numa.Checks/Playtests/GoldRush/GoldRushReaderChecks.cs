using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class GoldRushReaderChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        var book = catalog.Current("gold-rush");
        await ReaderProjectionChecks.RunAsync(catalog, book);

        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, true);
        const string request = "Pause to count the drops against the window";
        const string rain = "Rain fell against the roof.";
        const string memory = "Three drops ran together on the glass.";
        const string countDrops = "Count the next three drops";
        const string callback = "view-karla-reich-4-recall";
        const string scenario = "as-karla-reich";
        var joke = book.Book.Facts.Single(f => f.Id == "karla-departure-joke").Label;
        int assessed = 0, proposed = 0, reviewed = 0;
        provider.Reply = (instruction, input) =>
        {
            if (instruction.Contains("Assess the feasibility of a proposed action", StringComparison.Ordinal) &&
                input.GetProperty("request").GetString() == request)
            {
                assessed++;
                Check.That(input.GetProperty("evidence").EnumerateArray().Any(line =>
                    line.GetString()!.Contains("a window over the yard", StringComparison.Ordinal)),
                    "The feasibility check sees the window in Karla's current passage.");
                return """{"local":true,"evidence":"a window over the yard"}""";
            }
            if (instruction.Contains("Check continuity of a proposed side scene", StringComparison.Ordinal))
            {
                reviewed++;
                return """{"opening":true,"choices":[true]}""";
            }
            if (!instruction.Contains("optional side scene", StringComparison.Ordinal) ||
                !input.TryGetProperty("request", out var text) || text.GetString() != request) return "{}";
            proposed++;
            return $$"""
                {"accepted":true,"objectChanges":[],"title":"At the window","location":"The room over the yard","passage":"{{rain}}",
                 "choices":[{"label":"{{countDrops}}","outcome":"{{memory}}"}]}
                """;
        };

        const string owner = "reader-a";
        var store = new MemoryStore();
        var reader = new ReaderLibrary(catalog, store, new TestIdentity(owner, registered: true), writer, menus);
        var run = await reader.StartAsync(book.Book.Id, scenario);
        var preview = PreviewNavigation.Open(book, book.StartReading(scenario));

        async Task Compare(string step)
        {
            var actual = (await store.GetAsync(owner, run.Id)).Save;
            var here = book.Scene(actual.State.SceneId);
            Check.That(actual.Moments[^1].Text == preview.Moments[^1].Text &&
                actual.State.SceneId == preview.State.SceneId && actual.State.Minute == preview.State.Minute &&
                actual.State.Revision == preview.State.Revision &&
                actual.State.Facts.SequenceEqual(preview.State.Facts) &&
                actual.State.CharacterMemories.SequenceEqual(preview.State.CharacterMemories) &&
                run.Choices.Count <= StoryEngine.MaximumSuggestions &&
                run.Choices.SequenceEqual(preview.Moments[^1].Menu ?? []),
                $"Reader and Studio agree on Karla's prose, state and decisions after {step}.");
            var live = SoundFrame.FromReading(book, actual);
            var studio = SoundFrame.FromReading(book, preview);
            Check.That(live.VisibleFacts.SequenceEqual(studio.VisibleFacts) && live.Location == studio.Location &&
                live.Passage == studio.Passage && live.Outcome == studio.Outcome && live.Recent.SequenceEqual(studio.Recent) &&
                run.KnownFacts.Contains(joke) == FactVisibility.ForPrompt(book.Book, here, actual.State).Any(f => f.Label == joke),
                $"Karla's sound and visible evidence agree on both surfaces after {step}.");
        }

        async Task Choose(string id)
        {
            Check.That(run.Choices.Any(c => c.Id == id), $"The reader can choose {id}.");
            run = await reader.ChooseAsync(run.Id, run.Revision, id, run.SubmissionId);
            preview = await PreviewNavigation.AdvanceAsync(book, preview, id, null, () => writer);
            await Compare(id);
        }

        async Task Type(string text)
        {
            run = await reader.CustomAsync(run.Id, run.Revision, text, run.SubmissionId);
            preview = await PreviewNavigation.AdvanceAsync(book, preview, null, text, () => writer);
            await Compare(text);
        }

        async Task Recall(bool sent)
        {
            const string recall = "recall: the joke about the house";
            var before = run;
            await Type(recall);
            var replay = await reader.CustomAsync(before.Id, before.Revision, recall, before.SubmissionId);
            Check.That(run.Paragraphs.Contains(joke) == sent && replay.Revision == run.Revision &&
                replay.Paragraphs.SequenceEqual(run.Paragraphs) && run.Minute == before.Minute &&
                run.KnownFacts.SequenceEqual(before.KnownFacts), "Recall follows this branch and a retry costs no story time.");
        }

        await Compare("departure");
        Check.That(run is { Chapter: 1, Viewpoint.Name: "Karla Reich" } && !run.KnownFacts.Contains(joke),
            "Karla opens in the departure lounge before sending a message.");
        var departureOptions = run.Choices.Where(c => c.Id != "view-karla-reich-1-a").Select(c => c.Label).ToArray();
        await Choose("view-karla-reich-1-a");
        var firstTurn = PlaytestTurn.Recent(book, preview).Single();
        Check.That(firstTurn.Number == 1 && firstTurn.Minutes == preview.Moments[1].Minute - preview.Moments[0].Minute &&
            departureOptions.Length > 0 && firstTurn.OtherSuggestions.SequenceEqual(departureOptions),
            "Studio preserves the actual departure options in order, without the chosen action.");
        await Recall(true);
        Check.That(PlaytestTurn.Recent(book, preview).Last() is { Number: 2, Minutes: 0, Typed: true },
            "Karla's typed recall costs no time in the playtest log.");
        await Choose("view-karla-reich-2-a");
        var room = preview.State.SceneId;
        Check.That(run.Chapter == 22 && run.Location == "The room over the yard", "The window belongs to Karla's current scene.");

        Check.That(PassageSafety.Allows(book.Book, book.Scene(room), preview.State, countDrops),
            "The side-scene choice uses only wording available to Karla.");
        try { await Type(request); }
        catch (InvalidOperationException failure)
        {
            throw new InvalidOperationException($"Karla's side scene failed after {assessed} feasibility checks, " +
                $"{proposed} drafts and {reviewed} continuity checks.", failure);
        }
        Check.That(proposed >= 2 && reviewed == 2 && preview.Moments[^1].Detour != null && run.SceneTitle == "At the window" &&
            SoundDirector.Local(SoundFrame.FromReading(book, preview)).Ambient == "rain",
            "Both surfaces enter a reviewed side scene with its own sound.");
        await Choose(run.Choices.Single(choice => choice.Label == countDrops).Id);
        await Type("return");
        run = await reader.GetAsync(run.Id);
        Check.That(preview.State.SceneId == room && preview.Moments[^1].Detour == null &&
            run.KnownFacts.Contains(memory) && run.KnownFacts.Contains(joke),
            "Returning restores the hotel decision and preserves both the observation and the earlier message.");
        await Choose("view-karla-reich-3-a");
        Check.That(run.Chapter == 30 && run.Choices.Any(c => c.Id == callback),
            "The airport message remains available after the side scene.");
        var reply = book.Scene(preview.State.SceneId).Actions.Single(a => a.Id == callback).Passage;
        await Choose(callback);
        var original = run;
        Check.That(run.Chapter == 31 && preview.Moments[^1].Text.Contains(reply, StringComparison.Ordinal),
            "Reading the saved message produces its authored reply and continues the route.");

        run = await reader.ForkAsync(original.Id, 0);
        preview = PreviewNavigation.Open(book, book.StartReading(scenario));
        await Choose("view-karla-reich-1-b");
        await Recall(false);
        await Choose("view-karla-reich-2-a");
        await Choose("view-karla-reich-3-a");
        Check.That(run.Chapter == 30 && !run.Choices.Any(c => c.Id == callback) &&
            !run.KnownFacts.Contains(memory) && !run.KnownFacts.Contains(joke),
            "Requesting a photograph keeps the fork free of the joke and the other reading's detour.");
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.ChooseAsync(run.Id, run.Revision, callback, run.SubmissionId),
            "A stale action copied from another reading cannot recover an unsent message.");
        await Check.ThrowsAsync<InvalidOperationException>(() => PreviewNavigation.AdvanceAsync(book, preview, callback, null, () => writer),
            "Studio rejects the same unavailable action.");
        var reopened = await reader.GetAsync(original.Id);
        Check.That(reopened.Paragraphs.SequenceEqual(original.Paragraphs) && reopened.KnownFacts.Contains(memory) &&
            reopened.KnownFacts.Contains(joke), "The fork leaves the first reading intact.");
        Console.WriteLine("Passed Gold Rush through the reader and Studio, including Karla's message, recall, audio and forked detour.");
    }
}
