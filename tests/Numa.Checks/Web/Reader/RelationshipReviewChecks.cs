using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Web.Components.Pages;
using Numa.Web.Services;
using static Numa.Web.Services.PeopleHistory;

namespace Numa.Checks;

internal static class RelationshipReviewChecks
{
    internal static ReadingView Sample()
    {
        var view = RelationshipHistoryChecks.Sample();
        var passages = view.Passages.ToArray();
        passages[0] = new(() => [new("At first light.", 0, "André"), new("“L’été—déjà.”", 3, "André")]);
        passages[20] = new(() => [
            new("\"L'ÉTÉ-DÉJÀ.\"", 0, "André"), new("Same room.", 2, "André"), new("Same room.", 4, "André"),
            new("“L’été—déjà.”", 6, "André") { IsCorrespondence = true }, new("Bell 8", 8, "Kit")]);
        passages[24] = new(() => [new("All aboard.", 0, "Lin")]);
        passages[25] = new(() => [..view.Passages[25].Value, new("Cast off now.", 25, "Lin")]);
        return view with { Passages = passages };
    }

    internal static async Task RunAsync()
    {
        var view = Sample();
        var history = new PeopleHistory(view, 0, 3);
        var review = new RelationshipReview(history, "André");
        var recent = review.Entries.Last(e => e.Matches("l'ete-deja"));
        var prior = review.Entries.First(e => e.Matches("l'ete-deja"));
        var repeat = review.Repeated(recent);
        var other = new RelationshipReview(history, "Lin");
        Check.That(!view.Passages[0].IsValueCreated && review.HasRepeats && repeat is { Visits: 2 } &&
            repeat.First == prior && repeat.Last == recent && review.Entries.Count(e => review.Repeated(e) != null) == 2 &&
            !other.HasRepeats && !review.Entries.Any(e => e.Matches("tower") || e.Matches("wrong viewpoint")),
            "compare full spoken lines across distinct source visits, excluding duplicate lines in one place, letters and other voices");
        var pair = review.Compare(recent, prior)!;
        Check.That(pair.First == prior && pair.Last == recent && pair.Between.Count == 16 &&
            pair.Between.Count(e => e.Kind == InteractionKind.Agreement) == 2 &&
            pair.Between.Single(e => e.Kind == InteractionKind.Correspondence).Text == "At the lock." &&
            pair.Between.Single(e => e.Text == "Outcome unconfirmed.").Context().Blocks.Count == 0 &&
            pair.First.Context().Focus == 0 && pair.Last.Context().Focus == 10 &&
            review.Compare(prior, prior) == null && review.Compare(recent, other.Entries[0]) == null,
            "order both directions, include intervening records outside a search, preserve context and reject foreign selections");
        var same = review.Entries.Where(e => e.Text == "Same room.").ToArray();
        Check.That(review.Compare(same[1], same[0]) is { Between.Count: 0 } adjacent &&
            adjacent.First == same[0] && adjacent.Last == same[1], "the paragraph identifies otherwise identical moments");
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<RelationshipTimeline>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["View"] = view, ["History"] = history, ["Name"] = "André",
                    ["LoadOlder"] = EventCallback.Empty }));
            var html = result.ToHtmlString();
            Check.That(html.Contains("Compare first and last matches") && html.Contains("Repeated on different visits") &&
                html.Contains("Select to compare") && html.Contains("Compare repeats") && !html.Contains("At first light"),
                "comparison controls reflect only loaded passages");
            RenderFragment<Interaction> card = entry => builder => builder.AddContent(0, entry.Text);
            var comparison = await renderer.RenderComponentAsync<MomentComparison>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["Pair"] = pair, ["ChildContent"] = card,
                    ["HasOlder"] = true, ["Back"] = EventCallback.Empty }));
            var panel = comparison.ToHtmlString();
            Check.That(panel.Contains("5 story minutes apart") && panel.Contains("Agreements (2)") &&
                panel.Contains("Between these moments") && panel.Contains("of 16") && panel.Contains("At the lock.") &&
                !panel.Contains("Bell 10"), "show both endpoints and only a bounded window of intervening records");
        });
        while (history.HasOlder) history.LoadOlder();
        var extended = new RelationshipReview(history, "André");
        Check.That(extended.Restore(same[1])!.Context().Focus == 2 &&
            extended.Repeated(extended.Restore(recent)!) is { Visits: 3, First.Turn: 0, Last.Turn: 25 } &&
            new RelationshipReview(new(view, 0, 3), "André").Restore(recent) == null &&
            !view.Passages[17].IsValueCreated && !view.Passages[26].IsValueCreated,
            "an exact selection survives loading earlier visits and stays scoped to the notebook position");
        Console.WriteLine("Passed character reflection, repeat visits, exact anchors, paging and viewpoint boundaries.");
    }

    internal static void CheckEdition(ReadingView view, string title, PeopleHistory history, IEnumerable<string> speakers)
    {
        int people = 0, differentVisits = 0, repeats = 0;
        foreach (var speaker in speakers)
        {
            var review = new RelationshipReview(history, speaker);
            var spoken = review.Entries.Where(e => e.Kind == InteractionKind.Dialogue).ToArray();
            if (spoken.Length < 2) continue;
            var pair = review.Compare(spoken[^1], spoken[0])!;
            Check.That(pair.First == spoken[0] && pair.Last == spoken[^1] &&
                pair.Between.Count(e => e.Kind == InteractionKind.Dialogue) == spoken.Length - 2,
                title + " comparison retains all intervening dialogue");
            foreach (var end in new[] { pair.First, pair.Last })
            {
                var (blocks, focus) = end.Context();
                Check.That(blocks[focus].Speaker == speaker &&
                    blocks[focus].Text.StartsWith(end.Text, StringComparison.Ordinal),
                    title + " comparison reopens both spoken endpoints");
            }
            people++;
            if (pair.First.Source!.Turn != pair.Last.Source!.Turn) differentVisits++;
            if (review.HasRepeats) repeats++;
        }
        Check.That(people >= differentVisits && differentVisits > 0, title + " contains comparisons across visits");
        Console.WriteLine($"{title} character reflection over {view.History.Count} visits: " +
            $"{people} speakers with at least two lines, {differentVisits} across visits, {repeats} with repeated lines across visits.");
    }
}
