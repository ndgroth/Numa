using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PerspectiveDisplayChecks
{
    internal static async Task RunAsync()
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            async Task<string> Notebook(ReadingView view, int words, int segment = 0)
            {
                var component = await renderer.RenderComponentAsync<ReaderDiscoveries>(
                    ParameterView.FromDictionary(new Dictionary<string, object?>
                    {
                        [nameof(ReaderDiscoveries.View)] = view, [nameof(ReaderDiscoveries.SeenThrough)] = words,
                        [nameof(ReaderDiscoveries.Segment)] = segment
                    }));
                return component.ToHtmlString();
            }

            var notes = new ViewpointNotes([], [], [], [], [], [], [], [], [])
            {
                Viewpoint = "Sol",
                Perspectives = [
                    new("gate", "knows", "I saw the <gate> open.", "I know", 2, 4, null, true),
                    new("gate", "estimates", "I think Ira knows about the gate.", "What I think they know", 2, 4, "Ira", true),
                    new("gate", "pretends", "I acted as if the gate were shut.", "I pretended", 2, 3, "Ira", true),
                    new("gate", "intends", "I wanted to close the gate.", "I intended", 1, 2, null, true),
                    new("gate", "heard", "Kit said the gate was shut.", "I heard from", 1, 1, "Kit", true),
                    new("gate", "suspects", "I suspected the gate was shut.", "I suspected", 1, 0, null, false)
                ]
            };
            var reading = new ReadingView(Guid.NewGuid(), 4, "pier", "The pier", "The gate", "Pier", 2, 4, null,
                false, [], [], [], [new(0, "Arrival", "Hidden transition", 1)], [], [], "Sol")
            {
                ChapterLabels = ["I", "II"], ViewpointId = "observer-id", Notes = new(() => notes),
                Passages = [new(() => [new("All is still.", 0), new("The gate swings.", 3)])]
            };
            var cut = reading with
            {
                SourceSegments = [new([new("All is still.", 0)], 1, []), new([new("The gate swings.", 3)], null, [])],
                Passages = [new(() => throw new InvalidOperationException("Never fetch an uncut passage."))]
            };
            foreach (var hidden in new[]
            {
                await Notebook(reading with { Notes = null }, 6), await Notebook(reading, 5),
                await Notebook(reading with { Passages = [] }, 6),
                await Notebook(reading with { Personas = [new("select", "Sol", [], null, 1)] }, 6),
                await Notebook(cut, int.MaxValue), await Notebook(cut, 5, 1), await Notebook(cut, 6, 2)
            })
                Check.That(!hidden.Contains("perspective-timeline") && !hidden.Contains("I suspected"),
                    "no perspective metadata or earlier beliefs before the final visible word or at a role picker");
            foreach (var html in new[] { await Notebook(reading, 6), await Notebook(cut, 6, 1) })
            {
                var text = WebUtility.HtmlDecode(html);
                Check.That(html.Contains("<details") && html.Contains("<summary>") && !html.Contains(" open>") &&
                    !html.Contains("<gate>") && !html.Contains("observer-id") && !html.Contains("Hidden transition") &&
                    !html.Contains("data-voice") && !html.Contains("Search discoveries"),
                    "the optional timeline escapes citations and excludes private identifiers and unrelated controls");
                Check.That(text.Contains("What I know and believe") && text.Contains("Sol") &&
                    text.Contains("Current") && text.Contains("Earlier") && text.Contains("Chapter II") &&
                    text.Contains("Turn 4") && text.Contains("Ira") && text.Contains("Kit") && text.Contains("only a guess") &&
                    notes.Perspectives.All(n => text.Contains(n.Label) && text.Contains(n.Text)) &&
                    text.IndexOf(notes.Perspectives[0].Text, StringComparison.Ordinal) <
                        text.IndexOf(notes.Perspectives[^1].Text, StringComparison.Ordinal),
                    "the active character's knowledge, intent, guesses, reports and earlier beliefs stay distinct");
            }
            var mixed = notes with { Discoveries = [new("The pilot has arrived.", 0)] };
            var combined = await Notebook(reading with { Notes = new(() => mixed) }, 6);
            Check.That(combined.Contains("perspective-timeline") && combined.Contains("Search discoveries") &&
                combined.Contains(mixed.Discoveries[0].Text), "other discoveries keep their own search and results");
            var older = notes.Perspectives[^1] with { Text = "On the next page." };
            var many = notes with { Perspectives = [..notes.Perspectives, older] };
            var paged = await Notebook(reading with { Notes = new(() => many) }, 6);
            Check.That(paged.Contains("Page 1 / 2") && paged.Contains("role=\"status\"") &&
                paged.Contains("Topic, person or words") && !paged.Contains(older.Text),
                "long timelines provide labelled search, status and paging without sending later pages");
            var french = notes with { Perspectives = [notes.Perspectives[1] with { French = true, Label = "Je suppose" }] };
            var translated = WebUtility.HtmlDecode(await Notebook(reading with { Notes = new(() => french) }, 6));
            Check.That(translated.Contains("lang=\"fr\"") && translated.Contains("Chapitre II") &&
                translated.Contains("hypothèse") && translated.Contains("Maintenant") && translated.Contains("Je suppose"),
                "French language, citation, uncertainty and status labels follow the projection");
        });
        await PreviewAsync();
        Console.WriteLine("Passed reader and Studio display of viewpoint history.");
    }

    private static async Task PreviewAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-perspective-display-");
        try
        {
            await using var host = new StudioReviewHost(root);
            const string earlier = "I suspected the ferry was late.";
            const string later = "I saw the ferry marked <cancelled>.";
            const string guess = "I thought Ira knew the ferry was cancelled.";
            var book = new BookEdition
            {
                Id = "pier", Edition = "1.0", Title = "The pier", Author = "Writer", Description = "A missed crossing.",
                StartScene = "pier", Cover = "cover.png", FormatVersion = BookEdition.PerspectiveFormat,
                NarrativeStyle = new() { Tense = "Past", Perspective = "First person", Tone = "Quiet" },
                IncidentalPolicy = new(),
                Scenes = [
                    new()
                    {
                        Id = "pier", Title = "Arrival", Chapter = 1, Location = "Pier", ViewpointName = "Sol",
                        Passage = $"{earlier} {later} {guess}", People = [new() { Id = "neighbour", Name = "Ira" }],
                        Perspectives = [new("ferry", "suspects", earlier), new("ferry", "knows", later),
                            new("ferry", "estimates", guess, "neighbour")],
                        Actions = [new() { Id = "leave", Label = "Walk home", To = "home", Passage = "I left." }]
                    },
                    new() { Id = "home", Title = "Home", Chapter = 2, Location = "Home", Passage = "I got home.", Ending = true }
                ]
            };
            var project = new StudioProject(Guid.NewGuid(), book.Title, book.Author, book.Id, book.Edition,
                "1930", "Sol", "pier.md", 1, 1, 1, DateTimeOffset.UtcNow, Build: "draft-1");
            await SocialDynamicsChecks.CouncilCatalogAsync(host.Workspace.BuildPath(project), book);
            await File.WriteAllBytesAsync(Path.Combine(host.Workspace.Folder(project.Id), "project.json"),
                JsonSerializer.SerializeToUtf8Bytes(project, StudioWorkspace.Json));
            var html = await host.GetAsync($"/manuscripts/{project.Id}/play");
            var start = html.IndexOf("<details class=\"perspective-timeline\"", StringComparison.Ordinal);
            Check.That(start >= 0, "Studio shows the preview's active perspective");
            var section = html[start..html.IndexOf("</details>", start, StringComparison.Ordinal)];
            var text = WebUtility.HtmlDecode(section);
            Check.That(text.Contains("Sol") && text.Contains("Ira") && text.Contains("only a guess") &&
                text.Contains("Current") && text.Contains("Earlier") && text.Contains(earlier) &&
                text.Contains(later) && text.Contains(guess) && !section.Contains("<cancelled>") &&
                !section.Contains("neighbour") && !section.Contains("data-voice") && !section.Contains("<form"),
                "Studio separates the active character's changing belief from a guess about a named listener");
        }
        finally { root.Delete(true); }
    }
}
