using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StudioRouteChecks
{
    internal static BookEdition Edition()
    {
        var book = new BookEdition
        {
            Id = "studio-routes", Edition = "1.0", FormatVersion = 12, Title = "The crossing", Author = "Writer",
            Description = "A rail journey.", Cover = "cover.png", StartScene = "entrance", IncidentalPolicy = new(),
            NarrativeStyle = new() { Tense = "Past", Perspective = "First person", Tone = "Plain" },
            Facts = [new() { Id = "stamp", Kind = "event", Label = "Private condition", ReaderVisible = false }],
            Scenes = [
                new() { Id = "entrance", Title = "The station", Location = "Station", Chapter = 1, ViewpointName = "Kit",
                    Passage = "The railway opened at dawn.",
                    Actions = [new() { Id = "walk", Label = "Walk to the window", Passage = "I cross the hall.", To = "booth" },
                        new() { Id = "run", Label = "Run to the window", Passage = "I run.", To = "booth" }] },
                new() { Id = "booth", Title = "The ticket booth", Location = "Station", Chapter = 1, ViewpointName = "Kit",
                    Passage = "The clerk holds out his hand.",
                    Actions = [new() { Id = "stamp-pass", Label = "Stamp the pass", Passage = "He stamps it.",
                            Add = ["stamp"], Minutes = 6, To = "platform" },
                        new() { Id = "keep-pass", Label = "Keep the pass", Passage = "I keep it.", Minutes = 2, To = "platform" }] },
                new() { Id = "platform", Title = "The platform", Location = "Station", Chapter = 2, ViewpointName = "Kit",
                    Passage = "The train is waiting.",
                    Actions = [new() { Id = "board", Label = "Step aboard", Passage = "I sit down.", To = "halt-1" },
                        new() { Id = "upgrade", Label = "Ask for an upgrade", Passage = "I ask.", Requires = ["stamp"], To = "halt-1" }] }
            ]
        };
        for (var n = 1; n <= 13; n++)
            book.Scenes.Add(new() { Id = $"halt-{n}", Title = $"Stop {n}", Location = "Train", Chapter = n + 2,
                ViewpointName = "Kit", Passage = "The carriage rattles.",
                Actions = [new() { Id = $"wait-{n}", Label = "Wait for the next stop", Passage = "We roll on.",
                    To = n == 13 ? "end" : $"halt-{n+1}" }] });
        book.Scenes.Add(new() { Id = "end", Title = "Home", Location = "Home", ViewpointName = "Kit",
            Chapter = 16, Passage = "I have arrived.", Ending = true });
        return book;
    }

    internal static async Task<(StudioProject Project, PublishedBook Edition)> InstallAsync(StudioWorkspace workspace, BookEdition book)
    {
        var chapters = Math.Max(1, book.Scenes.Max(s => s.Chapter));
        var project = new StudioProject(Guid.NewGuid(), book.Title, book.Author, book.Id, book.Edition, "1930", "",
            "source.md", chapters, chapters, chapters, DateTimeOffset.UtcNow, Build: "draft-1");
        var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(workspace.BuildPath(project), book);
        var source = new ImportedBook("source.md", "hash", chapters,
            Enumerable.Range(1, chapters).Select(n => new ImportedChapter(n, $"Part {n}", [new($"p{n}", n, n, "At the station.")])).ToList(), []);
        var folder = workspace.Folder(project.Id);
        await File.WriteAllBytesAsync(Path.Combine(folder, "project.json"), JsonSerializer.SerializeToUtf8Bytes(project, StudioWorkspace.Json));
        await File.WriteAllBytesAsync(Path.Combine(folder, "source.json"), JsonSerializer.SerializeToUtf8Bytes(source, StudioWorkspace.Json));
        return (project, catalog.Current(book.Id));
    }

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-route-scenes-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var (project, published) = await InstallAsync(host.Workspace, Edition());
            var path = $"/manuscripts/{project.Id}/review?tab=routes";
            async Task<string> Page(string query) => WebUtility.HtmlDecode(await host.GetAsync(path + query));
            var filters = "&pattern=mixed&minGap=13&routeOrder=chapters&inspectRole=protagonist";
            var list = await Page(filters);
            Check.That(list.Contains("3 of 16 scenes") && list.Contains("Page 1 of 2") &&
                list.Contains("Longest stretch without alternatives") && !list.Contains("Private condition"),
                "summarize the longest stretch and include conditional actions without their underlying evidence");
            var url = Regex.Matches(list, "href=\"([^\"]*compareScene=[^\"]*)\"").Select(m => m.Groups[1].Value)
                .Single(link => link.Contains("compareScene=booth"));
            Check.That(url.Contains("pattern=mixed") && url.Contains("minGap=13") && url.Contains("routeOrder=chapters"),
                "keep the review filters on a scene-specific comparison link");
            var result = WebUtility.HtmlDecode(await host.GetAsync(url));
            Check.That(result.Contains("First 6 min") && result.Contains("Second 2 min") &&
                result.Contains("Ask for an upgrade") && result.Contains("name=\"compareScene\" value=\"booth\"") &&
                result.Contains("Show differences only") && result.Contains("Shared action · Step aboard") &&
                result.Contains("Both readings before the decision") && !result.Contains("Private condition"),
                "play the second decision in the same chapter, expose a verified option, preserve the selected scene");
            var evidenceUrl = Regex.Match(result, "href=\"([^\"]*handler=ComparisonEvidence[^\"]*)\"").Groups[1].Value;
            var json = await host.GetAsync(evidenceUrl);
            using var evidence = JsonDocument.Parse(json);
            var exported = evidence.RootElement;
            Check.That(exported.GetProperty("version").GetInt32() == 1 &&
                exported.GetProperty("bookId").GetString() == published.Book.Id &&
                exported.GetProperty("editionDigest").GetString() == published.Digest &&
                exported.GetProperty("decision").GetProperty("sceneId").GetString() == "booth" &&
                !json.Contains("Private condition") && !json.Contains("The clerk holds out his hand"),
                "download a versioned trace for the exact edition without hidden conditions or manuscript text");
            static string Id(JsonElement step) => step.GetProperty("actionId").GetString()!;
            var approach = exported.GetProperty("approach").EnumerateArray().Select(Id).ToArray();
            foreach (var side in new[] { "first", "second" })
            {
                var branch = exported.GetProperty(side);
                var replay = await MatchedHistory.ReplayAsync(published, exported.GetProperty("scenarioId").GetString(),
                    approach.Append(Id(branch.GetProperty("decision"))).Concat(branch.GetProperty("return").EnumerateArray().Select(Id))
                        .Concat(branch.GetProperty("shared").EnumerateArray().Select(Id)));
                var checkpoint = exported.GetProperty("checkpoints").EnumerateArray().Last().GetProperty(side);
                Check.That(replay.State.SceneId == checkpoint.GetProperty("sceneId").GetString(),
                    "the downloadable actions replay to the recorded checkpoint");
            }
            await host.GetAsync(evidenceUrl.Replace(published.Digest, "old"), 409);
            await VerifyEvidenceAsync(host, published, root.FullName, path, json);
            var last = await Page(filters + "&scenePage=99");
            Check.That(last.Contains("Page 2 of 2") && last.Contains("Stop 13") && !last.Contains("compareScene=booth"),
                "clamp the scenes page without dropping the final visits");
            var chapter = await Page(filters + "&chapter=1");
            Check.That(chapter.Contains("compareScene=booth") && !chapter.Contains("compareScene=platform") &&
                (await Page("&pattern=mixed&minGap=14")).Contains("No records match") &&
                (await Page("&pattern=every")).Contains("No records match"), "combine chapter, pattern and minimum gap");
            var rejected = await MatchedHistory.SearchRouteAsync(published, "protagonist", null, null, default, 2, "booth");
            var missing = await MatchedHistory.SearchRouteAsync(published, "protagonist", null, null, default, targetScene: "missing");
            var wrongRole = await MatchedHistory.SearchRouteAsync(published, "guest", null, null, default, targetScene: "booth");
            Check.That(rejected.Comparison == null && missing.Comparison == null && wrongRole.Comparison == null,
                "never substitute an unrelated choice when a target is stale or mismatched");
            var (rail, _) = await InstallAsync(host.Workspace, StudioPickerChecks.Edition());
            var railway = $"/manuscripts/{rail.Id}/review?tab=routes";
            var ordered = await host.GetAsync(railway + "&routeOrder=name");
            var repeated = await host.GetAsync(railway + "&pattern=repeated");
            Check.That(ordered.IndexOf("<h3>Ada</h3>", StringComparison.Ordinal) >= 0 &&
                ordered.IndexOf("<h3>Ada</h3>", StringComparison.Ordinal) < ordered.IndexOf("<h3>Ben</h3>", StringComparison.Ordinal) &&
                repeated.Contains("<h3>Ada</h3>") && !repeated.Contains("<h3>Ben</h3>"),
                "sort correctly and find repeated menus even when a route also has no paired choices");
            Console.WriteLine("Passed Studio route patterns, coverage, gaps, scene paging and exact decision targeting.");
        }
        finally { root.Delete(true); }
    }

    private static async Task VerifyEvidenceAsync(StudioReviewHost host, PublishedBook edition, string folder, string path, string json)
    {
        var file = Path.Combine(folder, "replay.json");
        await File.WriteAllTextAsync(file, json);
        var replay = await RouteEvidence.ReplayAsync(edition, file);
        Check.That(replay is { Passed: true, Checkpoints: > 1, VerifiedChoices: 1 }, "verify a downloaded Studio comparison offline");
        Check.That((await RouteEvidence.ReplayAsync(edition with { Digest = "other" }, file)).Failure is { Phase: "edition" },
            "bind evidence to its package before applying actions");

        async Task<RouteReplayFailure?> ChangeAsync(Action<JsonNode> edit)
        {
            var data = JsonNode.Parse(json)!;
            edit(data);
            await File.WriteAllTextAsync(file, data.ToJsonString());
            return (await RouteEvidence.ReplayAsync(edition, file)).Failure;
        }

        Check.That(await ChangeAsync(data => data["approach"]![0]!["actionId"] = "Walk to the window")
            is { Phase: "approach", Step: 1 }, "an action label cannot substitute for a recorded ID");
        Check.That(await ChangeAsync(data => data["first"]!["decision"]!["label"] = "Changed label")
            is { Phase: "decision", Reading: 1 }, "report a changed action label at the proper reading and stage");
        Check.That(await ChangeAsync(data => data["checkpoints"]![1]!["second"]!["sceneId"] = "elsewhere")
            is { Phase: "checkpoint", Reading: 2, Step: 1 }, "a destination mismatch identifies the failing checkpoint");
        Check.That(await ChangeAsync(data => data["checkpoints"]![0]!["differences"] = new JsonArray())
            is { Phase: "checkpoint", Step: 0 }, "compare visible difference categories at the initial fork");
        Check.That(await ChangeAsync(data => data["verifiedChoices"]![0]!["reading"] = 2)
            is { Phase: "opportunity", Reading: 2, Step: 0 }, "retest both acceptance and rejection of the exclusive action");
        Check.That(await ChangeAsync(data => data["first"]!["elapsedMinutes"] = 100)
            is { Phase: "duration", Reading: 1 }, "verify each branch's elapsed story minutes");
        await Check.ThrowsAsync<InvalidDataException>(() => ChangeAsync(data => data["version"] = 2), "reject unsupported evidence versions");
        await Check.ThrowsAsync<InvalidDataException>(() => ChangeAsync(data => data["checkpoints"]![0]!["step"] = 1),
            "reject a malformed checkpoint sequence before replay");
        await Check.ThrowsAsync<JsonException>(() => ChangeAsync(data => data["unrecognized"] = true), "reject unknown properties");
        await Check.ThrowsAsync<InvalidDataException>(async () =>
        {
            await using var oversized = new MemoryStream(new byte[RouteEvidence.MaximumBytes + 1]);
            await RouteEvidence.ReplayAsync(edition, oversized, default);
        }, "bound the comparison evidence before parsing");
        var form = await host.GetAsync(path);
        var token = Regex.Match(form, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var cookie = host.Headers.SetCookie.Single()!.Split(';')[0];
        var endpoint = path[..path.IndexOf('?')] + "?handler=ReplayEvidence";
        var session = host.Session.Keys.ToArray();
        var success = await host.PostEvidenceAsync(endpoint, json, edition.Digest, token, cookie);
        var badFormat = await host.PostEvidenceAsync(endpoint, "{}", edition.Digest, token, cookie);
        var stale = await host.PostEvidenceAsync(endpoint, json, "stale", token, cookie);
        var changed = JsonNode.Parse(json)!;
        changed["verifiedChoices"]![0]!["reading"] = 2;
        var mismatch = await host.PostEvidenceAsync(endpoint, changed.ToJsonString(), edition.Digest, token, cookie);
        Check.That(success.Contains("and 1 exclusive choice offline") &&
            badFormat.Contains("Expected version 1 Studio comparison evidence") &&
            stale.Contains("The edition changed") && mismatch.Contains("Replay stopped during opportunity") &&
            mismatch.Contains("Reading 2") && host.Session.Keys.SequenceEqual(session),
            "the Studio form reports replay and input failures without starting or changing a preview session");
        Console.WriteLine("Passed offline comparison replay, mismatch reports, input bounds and Studio uploads.");
    }

    internal static void Coverage(PublishedBook edition)
    {
        var routes = RouteReview.Profiles(edition.Book).ToArray();
        foreach (var route in routes)
        {
            Check.That(route.ChoiceCounts.Length == route.Scenes.Length &&
                route.ChoiceCounts.Count(n => n >= 2) == route.PairedScenes &&
                route.GapStart + route.LongestGap <= route.Scenes.Length &&
                route.ChoiceCounts.Skip(route.GapStart).Take(route.LongestGap).All(n => n < 2),
                "every highlighted scene belongs to the reviewed route and lacks a pair");
        }
        var summary = RouteReview.Inspect(edition.Book);
        Check.That(summary.Viewpoints == routes.Length && summary.WithoutChoices == routes.Count(r => r.ChoiceCounts.All(n => n == 0)),
            "the per-scene inspection and the edition summary agree");
        Console.WriteLine($"{edition.Book.Title} {edition.Book.Edition}: {summary.Viewpoints} character routes, " +
            $"{summary.WithoutChoices} with no scene choices, {summary.WithoutAlternatives} without a pair, " +
            $"longest stretch {summary.LongestGap} scenes.");
    }
}
