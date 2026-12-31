using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StudioPickerChecks
{
    internal static BookEdition Edition()
    {
        var picker = new Scene { Id = "choose-viewpoint", Chapter = 1, Title = "Opening", Location = "Station", Passage = "Choose a traveller." };
        var book = new BookEdition
        {
            Id = "railway", Edition = "1.0", Title = "Night train", Author = "Writer", Cover = "cover.png",
            Description = "A journey through the hills.", StartScene = picker.Id, Scenes = [picker]
        };
        void Route(string id, string name, int first, int? last = null)
        {
            book.Characters.Add(new() { Id = id, Name = name, Aliases = ["Traveller " + id],
                PublicDescription = "Chef d’équipe. A passenger on the train.", ViewpointTraits = ["Unrevealed motive"] });
            book.Scenarios.Add(new() { Id = "as-" + id, Title = name, Scene = id });
            picker.Actions.Add(new() { Id = "follow-" + id, Label = "Follow " + name, To = id, Passage = "The train leaves." });
            Scene Stop(string key, int chapter, string? next) => new()
            {
                Id = key, Title = "Unrevealed destination", Chapter = chapter, ViewpointId = id, ViewpointName = name,
                Location = "Train", Passage = "The train whistles.", Ending = next == null,
                Actions = next == null ? [] : [new() { Id = "to-" + next, Label = "Continue", Passage = "I wait.", To = next }]
            };
            book.Scenes.Add(Stop(id, first, last == null ? id + "-end" : id + "-next"));
            if (last is int chapter) book.Scenes.Add(Stop(id + "-next", chapter, id + "-end"));
            book.Scenes.Add(Stop(id + "-end", last ?? first, null));
        }
        Route("west", "Zoe", 1);
        foreach (var name in new[] { "Ben", "Cal", "Dan", "Ian", "Kay" }) Route(name.ToLowerInvariant(), name, 1);
        Route("east", "Zoe", 1);
        Route("ada", "Ada", 1, 3);
        Route("ada-south", "Ada", 2);
        return book;
    }

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-picker-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var book = Edition();
            var project = new StudioProject(Guid.NewGuid(), book.Title, book.Author, book.Id, book.Edition, "1930", "Ada",
                "railway.md", 3, 3, 3, DateTimeOffset.UtcNow, Build: "draft-1");
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(host.Workspace.BuildPath(project), book);
            await File.WriteAllBytesAsync(Path.Combine(host.Workspace.Folder(project.Id), "project.json"),
                JsonSerializer.SerializeToUtf8Bytes(project, StudioWorkspace.Json));
            var edition = catalog.Current(book.Id) with { Metadata = new() { ChapterLabels = ["I", "II", "III"] } };
            var roles = PovChoices.ForOpening(book, book.Scenes[0]).ToArray();
            var first = StudioPicker.Browse(edition, roles);
            Check.That(first.Total == 9 && first.Pages == 2 && first.Choices.First().Person.Id == "west" &&
                first.Names["west"].Contains("Route 1") && first.Names["east"].Contains("Route 2") &&
                first.Names["ada"].Contains("chapter I)") && first.Names["ada-south"].Contains("chapter II)"),
                "book order and repeated names use opening labels and stable numbers before pagination");
            var alias = StudioPicker.Browse(edition, roles, "traveller East", page: 99);
            Check.That(alias.Page == 1 && alias.Choices.Single().Action.Id == "follow-east" &&
                alias.Names["east"] == first.Names["east"], "filtering by alias preserves the original route number and selection");
            Check.That(StudioPicker.Browse(edition, roles, chapter: 2).Choices.Single().Person.Id == "ada-south" &&
                StudioPicker.Browse(edition, roles, "d'equipe", chapter: 3, length: "many").Choices.Single().Person.Id == "ada" &&
                StudioPicker.Browse(edition, roles, order: "coverage").Choices.First().Person.Id == "ada",
                "match actual covered chapters, search public roles and sort by chapter count");
            Check.That(StudioPicker.Browse(edition, roles, "Unrevealed").Total == 0 &&
                first.Names.Values.All(n => !n.Contains("Unrevealed")), "never use private traits or the destination scene title");

            var path = $"/manuscripts/{project.Id}/play";
            var key = $"studio-reading:{project.Id:D}:{project.Build}";
            var html = WebUtility.HtmlDecode(await host.GetAsync(path + "?CastQuery=equipe&CastChapter=1&CastLength=one&CastOrder=name"));
            Check.That(html.Contains("7 routes") && html.Contains("Page 1 of 2") && html.Contains("follow-west") &&
                !html.Contains("follow-east") && !html.Contains("follow-ada") && !html.Contains("Unrevealed"),
                "the rendered chapter filter and route-length filter leave excluded choices out of the action menu");
            var initial = host.Session.Get(key)!;
            var more = Regex.Match(html, "href=\"([^\"]+)\"[^>]*>More characters</a>").Groups[1].Value;
            Check.That(more.Contains("CastPage=2") && more.Contains("CastChapter=1") && more.Contains("CastQuery=equipe") &&
                more.Contains("CastLength=one") && more.Contains("CastOrder=name"), "the pager keeps the full route query");
            var second = WebUtility.HtmlDecode(await host.GetAsync(more));
            var empty = await host.GetAsync(path + "?CastChapter=2&CastLength=many");
            Check.That(second.Contains("Zoe (Route 2") && second.Contains("follow-east") && !second.Contains("follow-west") &&
                empty.Contains("No matching characters.") && empty.Contains("Clear filters") &&
                initial.SequenceEqual(host.Session.Get(key)!), "browsing and empty filters preserve the saved reading");
            Console.WriteLine("Passed Studio public role, chapter gaps, scene count, route order, duplicate names and paging.");
        }
        finally { root.Delete(true); }
    }

    internal static void GoldRush(BookCatalog current)
    {
        var edition = current.Current(Program.NikaId);
        var book = edition.Book;
        var roles = PovChoices.ForOpening(book, book.Scenes.Single(s => PovChoices.IsPicker(book, s))).ToArray();
        var picker = StudioPicker.Browse(edition, roles, order: "coverage");
        Check.That(picker.Total == roles.Length && picker.Pages > 1 &&
            edition.Coverage(picker.Choices.First().Person.Id).Count == roles.Max(r => edition.Coverage(r.Person.Id).Count),
            "Nika opens the most extensively covered viewpoints first on request");
        foreach (var group in roles.GroupBy(r => r.Person.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            Check.That(group.Select(r => picker.Names[r.Person.Id]).Distinct().Count() == group.Count(),
                "Nika same-name routes have distinct public presentation");
        foreach (var name in new[] { NikaPlaytest.Max, NikaPlaytest.Karla })
        {
            var role = roles.Single(r => r.Person.Name == name);
            var chapter = edition.Coverage(role.Person.Id).Runs.Last().Last;
            Check.That(StudioPicker.Browse(edition, roles, name, chapter).Choices.Any(r => r.Action.Id == role.Action.Id),
                "the last covered chapter still selects the correct Nika opening for " + name);
        }
        Console.WriteLine($"Passed Studio search and labels across {picker.Total} Nika routes.");
    }
}
