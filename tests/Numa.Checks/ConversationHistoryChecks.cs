using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConversationHistoryChecks
{
    internal static async Task RunAsync()
    {
        var turns = Enumerable.Range(0, 15).ToArray();
        var visits = turns.Where(i => i != 3).Select(i => new RecordedVisit(i, "Ferry", 1, "Tide", i)).ToArray();
        var passages = turns.Select(i => new Lazy<IReadOnlyList<PassageBlock>>(() => i switch
        {
            0 => [new("At sunrise.", 0, "Rae")],
            3 or 14 => throw new InvalidOperationException("Decoded a private or uncut passage."),
            12 => [new("The letter.", 0, "Lin") { IsCorrespondence = true }],
            13 => [new("The bell rang.", 0), new("“Wait,” Lin said.", 3, "Lin") { VoicedLength = 7 },
                new("“Why?”", 6, "Rae")],
            _ => []
        })).ToArray();
        var view = new ReadingView(Guid.NewGuid(), 14, "pier", "Pier", "Crossing", "Ferry", 1, 14, null, false,
            [], [], [], turns.Select(i => new HistoryCard(i, "Tide", "Hidden branch", i)).ToArray(), [], [])
        {
            Passages = passages,
            Notes = new(() => new(visits, [], [], [], [], [], [], [], [])),
            SourceSegments = [new([new("“Keep watch.”", 0, "Lin")], 2, []),
                new([new("“Not visible yet.”", 2, "Unseen")], null, [])]
        };
        var history = new ConversationHistory(view, 1, 3);
        var line = history.Search("WAIT", "Lin").Single();
        Check.That(!passages[0].IsValueCreated && history.HasOlder && line.Words == "“Wait,”" &&
            history.Search("wait", "Rae").Count() == 0 && history.Search("", "").Count() == 3 &&
            history.Speakers.SequenceEqual(["Lin", "Rae"]) && history.Context(line).Count == 3 &&
            history.Context(history.Search("watch", "").Single()).Count == 1 &&
            history.Context(line with { Block = 99 }).Count == 0,
            "search only voiced words and restrict surrounding text to seen blocks and the current viewpoint");
        history.LoadOlder();
        history.LoadOlder();
        Check.That(!history.HasOlder && history.Search("sunrise", "").Single().Visit.Turn == 0 &&
            history.Search("", "").Count() == 4 && !passages[3].IsValueCreated && !passages[14].IsValueCreated &&
            !new ConversationHistory(view, 0, int.MaxValue).Speakers.Contains("Unseen") &&
            !new ConversationHistory(view, 1, 1).Search("watch", "").Any(),
            "page through older encounters without duplicating lines or crossing a source marker");
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<ReaderConversations>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ReaderConversations.View)] = view,
                    [nameof(ReaderConversations.Segment)] = 1, [nameof(ReaderConversations.SeenThrough)] = 3,
                    [nameof(ReaderConversations.InitialSpeaker)] = "Lin" }));
            var html = result.ToHtmlString();
            Check.That(html.Contains("Search conversations") && html.Contains("2 lines") && html.Contains("Keep watch") &&
                html.Contains("Read in context") && html.Contains("Include older passages") &&
                !new[] { "Why?", "Unseen", "Not visible", "Hidden branch", "The letter", "sunrise" }.Any(html.Contains),
                "render a filtered, spoiler-safe notebook without disclosing unloaded passages");
        });
        Console.WriteLine("Passed conversation history search, speaker filters, original context, paging and rendered disclosure.");
    }
}
