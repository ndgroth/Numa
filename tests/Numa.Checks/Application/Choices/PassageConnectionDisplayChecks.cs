using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PassageConnectionDisplayChecks
{
    private static readonly PassageConnection Link = new("A possible change", 1,
        "She left the <key> on the sill.", "The key was missing.", "reinterpretation");
    private static readonly PassageConnection Stated = new("A detail comes to light", 1,
        "Mira marked the <ledger> envelope in blue.",
        "Mira said she marked the envelope so her brother could find it.", "disclosure")
    {
        Behavior = new("purpose-revealed", "stated", "in blue", "her brother could find it",
            "Mira says the blue mark was meant to help her brother find the envelope.", null)
    };
    private static readonly PassageConnection Inferred = new("Une contradiction possible", 1,
        "Jules disait que la clé était au grenier.",
        "Jules assurait ensuite que la clé était restée dans sa poche.", "contradiction")
    {
        French = true,
        Behavior = new("conflicting-accounts", "inferred", "au grenier", "dans sa poche",
            "Jules a peut-être confondu deux moments.", "Jules a peut-être voulu cacher la clé.")
    };

    internal static async Task RunAsync()
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            async Task<string> Render(ReadingView view, SourceSegment? segment = null)
            {
                var component = await renderer.RenderComponentAsync<PassageConnections>(
                    ParameterView.FromDictionary(new Dictionary<string, object?>
                    {
                        [nameof(PassageConnections.View)] = view, [nameof(PassageConnections.Segment)] = segment
                    }));
                return component.ToHtmlString();
            }
            var reading = new ReadingView(Guid.NewGuid(), 2, "house", "The house", "The sill", "Hall",
                2, 0, null, false, [Link.Current], [], [], [], [], []) { ChapterLabels = ["I", "II"] };
            var connected = reading with { Connections = [Link] };
            Check.That(string.IsNullOrWhiteSpace(await Render(reading)) &&
                string.IsNullOrWhiteSpace(await Render(connected, new([], 2, []))) &&
                string.IsNullOrWhiteSpace(await Render(connected with { Personas = [new("choose","Kit",[],null,1)] })),
                "absent connections, earlier source segments and a viewpoint picker cannot show later excerpts");
            var html = await Render(connected, new([], null, []));
            var text = WebUtility.HtmlDecode(html);
            Check.That(html.Contains("<details") && !html.Contains(" open") && !html.Contains("<key>") &&
                !html.Contains("data-voice") && !html.Contains("<button") && !html.Contains(Link.Relation) &&
                text.Contains(Link.Heading) && text.Contains("Earlier passage · Chapter I") &&
                text.Contains("Current passage · Chapter II") && text.Contains(Link.Earlier) && text.Contains(Link.Current),
                "the optional comparison shows escaped chapter citations and stays outside narration and decisions");
            var local = Link with { French = true, Heading = "Un changement possible" };
            var french = WebUtility.HtmlDecode(await Render(connected with
                { Connections = [local, local, local, local with { Current = "omitted" }] }));
            Check.That(french.Contains("Passage antérieur · Chapitre I") && french.Contains("Passage actuel · Chapitre II") &&
                french.Contains(local.Heading) && !french.Contains("omitted"), "French comparisons render up to three pairs");
            foreach (var link in new[] { Stated, Inferred })
                CheckReading(await Render(connected with { Connections = [link] }), link);
            var stale = Stated with { Current = "The envelope was returned unopened." };
            var fallback = await Render(connected with { Connections = [stale] });
            Check.That(fallback.Contains(stale.Current) && !fallback.Contains("<mark>") &&
                !fallback.Contains("behavior-reading") && !fallback.Contains(stale.Behavior!.Explanation),
                "a stale anchor suppresses the commentary and keeps the ordinary comparison");
        });
        await PreviewAsync();
        Console.WriteLine("Passed reader and Studio display of current passage connections.");
    }

    private static void CheckReading(string html, PassageConnection link)
    {
        var reading = link.Behavior!;
        var text = WebUtility.HtmlDecode(html);
        var unmarked = text.Replace("<mark>", "").Replace("</mark>", "");
        var qualifier = reading.Basis == "stated"
            ? (link.French ? "Explication donnée plus tard" : "Explanation given later")
            : (link.French ? "Interprétation possible" : "Possible reading");
        Check.That(text.Contains($"<mark>{reading.EarlierAnchor}</mark>") && text.Contains($"<mark>{reading.LaterAnchor}</mark>") &&
            unmarked.Contains(link.Earlier) && unmarked.Contains(link.Current) && !html.Contains("<ledger>") &&
            text.Contains($"{qualifier} · {reading.Heading(link.French)}") && text.Contains(reading.Explanation) &&
            !html.Contains(reading.Kind) && !html.Contains("data-voice") && !html.Contains("<button"),
            "behavior commentary highlights exact words, keeps the full escaped quotations and identifies its basis");
        if (reading.Alternative is { } alternative)
            Check.That(text.Contains(link.French ? "Autre interprétation" : "Alternative reading") && text.Contains(alternative) &&
                text.IndexOf(alternative, StringComparison.Ordinal) > text.IndexOf(reading.Explanation, StringComparison.Ordinal),
                "an inference keeps a separate alternative beside the main reading");
        else
            Check.That(!text.Contains(link.French ? "Autre interprétation" : "Alternative reading"),
                "an attributed explanation adds no speculative alternative");
    }

    private static async Task PreviewAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-passage-links-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var book = OpportunityChecks.TimedEdition();
            var project = new StudioProject(Guid.NewGuid(), book.Title, book.Author, book.Id, book.Edition,
                "1930", "Kit", "boat.md", 1, 1, 1, DateTimeOffset.UtcNow, Build: "draft-1");
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(host.Workspace.BuildPath(project), book);
            await File.WriteAllBytesAsync(Path.Combine(host.Workspace.Folder(project.Id), "project.json"),
                JsonSerializer.SerializeToUtf8Bytes(project, StudioWorkspace.Json));
            var path = $"/manuscripts/{project.Id}/play";
            var key = $"studio-reading:{project.Id:D}:{project.Build}";
            var preview = PreviewNavigation.Open(catalog.Current(book.Id), StoryEngine.Start(book));
            host.Session.Set(key, JsonSerializer.SerializeToUtf8Bytes(preview.State));
            var current = preview.Moments[^1] with { Connections = [Link] };
            host.Session.Set(key + ":moments", JsonSerializer.SerializeToUtf8Bytes(new[] { current }));
            var html = await host.GetAsync(path);
            var start = html.IndexOf("<details class=\"passage-connections\"",StringComparison.Ordinal);
            Check.That(start >= 0, "Studio shows a connection from the current saved moment");
            var section = html[start..html.IndexOf("</details>",start,StringComparison.Ordinal)];
            Check.That(section.Contains(Link.Heading) && section.Contains(Link.Current) &&
                WebUtility.HtmlDecode(section).Contains(Link.Earlier) && !section.Contains("<key>") &&
                !section.Contains("data-voice") && !section.Contains("name=\"action\""),
                "Studio shows escaped citations independently of speech and playtest commands");
            foreach (var link in new[] { Stated, Inferred })
            {
                var sample = current with { Connections = [link] };
                host.Session.Set(key + ":moments", JsonSerializer.SerializeToUtf8Bytes(new[] { sample }));
                html = await host.GetAsync(path);
                start = html.IndexOf("<details class=\"passage-connections\"",StringComparison.Ordinal);
                Check.That(start >= 0, "Studio shows the saved behavior comparison");
                CheckReading(html[start..html.IndexOf("</details>",start,StringComparison.Ordinal)],link);
            }
            host.Session.Set(key + ":moments", JsonSerializer.SerializeToUtf8Bytes(preview.Moments));
            Check.That(!(await host.GetAsync(path)).Contains("passage-connections"),
                "a preview without a comparison omits the section");
        }
        finally { root.Delete(true); }
    }
}
