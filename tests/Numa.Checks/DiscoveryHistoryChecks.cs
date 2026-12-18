using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DiscoveryHistoryChecks
{
    internal static async Task RunAsync()
    {
        await SavedEvidence();
        const int current = 41;
        var turns = Enumerable.Range(0, current + 1);
        var visits = turns.Where(t => t != 3).Select(t => new RecordedVisit(t,
            t == 4 ? "Old quay" : "Inlet", t / 9 + 1, "Tide", t)).ToArray();
        var notes = new ViewpointNotes(visits, [], visits.Select(v =>
            new ReadingNote($"Signal number {v.Turn}.", v.Turn)).ToArray(), [], [], [], [], [], [])
        {
            Accounts = [
                new(new("the gate", "The gate is shut.", 4, false, true, false, "Rae"), 4),
                new(new("the gate", "The gate is open.", 5, true, true, false, null), 5),
                new(new("the tide", "The tide was high.", 1, true, false, true, null), 1)],
            ToAnswer = [new("When is the crossing?", 3, "Kit")],
            OtherObservations = ["The clock has stopped.", "The gate is open."]
        };
        var passages = turns.Select(t => new Lazy<IReadOnlyList<PassageBlock>>(() => t switch
        {
            3 or current => throw new InvalidOperationException("Decoded an uncut or unrelated visit."),
            4 => [new("Rae pointed at the gate.", 0)],
            _ => []
        })).ToArray();
        var view = new ReadingView(Guid.NewGuid(), current, "tide", "Tide", "Pier", "Inlet", 5, 41, null, false,
            [], [], [], turns.Select(i => new HistoryCard(i, "Tide", "Hidden transition", i)).ToArray(), [], [])
        {
            Notes = new(() => notes), Passages = passages,
            SourceSegments = [new([new("The horn sounds.", 0)], 2, []), new([new("Unseen signal.", 3)], null, [])]
        };
        var history = new DiscoveryHistory(view, 1, 4);
        Check.That(new DiscoveryHistory(view, 0, int.MaxValue).Search("").Count() == 0 &&
            !new DiscoveryHistory(view, -1, 0).Search("").Any() &&
            history.Search("gate", conflicts: true).Select(e => e.Visit?.Turn).SequenceEqual([5,4]) &&
            history.Search(" RaE ", DiscoveryKind.Report).Single().Visit?.Location == "Old quay" &&
            history.Search("old QUAY").Count() == 2 && history.Search("", stale: true).Single().Topic == "the tide" &&
            history.Search("", DiscoveryKind.Firsthand).Count() == 2 &&
            history.Search("", DiscoveryKind.Learned).Last().Visit?.Turn == 0 &&
            history.Search("", DiscoveryKind.Observation).Single().Visit == null &&
            !passages.Any(p => p.IsValueCreated), "discovery filtering reaches older visits without reading any prose");
        var first = history.Search("").First();
        var report = history.Search("Rae").Single();
        Check.That(history.Passage(first).Single().Text == "The horn sounds." &&
            history.Passage(report).Single().Text.Contains("pointed") &&
            history.Passage(report with { Visit = visits[0] }).Count == 0 &&
            history.Passage(history.Search("Kit").Single()).Count == 0 &&
            passages.Count(p => p.IsValueCreated) == 1, "only the requested character visit opens, through the last seen paragraph");

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<ReaderDiscoveries>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ReaderDiscoveries.View)] = view,
                    [nameof(ReaderDiscoveries.Segment)] = 1, [nameof(ReaderDiscoveries.SeenThrough)] = 4 }));
            var html = result.ToHtmlString();
            Check.That(html.Contains("Search discoveries") && html.Contains("Conflicting accounts") &&
                html.Contains("46 entries") && html.Contains("Page 1 of 5") && html.Contains("Read passage") &&
                html.Contains("Signal number 41.") && !html.Contains("Signal number 31.") &&
                !html.Contains("Unseen signal") && !html.Contains("Hidden transition") &&
                passages.Count(p => p.IsValueCreated) == 1, "only one page renders, without opening passage previews");
        });
        Console.WriteLine("Passed saved discovery review, evidence filters, older visits, pagination and visible passage limits.");
    }

    private static async Task SavedEvidence()
    {
        var temp = Directory.CreateTempSubdirectory("numa-discovery-");
        try
        {
            var book = SocialDynamicsChecks.Edition(23);
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName, book);
            var edition = catalog.Current(book.Id);
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, false);
            var reader = new ReaderLibrary(catalog, store, new TestIdentity("witness"), writer, menus);
            var report = new CharacterMemory("ori","vela","account-heard","The gate is open.","chamber",0,"Vela")
                { Topic = "the gate", ReportedBy = "vela" };
            var state = StoryEngine.Start(edition.Book) with { CharacterMemories = [
                report, report with { Item = "Private message.", Confidential = true },
                report with { Item = "Future message.", ReceivedAt = 50 },
                report with { Item = "Someone else's message.", CharacterId = "tam" }] };
            await store.WriteAsync("witness", edition, PreviewNavigation.Open(edition, state), null);
            var view = await reader.GetAsync(state.Id);
            var history = new DiscoveryHistory(view, 0, int.MaxValue);
            var graph = SemanticWorld.For(edition.Book, state);
            Check.That(graph.Relations.Any(r => r.Object == report.Item) &&
                graph.Relations.All(r => !r.Object.Contains("message.")), "only the visible report enters semantic context");
            Check.That(history.Search("gate", DiscoveryKind.Report).Single() is { Person: "Vela", Visit.Turn: 0 } &&
                history.Search("gate").Count() == 1 && !history.Search("message").Any() &&
                !view.KnownFacts.Any(f => f.Contains("message.")) && !view.Notes!.Value.Relationships.Any(r => r.Text.Contains("message.")) &&
                (await reader.GetAsync(view.Id)).Revision == view.Revision && provider.Calls == 0,
                "saved evidence is shown once, private and undelivered content stays out of secondary summaries");
        }
        finally { temp.Delete(true); }
    }
}
