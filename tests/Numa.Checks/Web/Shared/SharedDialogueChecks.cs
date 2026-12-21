using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SharedDialogueChecks
{
    internal static ReadingView Sample()
    {
        var view = PeopleBrowserChecks.Sample();
        var passages = view.Passages.ToArray();
        passages[0] = new(() => [new("At first light.", 0, "Rae"), new("I remember.", 3, "Lin")]);
        for (int i = 19; i <= 24; i++)
        {
            var turn = i;
            passages[i] = new(() => [new($"Bell {turn}?", 0, "Rae"), new("All clear.", 3, "Lin")]);
        }
        passages[25] = new(() => [
            new("“Le café—déjà？”", 0, "Lin"), new("“Ready.” Did Rae mean it?", 3, "Rae") { VoicedLength = 8 },
            new("A gull turned.", 10), new("“No hurry.”", 14, "Kit"), new("“One minute.”", 17, "Lin"),
            new("“Now?”", 21, "Rae"), new("“Wait.”", 23, "Kit"), new("“Please.”", 25, "Lin"),
            new("“Don’t leave.”", 27, "Rae"), new("The order.", 30, "Writer") { IsCorrespondence = true },
            new("“Take the ferry.”", 32, "Lin"), new("“We will.”", 36, "Kit"),
            new("One.", 40), new("Two.", 42), new("Three.", 44), new("“A long pause.”", 46, "Rae")]);
        return view with { Passages = passages };
    }

    internal static async Task RunAsync()
    {
        var view = Sample();
        var history = new PeopleHistory(view, 0, 3);
        var voices = history.SharedVoices("Lin");
        var rae = voices[0];
        var group = rae.Passages[0];
        Check.That(voices.Count == 2 && rae.Name == "Rae" && rae.Visits == 7 && rae.Passages.Count == 7 &&
            voices[1] is { Name: "Kit", Visits: 1, Passages.Count: 2 } &&
            voices[1].Passages[0].VoiceCount == 2 && group.VoiceCount == 3 && group.PersonFirst &&
            group.PersonQuestions == 1 && group.OtherQuestions == 1 && !rae.Passages[1].PersonFirst &&
            rae.Passages[1].PersonQuestions == 0 && rae.Passages[1].OtherQuestions == 1,
            "rank recurring voices by distinct visits, count each group once, and use only voiced question marks");
        Check.That(group.Match("cafe-deja", "don't leave") is { Earlier.Block: 0, Later.Block: 8 } match &&
            history.Passage("Lin", group.Visit)[match.Later.Block].Text == match.Later.Words &&
            group.Match("", "", true, true) is { Earlier.Block: 0, Later.Block: 5 } &&
            rae.Passages[1].Match("", "", true, true) == null &&
            group.Match("Please", "Ready") is { Earlier.Speaker: "Rae", Later.Speaker: "Lin" } &&
            group.Match("please", "mean it") == null && group.Match("ferry", "now") == null &&
            group.Match("wait", "ready") == null && group.Match("please", "long pause") == null &&
            group.Match("", "Bell 24") == null && history.SharedVoices("Li").Count == 0,
            "find both voices in either order without crossing letters, pauses, speaker attribution or turn boundaries");
        var exchange = ConversationHistoryChecks.ExchangeView();
        var near = new PeopleHistory(exchange, 1, 3).SharedVoices("Lin");
        Check.That(near.Single(v => v.Name == "Rae").Passages[0] is { VoiceCount: 2, Visit.Source.Location: "Ferry" } arrival &&
            arrival.Match("far", "attention") is { Earlier.Block: 0, Later.Block: 1 } && arrival.Match("arrival", "") == null &&
            new PeopleHistory(exchange, 0, int.MaxValue).SharedVoices("Lin").Count == 0 &&
            !view.Passages[0].IsValueCreated && !exchange.Passages[^1].IsValueCreated,
            "separate departure from arrival and never infer voices across a source marker");

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<SharedDialogue>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["View"] = view, ["History"] = history, ["Name"] = "Lin",
                    ["LoadOlder"] = EventCallback.Empty }));
            var html = result.ToHtmlString();
            Check.That(html.Contains("Other speaker") && html.Contains("Include earlier visits") &&
                html.Contains("Words by Lin") && html.Contains("Words by Rae") && html.Contains("Both speakers") &&
                html.Contains("3 voices") && html.Contains("7 passages") && html.Contains("Read in context") &&
                html.Contains("Bell 21") && !new[] { "Bell 20", "mean it?", "Private report", "Hidden branch",
                    "At first light", "Unseen", "The order" }.Any(html.Contains),
                "the selected speaker pair opens to five loaded passages without private or unspoken text");
        });
        while (history.HasOlder) history.LoadOlder();
        var older = history.SharedVoices("Lin")[0];
        Check.That(older is { Name: "Rae", Visits: 8, Passages.Count: 8 } &&
            older.Passages[^1].Match("remember", "first light") != null && !view.Passages[17].IsValueCreated &&
            !view.Passages[26].IsValueCreated, "loading older dialogue includes an earlier pair exactly once");
        Console.WriteLine("Passed shared dialogue ranking, group boundaries, pair searches and disclosure.");
    }

    internal static void CheckEdition(ReadingView view, string title, ConversationHistory conversations)
    {
        var history = new PeopleHistory(view, Math.Max(0, view.SourceSegments.Count - 1), int.MaxValue);
        while (history.HasOlder) history.LoadOlder();
        var expected = new HashSet<(string Person, string Other, int Turn, int Source)>();
        foreach (var line in conversations.Search("", ""))
        {
            if (conversations.NextSpeaker(line) is not { } next) continue;
            expected.Add((line.Speaker, next.Speaker, line.Visit.Turn, line.Source.Turn));
            expected.Add((next.Speaker, line.Speaker, line.Visit.Turn, line.Source.Turn));
        }
        var found = new HashSet<(string Person, string Other, int Turn, int Source)>();
        int pairs = 0, recurring = 0, groups = 0;
        foreach (var speaker in conversations.Speakers)
        {
            foreach (var other in history.SharedVoices(speaker))
            {
                if (string.CompareOrdinal(speaker, other.Name) < 0)
                {
                    pairs++;
                    if (other.Visits > 1) recurring++;
                    if (other.Passages.Any(p => p.VoiceCount > 2)) groups++;
                }
                foreach (var passage in other.Passages)
                {
                    found.Add((speaker, other.Name, passage.Visit.Turn, passage.Visit.Source.Turn));
                    var blocks = history.Passage(speaker, passage.Visit);
                    var sample = passage.Match("", "")!;
                    Check.That(blocks[sample.Earlier.Block].Speaker == sample.Earlier.Speaker &&
                        blocks[sample.Later.Block].Speaker == sample.Later.Speaker,
                        title + " opens both voices at their recorded paragraphs");
                }
            }
        }
        Check.That(pairs > 0 && found.SetEquals(expected), title + " shared voices agree with changes in the dialogue index");
        Console.WriteLine($"{title} shared dialogue: {pairs} pairs, {recurring} on multiple visits, {groups} in groups.");
    }
}
