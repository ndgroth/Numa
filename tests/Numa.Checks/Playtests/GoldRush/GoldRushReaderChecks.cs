using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class GoldRushReaderChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        var book = catalog.Current(Program.NikaId);
        await ReaderProjectionChecks.RunAsync(catalog, book);

        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, true);
        const string request = "Pause to count the drops on the parked cars";
        const string rain = "Rain fell against the roof.";
        const string memory = "Three drops ran together on the glass.";
        const string countDrops = "Count the next three drops";
        var scenario = NikaPlaytest.Opening(book, NikaPlaytest.Karla);
        var opening = book.Scene(scenario.Scene);
        var detail = opening.Passage;
        int assessed = 0, proposed = 0, reviewed = 0;
        provider.Reply = (instruction, input) =>
        {
            if (instruction.Contains("Assess the feasibility of a proposed action", StringComparison.Ordinal) &&
                input.GetProperty("request").GetString() == request)
            {
                assessed++;
                Check.That(input.GetProperty("evidence").EnumerateArray().Any(line =>
                    line.GetString()!.Contains("a row of cars", StringComparison.Ordinal)),
                    "The feasibility check sees the cars in Karla's current passage.");
                return """{"local":true,"evidence":"a row of cars"}""";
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
                {"accepted":true,"objectChanges":[],"title":"By the cars","location":"Outside by the cars","passage":"{{rain}}",
                 "choices":[{"label":"{{countDrops}}","outcome":"{{memory}}"}]}
                """;
        };

        const string owner = "reader-a";
        var store = new MemoryStore();
        var reader = new ReaderLibrary(catalog, store, new TestIdentity(owner, registered: true), writer, menus);
        var run = await reader.StartAsync(book.Book.Id, scenario.Id);
        var preview = PreviewNavigation.Open(book, book.StartReading(scenario.Id));

        async Task Compare(string step)
        {
            var actual = (await store.GetAsync(owner, run.Id)).Save;
            var here = book.Scene(actual.State.SceneId);
            Check.That(actual.Moments[^1].Text == preview.Moments[^1].Text, $"Karla's prose agrees after {step}.");
            Check.That(actual.State.SceneId == preview.State.SceneId && actual.State.Minute == preview.State.Minute &&
                actual.State.Revision == preview.State.Revision, $"Karla's position and time agree after {step}.");
            // The reader and Studio allocate independent IDs for the same possessions.
            // Compare each item and preserve the association of every memory with it.
            var items = actual.State.PersonalItems.Zip(preview.State.PersonalItems).ToDictionary(p => p.First.Id, p => p.Second.Id);
            Check.That(actual.State.PersonalItems.Select(i => i with { Id = items[i.Id] }).SequenceEqual(preview.State.PersonalItems) &&
                actual.State.Facts.SequenceEqual(preview.State.Facts) &&
                actual.State.CharacterMemories.Select(m => m.ItemId is { } id ? m with { ItemId = items[id] } : m)
                    .SequenceEqual(preview.State.CharacterMemories),
                $"Karla's possessions, facts and memories agree after {step}.");
            var menu = preview.Moments[^1].Menu ?? [];
            Check.That(run.Choices.Count <= StoryEngine.MaximumSuggestions && run.Choices.SequenceEqual(menu),
                $"Karla's choices after {step}. Reader [{string.Join(", ", run.Choices.Select(c => c.Label))}], " +
                $"Studio [{string.Join(", ", menu.Select(c => c.Label))}].");
            var live = SoundFrame.FromReading(book, actual);
            var studio = SoundFrame.FromReading(book, preview);
            Check.That(live.VisibleFacts.SequenceEqual(studio.VisibleFacts) && live.Location == studio.Location &&
                live.Passage == studio.Passage && live.Outcome == studio.Outcome && live.Recent.SequenceEqual(studio.Recent) &&
                run.KnownFacts.Contains(detail) == FactVisibility.ForPrompt(book.Book, here, actual.State).Any(f => f.Label == detail),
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
            const string recall = "recall: Karla laughed";
            var before = run;
            await Type(recall);
            var replay = await reader.CustomAsync(before.Id, before.Revision, recall, before.SubmissionId);
            Check.That(run.Paragraphs.Contains(detail) == sent && replay.Revision == run.Revision &&
                replay.Paragraphs.SequenceEqual(run.Paragraphs) && run.Minute == before.Minute &&
                run.KnownFacts.SequenceEqual(before.KnownFacts), "Recall follows this branch and a retry costs no story time.");
        }

        await Compare("opening");
        Check.That(run is { Chapter: 1, Viewpoint.Name: NikaPlaytest.Karla } && !run.KnownFacts.Contains(detail),
            "Karla starts without the optional memory.");
        await Choose(run.Choices.Single(c => c.Label == "Look again at this detail").Id);
        var paused = preview;
        var forkTurn = run.History.Count - 1;
        var keep = run.Choices.Single(c => c.Label == "Keep this detail in mind and continue");
        await Choose(keep.Id);
        var callback = book.Scene(preview.State.SceneId).Actions.Single(a => a.Passage == detail && a.Requires.Count > 0);
        Check.That(run.Choices.Any(c => c.Id == callback.Id), "Karla earned the later callback.");
        await Recall(true);
        Check.That(PlaytestTurn.Recent(book, preview).Last() is { Minutes: 0, Typed: true },
            "Karla's typed recall costs no time in the playtest log.");
        await Choose(callback.Id);
        Check.That(preview.Moments[^1].Text.Contains(detail, StringComparison.Ordinal) && run.Choices.All(c => c.Id != callback.Id),
            "The authored encounter is recalled exactly once.");
        var onward = run.ContinueReading!.Id;
        run = await reader.ChooseAsync(run.Id, run.Revision, onward, run.SubmissionId);
        preview = await PreviewNavigation.AdvanceAsync(book, preview, onward, null, () => writer);
        await Compare("arrival by the cars");
        var site = preview.State.SceneId;
        Check.That(run.Chapter == 8 && book.Scene(site).Passage.Contains("a row of cars"),
            "The side scene starts beside the cars in Karla's current passage.");

        Check.That(PassageSafety.Allows(book.Book, book.Scene(site), preview.State, countDrops),
            "The side-scene choice uses only wording available to Karla.");
        try { await Type(request); }
        catch (InvalidOperationException failure)
        {
            throw new InvalidOperationException($"Karla's side scene failed after {assessed} feasibility checks, " +
                $"{proposed} drafts and {reviewed} continuity checks.", failure);
        }
        Check.That(proposed >= 2 && reviewed == 2 && preview.Moments[^1].Detour != null && run.SceneTitle == "By the cars" &&
            SoundDirector.Local(SoundFrame.FromReading(book, preview)).Ambient == "rain",
            "Both surfaces enter a reviewed side scene with its own sound.");
        await Choose(run.Choices.Single(choice => choice.Label == countDrops).Id);
        await Type("return");
        run = await reader.GetAsync(run.Id);
        Check.That(preview.State.SceneId == site && preview.Moments[^1].Detour == null &&
            run.KnownFacts.Contains(memory) && run.KnownFacts.Contains(detail),
            "Returning restores the original decision and preserves both the observation and the earlier memory.");
        var original = run;
        run = await reader.ForkAsync(original.Id, forkTurn);
        preview = paused;
        var skip = run.ContinueReading!.Id;
        run = await reader.ChooseAsync(run.Id, run.Revision, skip, run.SubmissionId);
        preview = await PreviewNavigation.AdvanceAsync(book, preview, skip, null, () => writer);
        await Compare("skipping the memory");
        await Recall(false);
        Check.That(run.Chapter == 5 && !run.Choices.Any(c => c.Id == callback.Id) &&
            !run.KnownFacts.Contains(memory) && !run.KnownFacts.Contains(detail),
            "The other branch has neither the earlier encounter memory nor the later detour.");
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.ChooseAsync(run.Id, run.Revision, callback.Id, run.SubmissionId),
            "A stale action copied from another reading cannot recover an unearned memory.");
        await Check.ThrowsAsync<InvalidOperationException>(() => PreviewNavigation.AdvanceAsync(book, preview, callback.Id, null, () => writer),
            "Studio rejects the same unavailable action.");
        var reopened = await reader.GetAsync(original.Id);
        Check.That(reopened.Paragraphs.SequenceEqual(original.Paragraphs) && reopened.KnownFacts.Contains(memory) &&
            reopened.KnownFacts.Contains(detail), "The fork leaves the first reading intact.");
        Console.WriteLine("Passed Nika through the reader and Studio, including Karla's memory, recall, audio and forked detour.");
    }
}
