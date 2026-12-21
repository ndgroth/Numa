using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;
using static Numa.Web.Services.PeopleHistory;

namespace Numa.Checks;

internal static class RelationshipHistoryChecks
{
    internal static ReadingView Sample()
    {
        var view = PeopleBrowserChecks.Sample();
        var passages = view.Passages.ToArray();
        passages[0] = new(() => [new("At first light.", 0, "André")]);
        passages[25] = new(() => [.. Enumerable.Range(1, 10).Select(n => new PassageBlock($"Bell {n}", n * 2, "André")),
            new("“L’été—déjà.” André added.", 23, "André") { VoicedLength = "“L’été—déjà.”".Length }]);
        var notes = view.Notes!.Value with
        {
            Relationships = [new("Shared the pilot’s watch.", 19, "André"), new("André was mentioned.", 20),
                new("Another person.", 19, "Andrée"), new("Wrong viewpoint.", 17, "André")],
            AwaitingReply = [new("Have you seen the chart?", 24, "André")],
            Mail = [new("At the lock.", "Sent", "André", 21), new("The tower.", "Received", "André", 26)],
            Agreements = [new(1, "André", "unverified",
                [new(22, "Agreed to help.") { Revision = 122 }, new(23, "Outcome unconfirmed."),
                 new(25, "Future receipt.") { Revision = 127 }])]
        };
        return view with { Revision = 126, Notes = new(() => notes), Passages = passages };
    }

    internal static async Task RunAsync()
    {
        var view = Sample();
        var history = new PeopleHistory(view, 0, 3);
        var rows = history.Timeline("André");
        var line = rows.Single(e => e.Matches("l'ete-deja"));
        var (blocks, index) = line.Context();
        Check.That(history.LoadedVisits == 12 && !view.Passages[0].IsValueCreated &&
            rows.Count == 17 && rows.Select(e => e.Kind).Distinct().Count() == 5 &&
            rows.Select(e => e.Minute).SequenceEqual(rows.Select(e => e.Minute).Order()) &&
            rows.Count(e => e.Kind == InteractionKind.OpenQuestion) == 2 &&
            rows.Count(e => e.Matches("PIER")) == 12 && rows.Count(e => e.Matches("added")) == 0 &&
            !rows.Any(e => e.Matches("tower") || e.Matches("mention") || e.Matches("wrong") || e.Matches("future")) &&
            line.Text == "“L’été—déjà.”" && index == 10 && blocks[index].Text.Contains("added"),
            "combine exact public records, trim speech tags, search typography, keep deep paragraph offsets");
        Check.That(rows.Single(e => e.Text == "Agreed to help.").Turn == 22 &&
            rows.Single(e => e.Text == "Outcome unconfirmed.") is { Turn: null, Source: null } inferred &&
            inferred.Context().Blocks.Count == 0 && history.Timeline("Andr").Count == 0 &&
            history.Timeline("Lin").Single() is { Turn: 26, Source.Location: "Pier" } departure &&
            departure.Context().Blocks.Single().Text == "Cast off now." &&
            history.Timeline("Kit").Single(e => e.Kind == InteractionKind.Dialogue).Context().Blocks.Single().Text == "Hello.",
            "map real receipts after history trimming, omit guessed scenes and respect arrival boundaries");
        Check.That(new PeopleHistory(ConversationHistoryChecks.ExchangeView(), 0, int.MaxValue).Timeline("Lin").Count == 0 &&
            new PeopleHistory(view, 0, 5).Timeline("André").Count(e => e.Kind == InteractionKind.Correspondence) == 2,
            "wait for the final source segment and the received message's complete paragraph");
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<RelationshipTimeline>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["View"] = view, ["History"] = history, ["Name"] = "André",
                    ["LoadOlder"] = EventCallback.Empty }));
            var html = result.ToHtmlString();
            Check.That(html.Contains("Search history") && html.Contains("Oldest first") && html.Contains("Open questions") &&
                html.Contains("Earliest loaded") && html.Contains("Include earlier visits") && html.Contains("of 17") &&
                html.Contains("Bell 10") && !html.Contains("Bell 1<") && !html.Contains("At first light") &&
                !html.Contains("Hidden branch") && !html.Contains("The tower."),
                "render only the first page of public interactions");
            var context = await renderer.RenderComponentAsync<NotebookPassage>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["View"] = view, ["Blocks"] = blocks, ["Turn"] = 25, ["FocusBlock"] = index }));
            var passage = context.ToHtmlString();
            Check.That(passage.Contains("added") && !passage.Contains("Bell 8") && passage.Contains("Previous paragraphs"),
                "open on the page containing the selected line");
        });
        while (history.HasOlder) history.LoadOlder();
        Check.That(history.Timeline("André").Count == 18 && history.Timeline("André")[0].Text == "At first light." &&
            !view.Passages[17].IsValueCreated && !view.Passages[26].IsValueCreated,
            "extend a timeline once per older visit while keeping private and uncut passages lazy");
        Console.WriteLine("Passed relationship history, disclosure, chronology, context and paging.");
    }

    internal static void CheckEdition(ReadingView view, string title, ConversationHistory conversations)
    {
        var history = new PeopleHistory(view, Math.Max(0, view.SourceSegments.Count - 1), int.MaxValue);
        while (history.HasOlder) history.LoadOlder();
        var lines = conversations.Search("", "").ToLookup(e => e.Speaker);
        RelationshipReviewChecks.CheckEdition(view, title, history, conversations.Speakers);
        int count = 0, returning = 0;
        foreach (var speaker in lines)
        {
            var spoken = history.Timeline(speaker.Key).Where(e => e.Kind == InteractionKind.Dialogue).ToArray();
            Check.That(spoken.Select(e => (e.Turn, e.Source, e.Text)).SequenceEqual(speaker.Reverse()
                .Select(s => ((int?)s.Visit.Turn, (RecordedVisit?)s.Source, s.Words))),
                title + " timeline speech matches the independent dialogue index");
            count += spoken.Length;
            if (spoken.Select(e => e.Source!.Turn).Distinct().Skip(1).Any()) returning++;
            var sample = spoken[^1];
            var (blocks, focus) = sample.Context();
            Check.That(blocks[focus].Speaker == speaker.Key && blocks[focus].Text.StartsWith(sample.Text, StringComparison.Ordinal),
                title + " returned the exact speaker in the recorded source");
        }
        Check.That(count > 0 && returning > 0, title + " has returning voices");
        Console.WriteLine($"{title} relationship history over {view.History.Count} visits: " +
            $"{count} lines, {lines.Count} speakers, {returning} heard on multiple visits.");
    }
}
