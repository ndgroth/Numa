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
        CheckExchanges();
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
            history.Context(line with { Block = 99 }).Count == 0 && history.Previous(line) == null,
            "search only voiced words and restrict surrounding text to seen blocks and the current viewpoint");
        history.LoadOlder();
        history.LoadOlder();
        Check.That(!history.HasOlder && history.Search("sunrise", "").Single().Visit.Turn == 0 &&
            history.Search("", "").Count() == 4 && !passages[3].IsValueCreated && !passages[14].IsValueCreated &&
            !new ConversationHistory(view, 0, int.MaxValue).Speakers.Contains("Unseen") &&
            !new ConversationHistory(view, 1, 1).Search("watch", "").Any() &&
            history.Previous(line)?.Visit.Turn == 0 && history.Next(line)?.Speaker == "Rae",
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
                html.Contains("Follow an exchange") && html.Contains("Only lines with a question") &&
                html.Contains("Next speaker") && html.Contains("No other speaker nearby") &&
                html.Contains("Read in context") && html.Contains("Include older passages") &&
                html.Contains("Clear filters") && !html.Contains("All chapters") && !html.Contains("All locations") &&
                !new[] { "Why?", "Unseen", "Not visible", "Hidden branch", "The letter", "sunrise" }.Any(html.Contains),
                "render a filtered, spoiler-safe notebook without disclosing unloaded passages");
            await CheckDialogueNavigationAsync(renderer, view);
        });
        Console.WriteLine("Passed dialogue search, typography, speaker, chapter and location filters, context navigation and disclosure.");
    }

    private static void CheckExchanges()
    {
        var view = ExchangeView();
        var history = new ConversationHistory(view, 0, int.MaxValue);
        var questions = history.Search("", "Lin", exchange: new(QuestionsOnly: true)).ToArray();
        var first = questions.Single(q => q.Words.Contains("boat"));
        var other = history.NextSpeaker(first);
        Check.That(questions.Length == 5 && other?.Speaker == "Rae" && other.Words == "“At six—don’t be late.”" &&
            history.NextSpeaker(first with { }) == null && !history.Speakers.Contains("Hidden"),
            "only punctuation in voiced words counts, skipping the same voice and narration");
        Check.That(history.Search("boat", "Lin", 1, "Pier",
            new(true, true, "Rae", "six-don't")).Single() == first &&
            !history.Search("boat", "Lin", exchange: new(NextSpeaker: "Kit")).Any() &&
            !history.Search("", "Lin", exchange: new(NextWords: "said")).Any() &&
            !history.Search("boat", "Rae", exchange: new(NextSpeaker: "Lin")).Any(),
            "pair searches are ordered, stop at the first other voice and exclude speech tags");
        var alone = history.Search("", "Lin", exchange: new(true, false)).ToArray();
        Check.That(alone.Length == 4 && alone.All(q => history.NextSpeaker(q) == null) &&
            alone.Any(q => q.Words.Contains("unread")) && alone.Any(q => q.Words.Contains("arrival")) &&
            alone.Any(q => q.Words.Contains("letter")) && alone.Any(q => q.Words.Contains("far")),
            "a letter, arrival, long pause or unrevealed scene separates speakers");
        Check.That(history.NextSpeaker(history.Search("alone", "Kit").Single()) == null &&
            !history.Search("", "", exchange: new(NextWords: "behind the marker")).Any() &&
            !view.Passages[^1].IsValueCreated, "never cross turns or read past the visible source segment");
    }

    internal static ReadingView ExchangeView()
    {
        const string answer = "“At six—don’t be late.”";
        RecordedVisit[] visits = [new(0, "Pier", 1, "Tide", 0), new(1, "Ferry", 2, "Wake", 4),
            new(2, "Bridge", 3, "Dawn", 6)];
        return new(Guid.NewGuid(), 2, "bridge", "Bridge", "Crossing", "Bridge", 3, 6, null, false,
            [], [], [], visits.Select(v => new HistoryCard(v.Turn, v.Title, "Hidden receipt", v.Minute)).ToArray(), [], [])
        {
            Notes = new(() => new(visits, [], [], [], [], [], [], [], [])),
            Passages = [
                new(() => [
                    new("“When does the boat leave?”", 0, "Lin"),
                    new("Lin watched the tide.", 5),
                    new("“I need to know.”", 9, "Lin"),
                    new(answer + " Rae said.", 13, "Rae") { VoicedLength = answer.Length },
                    new("“Get aboard.”", 19, "Kit"),
                    new("“I’m ready.” Did Lin know?", 21, "Lin") { VoicedLength = "“I’m ready.”".Length },
                    new("“What about the letter?”", 26, "Lin"),
                    new("A sealed message.", 30, "Hidden") { IsCorrespondence = true },
                    new("“I came alone.”", 33, "Kit")]),
                new(() => [
                    new("“What about the arrival？”", 0, "Lin"),
                    new("“Pay attention.”", 4, "Rae") { BeginsArrival = true },
                    new("“How far?”", 6, "Lin"), new("One.", 8), new("Two.", 9), new("Three.", 10),
                    new("“Almost there.”", 11, "Kit")]),
                new(() => throw new InvalidOperationException("Decoded an unseen turn."))
            ],
            SourceSegments = [new([new("“Is it unread?”", 0, "Lin")], 3, []),
                new([new("“Behind the marker.”", 3, "Hidden")], null, [])]
        };
    }

    internal static async Task GoldRushAsync(BookCatalog catalog)
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("reader-a", registered: true), writer, menus);
        var run = await reader.StartAsync("gold-rush", "as-source-narrator");
        for (int i = 1; i < 12; i++)
            run = await reader.ChooseAsync(run.Id, run.Revision, run.ContinueReading!.Id, run.SubmissionId);
        CheckEdition(await reader.GetAsync(run.Id), "Gold Rush");
        Check.That((await reader.GetAsync(run.Id)).Revision == run.Revision && provider.Calls == 0,
            "reviewing the exchanges takes no turn and no provider call");
    }

    internal static void CheckEdition(ReadingView view, string title)
    {
        var history = new ConversationHistory(view, view.SourceSegments.Count - 1, int.MaxValue);
        while (history.HasOlder) history.LoadOlder();
        RelationshipHistoryChecks.CheckEdition(view, title, history);
        SharedDialogueChecks.CheckEdition(view, title, history);
        var questions = history.Search("", "", exchange: new(QuestionsOnly: true)).ToArray();
        var pairs = history.Search("", "", exchange: new(true, true)).ToArray();
        var solo = history.Search("", "", exchange: new(true, false)).Count();
        Check.That(questions.Length > 0 && pairs.Length > 0 && pairs.Length + solo == questions.Length,
            title + " questions split into two groups");
        foreach (var line in pairs)
        {
            var other = history.NextSpeaker(line)!;
            Check.That(other.Visit.Turn == line.Visit.Turn && other.Source == line.Source &&
                other.Speaker != line.Speaker && other.Block - line.Block is >= 1 and <= 3,
                "attributed dialogue at the same place and time");
        }
        Console.WriteLine($"{title} exchange review over {view.History.Count} visits: " +
            $"{questions.Length} spoken questions, {pairs.Length} with a different voice nearby, {solo} without.");
    }

    private static async Task CheckDialogueNavigationAsync(HtmlRenderer renderer, ReadingView template)
    {
        const string words = "“Don’t  wait—now.” “DON’T\twait–now.”";
        const string term = "\"don't wait-now.\"";
        var visits = new RecordedVisit[]
        {
            new(0, "Jetty", 1, "Tide", 0), new(2, "Landing", 2, "Pier", 2),
            new(3, "Ferry", 3, "Whistle", 3), new(4, "Tower", 4, "Dawn", 4)
        };
        var turns = Enumerable.Range(0, 5);
        var view = template with
        {
            History = turns.Select(i => new HistoryCard(i, "Tide", "Hidden receipt", i)).ToArray(),
            Notes = new(() => new(visits, [], [], [], [], [], [], [], [])),
            ChapterLabels = ["First watch", "Second watch", "Third watch", "Last watch"],
            Passages = turns.Select(i => new Lazy<IReadOnlyList<PassageBlock>>(() => i switch
            {
                0 => [new("At sunrise.", 0, "Rae")],
                2 => [new("Private report.", 0, "Secret"), new("Welcome.", 2, "Kit") { BeginsArrival = true }],
                3 => [new(words, 0, "Lin"), .. Enumerable.Range(1, 11)
                    .Select(n => new PassageBlock($"Call {n}.", n * 4, "Rae") { BeginsArrival = n == 1 })],
                _ => throw new InvalidOperationException("Decoded an unseen turn.")
            })).ToArray(),
            SourceSegments = [new([new("Cast off.", 0, "Kit"),
                new("Top floor.", 2, "Unseen") { BeginsArrival = true }], null, [])]
        };
        var history = new ConversationHistory(view, 0, 2);
        var match = history.Search(term, "Lin", 2, "Landing").Single();
        Check.That(match.Visit.Turn == 3 && match.Source.Chapter == 2 &&
            !history.Search(term, "Lin", 3, "Ferry").Any() && history.Search("", "Rae", 3, "Ferry").Count() == 11 &&
            history.Chapters.SequenceEqual([1, 2, 3]) && history.Locations.SequenceEqual(["Ferry", "Jetty", "Landing"]) &&
            history.Search("cast", "Kit", 3, "Ferry").Single().Visit.Turn == 4 &&
            !history.Speakers.Contains("Secret") && !history.Speakers.Contains("Unseen"),
            "only seen dialogue populates filters and pre-arrival speech stays at its original place");
        Check.That(PassageSearch.MatchSpans(match.Words, term).Select(hit => words[hit.Start..hit.End])
                .SequenceEqual(["“Don’t  wait—now.”", "“DON’T\twait–now.”"]) &&
            !PassageSearch.MatchSpans(match.Words, " ").Any(),
            "each normalized occurrence maps back to its own unmodified words");

        var all = history.Search("", "").ToArray();
        var welcome = history.Previous(match)!;
        Check.That(all.Length == 15 && all[0].Words == "Cast off." && history.Next(all[0]) == null &&
            history.Previous(all[9]) == all[10] && history.Next(all[10]) == all[9] &&
            history.Context(all[9]).Count == 5 && history.Previous(all[^1]) == null &&
            welcome.Speaker == "Kit" && history.Context(welcome).Single().Text == "Welcome." &&
            history.Next(welcome) == match && history.Next(match)?.Words == "Call 1." &&
            history.Next(match with { Block = 1 }) == null && history.Context(match with { }).Count == 0,
            "follow the exchange beyond page and filter boundaries without disclosing another role's context");
        var picker = new ConversationHistory(view with { Personas = [new("switch", "Rae", [], null, 1)] }, 0, 2);
        Check.That(!picker.Search("", "").Any() && picker.Chapters.Count == 0 && picker.Locations.Count == 0 &&
            !view.Passages[1].IsValueCreated && !view.Passages[4].IsValueCreated,
            "role selection never opens personal dialogue or private passages");

        var result = await renderer.RenderComponentAsync<ReaderConversations>(ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(ReaderConversations.View)] = view,
                [nameof(ReaderConversations.SeenThrough)] = 2 }));
        var html = result.ToHtmlString();
        Check.That(html.Contains("All chapters") && html.Contains("All locations") && html.Contains("Chapter Second watch") &&
            html.Contains("Landing") && html.Contains("Page 1 of 2") && html.Contains("Cast off.") &&
            !new[] { "At sunrise", "Last watch", "Tower", "Unseen", "Secret", "Hidden receipt" }.Any(html.Contains),
            "render one page with the book's chapter labels and no later or private options");
    }
}
