using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DecisionComparisonChecks
{
    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-comparison-");
        try
        {
            var book = Canal();
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName, book);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, true);
            var store = new MemoryStore();
            var reader = new ReaderLibrary(catalog, store, new TestIdentity("canal-reader"), writer, menus);
            var opening = await reader.StartAsync(book.Id);
            int Index(DecisionJournal journal, string action) => journal.Search("").Single(d => d.Turn == 1)
                .OtherSuggestions.ToList().IndexOf(opening.Choices.Single(c => c.Id == action).Label);
            Task<ReadingView> Pick(ReadingView view, string action) =>
                reader.ChooseAsync(view.Id, view.Revision, action, view.SubmissionId);
            var dock = await Pick(await Pick(opening, "listen"), "cross");
            var journal = reader.ReviewDecisions(dock);
            var unopened = await journal.CompareAsync(1, Index(journal, "signal"));
            Check.That(unopened is { Complete: true, ThroughTurn: 2 } &&
                !unopened.Changes.Any(c => c.Contains("Turn 2")),
                "The current passage and suggestions cannot reveal a hypothetical arrival.");

            var end = await Pick(dock, "leave");
            var restored = await reader.GetAsync(end.Id);
            journal = reader.ReviewDecisions(restored);
            var snapshot = restored.Snapshot!.Save;
            var before = JsonSerializer.Serialize(snapshot);
            var calls = provider.Calls;
            var changed = await journal.CompareAsync(1, Index(journal, "signal"));
            var hidden = await journal.CompareAsync(1, Index(journal, "rest"));
            Check.That(changed is { Complete: true, ThroughTurn: 3, DifferenceTurn: 1 } &&
                changed.Changes.Any(c => c.Contains("Turn 2") && c.Contains("passage")),
                "After a reload, a shared action yields a different completed passage.");
            Check.That(hidden is { Complete: true, ThroughTurn: 3, DifferenceTurn: null, Changes.Count: 0 },
                "An unseen event and a different immediate reply are not visible later consequences.");
            var report = JsonSerializer.Serialize(new[] { changed, hidden });
            Check.That(!report.Contains("unobserved") && !report.Contains("keeper") && !report.Contains("lantern"),
                "Neither private facts nor unplayed passage text enter a comparison.");
            await Check.ThrowsAsync<OperationCanceledException>(() => journal.CompareAsync(1, 0, new(true)),
                "Cancellation stops comparison before replay.");
            Check.That(!(await journal.CompareAsync(1, -1)).Complete && !(await journal.CompareAsync(99, 0)).Complete,
                "Stale choices cannot select a different alternative.");
            var moments = snapshot.Moments.ToList();
            moments[1] = moments[1] with { Text = "A different saved outcome." };
            var stale = reader.ReviewDecisions(restored with
                { Snapshot = restored.Snapshot with { Save = snapshot with { Moments = moments } } });
            Check.That(await stale.CompareAsync(1, Index(journal, "signal")) is
                { Complete: false, ThroughTurn: 0, DifferenceTurn: null, Changes.Count: 0 },
                "A mismatching control cannot establish a changed consequence.");
            Check.That(before == JsonSerializer.Serialize(snapshot) && provider.Calls == calls &&
                (await reader.RunsAsync()).Count == 1 && (await reader.GetAsync(end.Id)).Revision == end.Revision,
                "Replaying an alternative keeps the reading, shelf and provider untouched.");

            var fork = await reader.ForkAsync(restored.Id, 0);
            var lit = await Pick(await Pick(fork, "signal"), "cross");
            Check.That(reader.ReviewDecisions(lit).Trace(1).Steps.Count == 1,
                "The revised arrival remains unseen while its passage is current.");
            Check.That(lit.Choices.Count == StoryEngine.MaximumSuggestions && lit.Choices.All(c => c.Id != "leave"),
                "The matched departure remained possible even after the four new suggestions displaced it.");
            var signed = await Pick(lit, "sign");
            var forkJournal = reader.ReviewDecisions(await reader.GetAsync(signed.Id));
            Check.That(forkJournal.Trace(1).Steps is [{ Turn:1 },{ Turn:2,FromTurn:1 },{ Turn:3,FromTurn:1 }] &&
                forkJournal.Trace(2).Steps.Count == 2,
                "A revised arrival and a later permitted decision can share a cause without causing each other.");
            var blocked = await forkJournal.CompareAsync(1, Index(forkJournal, "listen"));
            Check.That(blocked is { Complete: false, ThroughTurn: 2 } && blocked.Summary.Contains("turn 3") &&
                blocked.Summary.Contains(signed.History[3].Title) && !blocked.Summary.Contains("lantern"),
                "A later decision that is no longer possible is named from the real journal.");

            var longRun = await Pick(await reader.ForkAsync(restored.Id, 0), "listen");
            for (int i = 0; i < 128; i++) longRun = await Pick(longRun, "drift");
            var longJournal = reader.ReviewDecisions(await reader.GetAsync(longRun.Id));
            while (longJournal.HasOlder) longJournal.LoadOlder();
            var limited = await longJournal.CompareAsync(1, Index(longJournal, "rest"));
            Check.That(limited is { Complete: false, ThroughTurn: 128, DifferenceTurn: null } &&
                limited.Summary.Contains("limit"), "The comparison budget cannot certify the unchecked suffix.");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed offline decision replay, disclosure, unavailable actions and stale outcomes.");
    }

    private static BookEdition Canal() => new()
    {
        Id = "canal", Edition = "1.0", Title = "The crossing", Author = "Fixture", Description = "A late arrival.",
        FormatVersion = 12, Cover = "cover.png", StartScene = "boat", IncidentalPolicy = new(),
        NarrativeStyle = new() { Tense = "Present", Perspective = "First person", Tone = "Plain" },
        Facts =
        [
            new() { Id = "lit", Kind = "event", Label = "I lit the lantern.", ReaderVisible = true },
            new() { Id = "unobserved", Kind = "event", Label = "An unobserved visitor left.", ReaderVisible = false }
        ],
        Scenes =
        [
            new() { Id = "boat", Title = "Dusk", Location = "Canal", Chapter = 1, ViewpointName = "Jo",
                Passage = "The dock is across the water.", Actions =
                [
                    new() { Id = "listen", Label = "Listen to the water", Passage = "Water laps.", To = "lock", Add = ["unobserved"] },
                    new() { Id = "signal", Label = "Light the lantern", Passage = "The wick burns.", To = "lock", Add = ["lit"] },
                    new() { Id = "rest", Label = "Rest my arms", Passage = "I sit down.", To = "lock" }
                ] },
            new() { Id = "lock", Title = "The lock", Location = "Canal", Chapter = 2, ViewpointName = "Jo",
                Passage = "The lock opens.", Actions =
                [
                    new() { Id = "cross", Label = "Cross the canal", Passage = "I row.", To = "dock" },
                    new() { Id = "drift", Label = "Drift a minute", Passage = "The boat drifts.", Minutes = 1 }
                ] },
            new() { Id = "dock", Title = "Arrival", Location = "Dock", Chapter = 3, ViewpointName = "Jo",
                Passage = "The desk is empty.",
                Arrivals = [new() { Requires = ["lit"], Passage = "The keeper offers me a pen." }],
                Actions =
                [
                    new() { Id = "sign", Label = "Sign the register", Passage = "I write down my name.", To = "home", Requires = ["lit"] },
                    new() { Id = "stamp", Label = "Ask for a stamp", Passage = "I take the stamp.", To = "home", Requires = ["lit"] },
                    new() { Id = "key", Label = "Collect the key", Passage = "I pocket the key.", To = "home", Requires = ["lit"] },
                    new() { Id = "return", Label = "Return the lamp", Passage = "I set it down.", To = "home", Requires = ["lit"] },
                    new() { Id = "leave", Label = "Go home", Passage = "I leave the dock.", To = "home" }
                ] },
            new() { Id = "home", Title = "Home", Location = "House", Chapter = 4, ViewpointName = "Jo",
                Passage = "I close my door.", Ending = true }
        ]
    };
}
