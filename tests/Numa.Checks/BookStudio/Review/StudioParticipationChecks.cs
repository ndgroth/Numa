using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Numa.BookStudio;
using Numa.BookStudio.Pages;

namespace Numa.Checks;

internal static class StudioParticipationChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("participation-review-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var workspace = host.Workspace;
            var (project, proposals) = CreateDraft(workspace);
            var id = project.Id;
            var witnesses = new ParticipationModel(workspace)
            {
                Capability = "witness", Viewpoint = "dana", Presence = "new", Evidence = "scene", Number = 2
            };
            Check.That(await witnesses.OnGetAsync(id, default) is PageResult && witnesses.Total == 13 &&
                witnesses.Pages == 2 && witnesses.Number == 2 &&
                witnesses.Selected.Length == 0, "filter participation before paging without selecting suggested roles");
            var lastKey = proposals.Single(c => c.SceneIndex == 12 && c.Name == "Rob").Key;
            witnesses.Selected = [lastKey];
            witnesses.Number = 1;
            Check.That(await witnesses.OnPostAsync(id, project.Draft!, default) is ObjectResult { StatusCode: 409 },
                "reject a selection from another page of the same participation review");
            witnesses.Selected = [proposals.Single(c => c.SceneIndex == 0 && c.Name == "Rob").Key];
            witnesses.Capability = "present";
            witnesses.Presence = "existing";
            Check.That(await witnesses.OnPostAsync(id, project.Draft!, default) is ObjectResult { StatusCode: 409 } &&
                witnesses.Total == 13 &&
                workspace.Project(id).Draft == project.Draft, "reject a filtered-out role and preserve the original draft");
            var applied = new ParticipationModel(workspace)
            {
                Applied = true, Capability = "listener", Viewpoint = "rob", Presence = "existing", Evidence = "exchange"
            };
            Check.That(await applied.OnGetAsync(id, default) is PageResult && applied.Total == 1,
                "find an applied listener by exact viewpoint, presence and exchange");
            applied.Capability = "speaker";
            Check.That(await applied.OnGetAsync(id, default) is PageResult && applied.Total == 1,
                "one role can match multiple capabilities");
            applied.Viewpoint = "dana";
            Check.That(await applied.OnGetAsync(id, default) is PageResult && applied.Total == 0 &&
                applied.Imported == 1 && applied.Proposed == 26, "preserve book totals when no role matches");
            applied.Viewpoint = "rob";
            applied.Evidence = "scene";
            Check.That(await applied.OnGetAsync(id, default) is PageResult && applied.Total == 0,
                "separate direct scene evidence from a continuous exchange");
            foreach (var invalid in new ParticipationModel[]
            {
                new(workspace) { Capability = "other" }, new(workspace) { Viewpoint = "dan" },
                new(workspace) { Presence = "other" }, new(workspace) { Evidence = "other" }
            })
                Check.That(await invalid.OnGetAsync(id, default) is BadRequestResult, "reject invalid participation filters");

            Task<string> Render(string query) => host.GetAsync($"/manuscripts/{id}/participation" + query);
            var html = await Render("?capability=witness&viewpoint=dana&presence=new&evidence=scene&number=2");
            Check.That(html.Contains("data-description=\"Rob") && html.Contains(lastKey) && html.Contains("participation.js") &&
                html.Contains("participation-preview") && html.Contains("__RequestVerificationToken") &&
                !html.Contains("checked=\"checked\"") && html.Contains("Direct scene evidence") &&
                html.Split("#station").Length == 3 && html.Contains("Previous") &&
                html.Split("capability=witness").Length >= 5 && html.Contains("viewpoint=dana") &&
                html.Contains("presence=new") && html.Contains("evidence=scene"),
                "keep filters across tabs, paging and submission, link both citations and start with no selections");
            var history = await Render("?applied=true&evidence=exchange");
            Check.That(history.Contains("Continuous exchange leading") && history.Contains("Already present") && history.Contains("<h3>Uma</h3>") &&
                !history.Contains("name=\"Selected\"") && !history.Contains("participation.js"),
                "show applied evidence with no controls for applying it again");
            var (signalProject, _) = CreateDraft(workspace, signal: true);
            var nonverbal = await host.GetAsync($"/manuscripts/{signalProject.Id}/participation?evidence=signal&capability=speaker");
            Check.That(nonverbal.Contains("<h3>Uma</h3>") && !nonverbal.Contains("<h3>Rob</h3>") &&
                nonverbal.Contains("Includes an attributed nonverbal response") && nonverbal.Contains("Can respond") &&
                nonverbal.Contains("Uma nodded to Dana"), "filter attributed signals while keeping the cited gesture visible");
            Console.WriteLine("Passed participation filters, selection boundaries, source links and review preview.");
        }
        finally { root.Delete(true); }
    }

    private static (StudioProject, IReadOnlyList<ParticipationChange>) CreateDraft(StudioWorkspace workspace, bool signal = false)
    {
        var project = new StudioProject(Guid.NewGuid(), "Last train", "Writer", "station", "1.0", "1930", "Dana",
            "station.md", 1, 1, 1, DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N"));
        var cue = new StudioEvidence("station", signal ? "Dana waved to Uma, and Uma nodded to Dana. Rob looked at Dana." :
            "Dana watched Uma. Rob looked at Dana.");
        var other = new StudioEvidence("platform", "Rob nodded.");
        var source = new ImportedBook("station.md", "hash", 1, [new(1, "The platform",
            [new("station", 1, 1, cue.Quote), new("platform", 1, 2, other.Quote)])], []);
        var scene = new AdaptedScene(1, 1, "dana", "Last train", "Station", cue.Quote, ["uma"], [], [cue], [], []);
        var exchange = scene with
        {
            Viewpoint = "rob", Passage = other.Quote, Evidence = [other],
            Participants = [new("uma", false, null, [other])
            {
                CanConverse = true, HearsSpeech = true, ImportedRole = new(other, false) { FromExchange = true }
            }]
        };
        var draft = new StudioDraft(new("1930", "Station", ["The railway runs on steam."], [], [cue]),
            [new("dana", "Dana", [], "A guard.", "", "", [cue]),
             new("rob", "Rob", [], "An engineer.", "", "", [cue]),
             new("uma", "Uma", [], "A conductor.", "", "", [cue])],
            [.. Enumerable.Range(1, 13).Select(i => scene with { Order = i }), exchange]);
        var folder = Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
        void Save(string path, object value) => File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(value, StudioWorkspace.Json));
        Save(Path.Combine(folder, "project.json"), project);
        Save(Path.Combine(folder, "source.json"), source);
        Save(workspace.DraftPath(project), draft);
        return (project, new ParticipationImport(draft, source).Find());
    }
}
