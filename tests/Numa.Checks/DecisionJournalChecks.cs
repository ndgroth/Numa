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
        var branch = await reader.ForkAsync(current.Id, first.RestartTurn);
        var revised = await reader.ChooseAsync(branch.Id, branch.Revision, alternate.Id, branch.SubmissionId);
        Check.That(branch.History.Count == 1 && branch.Id != current.Id && revised.History[1].Title == other.History[1].Title &&
            (await reader.GetAsync(current.Id)).Revision == current.Revision,
            "choosing differently restarts immediately before the recorded decision and leaves the original intact");
        Console.WriteLine("Passed Gold Rush decision review, saved suggestions, linked consequences and restart.");
    }

    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-decisions-");
        try
        {
            var book = SocialDynamicsChecks.Edition(23);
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
            var choice = start.Choices.First(c => c.Id is not ("follow" or "exit"));
            var run = await reader.ChooseAsync(start.Id, start.Revision, choice.Id, start.SubmissionId);
            var review = reader.ReviewDecisions(run);
            var first = review.Search("ori").Single();
            Check.That(first.Turn == 1 && first.RestartTurn == 0 && first.Title == choice.Label &&
                first.OtherSuggestions.SequenceEqual(start.Choices.Where(c => c.Id != choice.Id).Select(c => c.Label)) &&
                !review.Search("", true).Any() && !review.Search(SocialDynamicsChecks.Secret).Any(),
                "review uses the original menu and public choice labels without hidden character details");
            Check.Throws<InvalidOperationException>(() => reader.ReviewDecisions(run with { Id = Guid.NewGuid() }),
                "a snapshot from a different reading cannot supply decision history");
            run = await reader.CustomAsync(run.Id, run.Revision, "wait 1 minute", run.SubmissionId);
            Check.That(reader.ReviewDecisions(run).Search("").Single().Turn == 1, "a passive wait is not a decision");
            for (int i = 0; i < 64; i++)
                run = await reader.CustomAsync(run.Id, run.Revision, "Count one minute", run.SubmissionId);
            var restored = await reader.GetAsync(run.Id);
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
                    html.Contains("Turn 66") && !html.Contains("Turn 56") && !html.Contains(SocialDynamicsChecks.Secret),
                    "the journal renders only ten decision summaries per page");
            });
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed decision journal filtering, elapsed time, private history, long paths and rendering.");
    }
}
