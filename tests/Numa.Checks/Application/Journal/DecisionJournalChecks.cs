using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DecisionJournalChecks
{
    internal static async Task GoldRushAsync(ReaderLibrary reader, ReadingView opening, ReadingView current, ReadingView other)
    {
        var journal = reader.ReviewDecisions(current);
        var first = journal.Search("", true).Single(d => d.Turn == 1);
        var alternate = opening.Choices.Single(c => c.Id == "view-karla-reich-1-b");
        Check.That(first.Chapter == opening.Chapter && first.Viewpoint == current.History[1].Viewpoint &&
            first.Minutes == current.History[1].Minute - opening.History[0].Minute &&
            first.OtherSuggestions.Contains(alternate.Label) && !first.OtherSuggestions.Contains(first.Title) &&
            journal.Search(alternate.Label.ToUpperInvariant()).Contains(first) &&
            first.Consequences is [{ Turn: 4 }] && !reader.ReviewDecisions(other).Search("", true).Any(),
            "Karla's saved alternatives and actual chapter 30 consequence belong to the correct choice and path");
        Check.That(journal.Search("", chapter: 30).Single() is { Turn: 4, EarlierChoiceTurn: 1 } &&
            journal.Search(first.Title, chapter: 30).Single().EarlierChoice == new DecisionLink(1, first.Title) &&
            journal.Search(alternate.Label, true, first.Chapter, first.Viewpoint!, withAlternatives: true).Single() == first &&
            journal.Search("", mostConsequencesFirst: true).First() == first &&
            reader.ReviewDecisions(other).Search("").All(d => d.EarlierChoiceTurn == null),
            "Karla's decision is indexed at departure and the chapter 30 callback points back only on that path");
        var compared = await journal.CompareAsync(first.Turn, first.OtherSuggestions.ToList().IndexOf(alternate.Label));
        Check.That(journal.Trace(1).Steps is [{ Turn:1 },{ Turn:4,Chapter:30,FromTurn:1 }] &&
            reader.ReviewDecisions(other).Trace(1).Steps.Count == 1,
            "The journal traces Karla's choice to the chapter 30 decision only on the matching path.");
        Check.That(compared is { Complete: false, ThroughTurn: 3, DifferenceTurn: not null } &&
            compared.Summary.Contains("turn 4") && compared.Summary.Contains(current.History[4].Title),
            "Changing Karla's departure preserves the intervening choices and closes the later message.");
        var branch = await reader.ForkAsync(current.Id, first.RestartTurn);
        var revised = await reader.ChooseAsync(branch.Id, branch.Revision, alternate.Id, branch.SubmissionId);
        Check.That(branch.History.Count == 1 && branch.Id != current.Id && revised.History[1].Title == other.History[1].Title &&
            (await reader.GetAsync(current.Id)).Revision == current.Revision,
            "choosing differently restarts immediately before the recorded decision and leaves the original intact");
        Console.WriteLine("Passed Nika decision review, saved suggestions, linked consequences and restart.");
    }

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-decisions-");
        try
        {
            var book = SocialDynamicsChecks.Edition(23);
            book.Scenes[0].Actions.Add(new() { Id = "corridor", Label = "Find Tam in the corridor",
                Passage = "Tam steps outside.", To = "corridor" });
            book.Scenes.Add(new() { Id = "corridor", ViewpointId = "tam", ViewpointName = "Tam", Chapter = 2,
                Title = "A page", Location = "Corridor", Passage = "Tam opens the folder.",
                Actions = [new() { Id = "unfold", Label = "Unfold the page", Passage = "The sheet opens.", To = "stairs" }] });
            book.Scenes.Add(new() { Id = "stairs", ViewpointId = "tam", ViewpointName = "Tam", Chapter = 3,
                Title = "The stairs", Location = "Steps", Passage = "Tam is on the stairs.",
                Actions = [new() { Id = "fold", Label = "Fold the page", Passage = "The sheet folds.", To = "tam" }] });
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName, book);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, false);
            var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("decisions"), writer, menus);
            var start = await reader.StartAsync(book.Id);
            var switchPath = await reader.ForkAsync(start.Id, 0);
            var changed = await reader.CustomAsync(switchPath.Id, switchPath.Revision, "Follow Tam", switchPath.SubmissionId);
            Check.That(changed.History.Count == 2 && !reader.ReviewDecisions(changed).Search("").Any(),
                "a change of viewpoint does not replay the previous character's alternatives");
            var choice = start.Choices.First(c => c.Id is not ("follow" or "exit" or "corridor"));
            var run = await reader.ChooseAsync(start.Id, start.Revision, choice.Id, start.SubmissionId);
            var review = reader.ReviewDecisions(run);
            var first = review.Search("ori").Single();
            Check.That(first.Turn == 1 && first.RestartTurn == 0 && first.Title == choice.Label &&
                first.OtherSuggestions.SequenceEqual(start.Choices.Where(c => c.Id != choice.Id).Select(c => c.Label)) &&
                !review.Search("", true).Any() && !review.Search(SocialDynamicsChecks.Secret).Any(),
                "review uses the original menu and public choice labels without hidden character details");
            Check.Throws<InvalidOperationException>(() => reader.ReviewDecisions(run with { Id = Guid.NewGuid() }),
                "a snapshot from a different reading cannot supply decision history");
            var mixed = await reader.ForkAsync(run.Id, 1);
            foreach (var request in new[] { "Find Tam in the corridor", "Unfold the page", "Fold the page" })
                mixed = await reader.CustomAsync(mixed.Id, mixed.Revision, request, mixed.SubmissionId);
            var voices = reader.ReviewDecisions(mixed);
            Check.That(voices.Chapters.SequenceEqual([2, 3]) && voices.Viewpoints.SequenceEqual(["Ori", "Tam"]) &&
                voices.Search("page", chapter: 2, viewpoint: "Tam").Single().Turn == 3 &&
                !voices.Search("", chapter: 2, viewpoint: "Ori").Any() &&
                voices.Search("", viewpoint: "Ori", withAlternatives: true).Single().Turn == 1,
                "filters use the chapter and viewpoint at the start of the decision, even on arrival in another chapter");
            Check.That(voices.Search("", typed: false).Single().Turn == 1 &&
                voices.Search("", typed: true).Select(d => d.Turn).SequenceEqual([4, 3]),
                "input filters distinguish recorded typed actions, including authored choices submitted as text");
            var searchable = mixed.History.ToArray();
            searchable[3] = searchable[3] with { Title = "L’équipe — à quai" };
            Check.That(reader.ReviewDecisions(mixed with { History = searchable }).Search("l'equipe - a quai")
                .Single().Turn == 3, "decision searches match ordinary punctuation and unaccented input");
            var mismatched = mixed.History.ToArray();
            mismatched[4] = mismatched[4] with { EarlierChoiceTurn = 1 };
            var otherActor = reader.ReviewDecisions(mixed with { History = mismatched });
            Check.That(!otherActor.Search("", true).Any() && otherActor.Search("").First().EarlierChoiceTurn == null,
                "a stale link across viewpoints supplies neither a cause nor a later consequence");
            run = await reader.CustomAsync(run.Id, run.Revision, "wait 1 minute", run.SubmissionId);
            Check.That(reader.ReviewDecisions(run).Search("").Single().Turn == 1, "a passive wait is not a decision");
            for (int i = 0; i < 64; i++)
                run = await reader.CustomAsync(run.Id, run.Revision, "Count one minute", run.SubmissionId);
            var restored = await reader.GetAsync(run.Id);
            CheckRanking(reader, restored);
            var journal = reader.ReviewDecisions(restored);
            Check.That(journal.HasOlder && journal.Search("one minute").Count() == 64 &&
                journal.Search("one minute").All(d => d.Minutes == 1 && d.RestartTurn == d.Turn - 1),
                "a long journal starts with a bounded window and records time spent on each decision");
            journal.LoadOlder();
            journal.LoadOlder();
            Check.That(!journal.HasOlder && journal.Search("").Count() == 65 && journal.Search("").Last().Turn == 1,
                "including earlier decisions preserves order and never duplicates entries");
            var branch = await reader.ForkAsync(restored.Id, journal.Search("").First().RestartTurn);
            Check.That(reader.ReviewDecisions(branch).Search("").First().Turn == 65,
                "a new path uses story turns independently of its storage revision");

            await using var services = new ServiceCollection().AddLogging().AddSingleton(reader).BuildServiceProvider();
            await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
            await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var result = await renderer.RenderComponentAsync<JournalDecisions>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { [nameof(JournalDecisions.View)] = restored }));
                string html = result.ToHtmlString();
                Check.That(html.Contains("Include earlier turns") && html.Contains("1 min elapsed") &&
                    html.Contains("Turn 66") && !html.Contains("Turn 56") && !html.Contains(SocialDynamicsChecks.Secret) &&
                    html.Contains("With saved alternatives") && html.Contains("Most consequences first"),
                    "the journal renders only ten decision summaries per page");
                var multi = await renderer.RenderComponentAsync<JournalDecisions>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { [nameof(JournalDecisions.View)] = mixed }));
                html = multi.ToHtmlString();
                Check.That(html.Contains("All chapters") && html.Contains("All viewpoints") &&
                    html.Contains("Chapter 2") && html.Contains("Chapter 3") && !html.Contains(SocialDynamicsChecks.Secret),
                    "the journal offers only recorded chapter and viewpoint filters");
            });
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed decision journal filtering, elapsed time, private history, long paths and rendering.");
    }

    private static void CheckRanking(ReaderLibrary reader, ReadingView restored)
    {
        // Feed the bounded journal a timeline with links both inside and
        // outside its first window, plus a passive wait and invalid pointers.
        var cards = restored.History.ToArray();
        foreach (var (effect, cause) in new[] { (66, 1), (65, 3), (64, 3), (63, 4), (62, 5),
            (61, 61), (60, 67), (59, 2), (58, 1), (57, 1) })
            cards[effect] = cards[effect] with { EarlierChoiceTurn = cause };
        var journal = reader.ReviewDecisions(restored with { History = cards });
        Check.That(journal.OldestReviewedTurn == 3 && journal.Search("").First().EarlierChoiceTurn == 1 &&
            journal.Search("").Count(d => d.EarlierChoiceTurn.HasValue) == 7 &&
            journal.Search("", true, mostConsequencesFirst: true).Select(d => d.Turn).SequenceEqual([3, 5, 4]),
            "only earlier decisions supply links and equal counts stay in newest-first order");
        journal.LoadOlder();
        var sorted = journal.Search("", true, mostConsequencesFirst: true).ToArray();
        Check.That(sorted.Select(d => d.Turn).SequenceEqual([1, 3, 5, 4]) &&
            sorted[0].Consequences.Select(d => d.Turn).SequenceEqual([57, 58, 66]) && journal.Search("").First().Turn == 66,
            "an older cause can rise to first place without reordering its effects or the default view");
    }
}
