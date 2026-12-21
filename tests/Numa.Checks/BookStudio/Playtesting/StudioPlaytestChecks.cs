using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StudioPlaytestChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-playtest-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var project = new StudioProject(Guid.NewGuid(), "The boat", "Writer", "boat", "1.0", "1930", "Kit",
                "boat.md", 1, 1, 1, DateTimeOffset.UtcNow, Build: "draft-1");
            var book = OpportunityChecks.TimedEdition();
            const string recall = "role.dock.remember";
            book.Rules.Add(new() { Scenes = ["dock"], Action = new()
                { Id = recall, Label = "Remember the words", Passage = "The words return." } });
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(host.Workspace.BuildPath(project), book);
            await File.WriteAllBytesAsync(Path.Combine(host.Workspace.Folder(project.Id), "project.json"),
                JsonSerializer.SerializeToUtf8Bytes(project, StudioWorkspace.Json));
            var edition = catalog.Current(project.BookId);
            var path = $"/manuscripts/{project.Id}/play";
            var key = $"studio-reading:{project.Id:D}:{project.Build}";
            var opening = PreviewNavigation.Open(edition, StoryEngine.Start(edition.Book));
            Check.That(PlaytestTurn.Recent(edition, opening).Count == 0, "an opening is not a completed action");
            opening.Moments[0] = opening.Moments[0] with { Menu =
                [new("repair", "Repair the sail"), new("walk", "Walk home"), new("measure", "Check the water level")] };
            var paused = await PreviewNavigation.AdvanceAsync(edition, opening, "repair", null, () => null);
            var first = PlaytestTurn.Recent(edition, paused).Single();
            Check.That(first is { Number: 1, Minutes: 3, Typed: false, OtherSuggestions: ["Walk home", "Check the water level"] },
                "use the three minutes until the interruption and the actual menu, excluding the chosen repair");
            var before = paused.Moments[0];
            var after = paused.Moments[1];
            PlaytestTurn Review(Moment prior) => PlaytestTurn.Recent(edition, paused with { Moments = [prior, after] }).Single();
            Check.That(Review(before with { Menu = null }).OtherSuggestions.Count == 0 &&
                Review(before with { Menu = [new("unseen", "Secret exit")] }).OtherSuggestions.Count == 0 &&
                Review(before with { ReadThrough = 1 }).OtherSuggestions.Count == 0 &&
                Review(before with { Minute = 4 }).Minutes == null && Review(before with { Minute = 3 }).Minutes == 0,
                "skip missing, unoffered and partial menus and distinguish unknown time from zero minutes");
            var oldTurn = paused.State.Turns.Single();
            var older = paused with
            {
                State = paused.State with { Turns = [oldTurn with { Offered = [.. oldTurn.Offered!, recall] }] },
                Moments = [before with { Menu = [.. before.Menu!, new(recall, "Remember the words")] }, after]
            };
            Check.That(PlaytestTurn.Recent(edition, older).Single().OtherSuggestions.SequenceEqual(first.OtherSuggestions),
                "omit shared reading controls even when an older save recorded them among the offers");
            var typed = await PreviewNavigation.AdvanceAsync(edition, paused, null, "wait 5 minutes", () => null);
            typed.Moments[^1] = typed.Moments[^1] with { Request = "private request", Title = "private title", Text = "private prose" };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(typed.State);
            var moments = JsonSerializer.SerializeToUtf8Bytes(typed.Moments);
            host.Session.Set(key, bytes);
            host.Session.Set(key + ":moments", moments);
            var html = await host.GetAsync(path);
            Check.That(html.Contains("Year 7") && html.Contains("Other suggestions (2)") && html.Contains("Turn 2 ·") &&
                html.Contains("Turn order") && html.Contains("data-origin-scene") &&
                html.IndexOf("Turn 2 ·", StringComparison.Ordinal) < html.IndexOf("Turn 1 ·", StringComparison.Ordinal) &&
                html.Contains("3 min") && html.Contains("Check the water level"), "render the calendar, newest turns and saved options");
            var url = WebUtility.HtmlDecode(Regex.Match(html, "href=\"([^\"]*handler=PlaytestLog[^\"]*)\"").Groups[1].Value);
            Check.That(url.StartsWith(path + "?", StringComparison.Ordinal), "the export belongs to the active build");
            var log = await host.GetAsync(url);
            Check.That(host.Headers.ContentType.ToString().StartsWith("text/plain", StringComparison.Ordinal) &&
                host.Headers.ContentDisposition.ToString().Contains("numa-playtest-turn-2.txt") &&
                host.Headers.CacheControl.ToString().Contains("private") && log.Contains("Year 7") &&
                log.Contains(edition.Digest) && log.Contains("From · " + first.Origin.Scene) &&
                log.Contains("Turn 1 ·") && log.IndexOf("Turn 1 ·", StringComparison.Ordinal) < log.IndexOf("Turn 2 ·", StringComparison.Ordinal) &&
                log.Contains("3 min") && log.Contains("Also offered · Check the water level") && log.Contains("Typed action") &&
                !log.Contains("private") && !log.Contains(typed.State.Id.ToString()) && !log.Contains("Measure the tide"),
                "export chronological labels and actual elapsed times without raw requests, private text or hidden options");
            await host.GetAsync(url.Replace("revision=2", "revision=1"), 409);
            await host.GetAsync(url.Replace("build=draft-1", "build=old"), 409);
            await host.GetAsync(url.Replace(typed.State.Id.ToString(), Guid.NewGuid().ToString()), 409);
            Check.That(host.Session.Get(key)!.SequenceEqual(bytes) && host.Session.Get(key + ":moments")!.SequenceEqual(moments),
                "downloading or following stale links cannot move the playtest");
            host.Session.Clear();
            await host.GetAsync(url, 404);
            Check.That(!host.Session.Keys.Any(), "expired exports cannot create a new playtest");

            var longRun = typed;
            for (var i = 0; i < 50; i++)
                longRun = await PreviewNavigation.AdvanceAsync(edition, longRun, null, "Measure the tide", () => null);
            var turns = PlaytestTurn.Recent(edition, longRun);
            Check.That(longRun.Moments.Count == 48 && turns.Count == 47 && turns[0].Number == 6 &&
                turns[^1].Number == 52 && turns.All(t => t.Minutes == 2),
                "keep turn numbers and durations aligned as older moments expire");
            var rail = new PublishedBook(StudioPickerChecks.Edition(), new(), "rail", new Dictionary<string, string>());
            var picker = PreviewNavigation.Open(rail, rail.StartReading(PovChoices.PickerScenario(rail.Book)));
            var selected = await PreviewNavigation.AdvanceAsync(rail, picker, "follow-ada", null, () => null);
            var selection = PlaytestTurn.Recent(rail, selected).Single();
            Check.That(selection is { ChapterNumber: null, Origin.Chapter: "Character selection",
                Destination: { Chapter: "Chapter 1", Viewpoint: "Ada" }, OtherSuggestions.Count: 0 },
                "a viewpoint selection records the reached role without relabeling the picker or suggesting other routes");
            Console.WriteLine("Passed Studio playtest clocks, interrupted actions, menu retention, log privacy and stale downloads.");
        }
        finally { root.Delete(true); }
    }
}
