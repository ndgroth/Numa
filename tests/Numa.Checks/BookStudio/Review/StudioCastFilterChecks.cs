using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Numa.BookStudio;

namespace Numa.Checks;

internal static class StudioCastFilterChecks
{
    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-cast-filters-");
        try
        {
            await using var host = new StudioReviewHost(temp);
            var workspace = host.Workspace;
            var project = new StudioProject(Guid.NewGuid(), "Harbour", "Writer", "harbour", "1.0", "1932", "Iva",
                "Harbour.pdf", 4, 4, 5, DateTimeOffset.UtcNow, Draft: "v1", Build: "v1");
            var folder = workspace.Folder(project.Id);
            var authoring = Directory.CreateDirectory(Path.Combine(workspace.BuildPath(project), "authoring")).FullName;
            static Task Save<T>(string file, T value) =>
                File.WriteAllBytesAsync(file, JsonSerializer.SerializeToUtf8Bytes(value, StudioWorkspace.Json));
            await Save(Path.Combine(folder, "project.json"), project);
            await Save(workspace.DraftPath(project), new StudioDraft(new("1932", "Harbour", [], [], []), [], []));
            var profile = new CastRelationship("iva", "Iva", "lee", "Lee", "Ch. 1–3", 1, 3, [1],
                new Dictionary<string, string> { ["reliance"] = "High & rising", ["trust"] = "9/10" },
                "", "", "Iva/profile.md", "hash", "Lee", null, null, null);
            var records = new List<CastRelationship>
            {
                profile with { Period = "Level in the cited scenes", FromChapter = null, ToChapter = null, CitedChapters = [3] },
                profile with { SubjectId = null, Subject = "Stranger" },
                profile with { ConflictingRegisterEntry = new("Ch. 1–3", new Dictionary<string, string> { ["trust"] = "9" }, "", "") },
                profile with { SubjectId = null, Subject = "Visitor", ConflictingRegisterEntry = new("Ch. 1", profile.Levels, "", "") }
            };
            records.AddRange(Enumerable.Range(1, 9).Select(i => profile with { Actor = $"Iva {i}", ActorId = $"iva-{i}" }));
            await Save(Path.Combine(folder, CastRelationshipReport.FileName), new CastRelationshipReport(1, records, []));
            await Save(Path.Combine(authoring, CastIdentityReview.FileName), new CastIdentityReview(1, [new("lee", "Lee", [], null)],
                [new("pilot", "Pilot", "lee", "bound"), new("mate", "Mate", null, "scoped", new Dictionary<int, string> { [1] = "lee" }),
                 new("guest", "Guest", null, "unmatched"), new("host", "Host", null, "ambiguous"),
                 new("captain", "Captain", null, "quarantined")], [], []));

            var path = $"/manuscripts/{project.Id}/relationships";
            Task<string> Get(string url, int status = 200) => host.GetAsync(url, status);
            static string Link(string html, string label) =>
                WebUtility.HtmlDecode(Regex.Match(html, $"href=\"([^\"]+)\"[^>]*>{label}</a>").Groups[1].Value);

            var first = await Get(path + "?q=iva%20&Filters.ActiveChapter=2&Filters.CitedChapter=1" +
                "&Filters.ProfileTrait=reliance&Filters.ProfileRating=High%20%26%20rising");
            Check.That(first.Contains("Relationships (12)</h2>") && !first.Contains("id=\"relationship-0\"") &&
                first.Contains("id=\"relationship-8\"") && !first.Contains("id=\"relationship-9\"") &&
                Link(first, "Clear filters").Length > 0 && !Link(first, "Clear filters").Contains("Filters."),
                "combine both chapter filters with a name and a literal rating, then reset");
            var next = await Get(Link(first, "Next"));
            Check.That(next.Contains("Page 2 of 2") && next.Contains("id=\"relationship-12\"") &&
                Link(next, "Review story responses").Contains("/9/response"), "carry the original indices through pagination");
            var response = await Get(Link(next, "Review story responses"));
            var back = Link(response, "Back to relationship review");
            Check.That(back.EndsWith("#relationship-9") && back.Contains("Filters.ActiveChapter=2") &&
                back.Contains("Filters.CitedChapter=1") && back.Contains("Filters.ProfileTrait=reliance") &&
                back.Contains("Filters.ProfileRating=High%20%26%20rising") && back.Contains("q=iva") &&
                (await Get(back)).Contains("Page 2 of 2"), "return from response review to the same filtered page and card");
            Check.That((await Get(path + "?Filters.ActiveChapter=3&Filters.CitedChapter=3")).Contains("Relationships (1)</h2>") &&
                (await Get(path + "?Filters.CitedChapter=2")).Contains("Relationships (0)</h2>"),
                "cited scenes can be active, but an active period does not create citations");
            Check.That((await Get(path + "?Filters.ProfileTrait=trust&Filters.ProfileRating=9")).Contains("Relationships (0)</h2>") &&
                (await Get(path + "?Filters.ProfileRating=9")).Contains("Choose a profile trait") &&
                (await Get(path + "?Filters.ProfileTrait=trust&Filters.ConflictsOnly=true")).Contains("Relationships (2)</h2>"),
                "preserve rating scales and exclude register values from profile searches");
            var conflicts = await Get(path + "?Filters.UnresolvedOnly=true&Filters.ConflictsOnly=true");
            Check.That(conflicts.Contains("Relationships (1)</h2>") && conflicts.Contains("toward Visitor") &&
                !conflicts.Contains("Review story responses"), "unresolved subjects and conflicts intersect without enabling approvals");
            var roles = await Get(path + "?identities=true&Filters.UnresolvedOnly=true");
            Check.That(roles.Contains("Role identities (3)</h2>") && !roles.Contains("<h3>Mate</h3>") &&
                (await Get(path + "?identities=true&Filters.UnresolvedOnly=true&q=ambiguous")).Contains("Role identities (1)</h2>"),
                "unresolved role search includes quarantined, ambiguous and unmatched roles, excluding scoped bindings");
            await Get(path + "?Filters.ActiveChapter=bad", 400);
            await Get(path + "?Filters.CitedChapter=5001", 400);
            await Get(path + "?Filters.ProfileRating=" + new string('x', 81), 400);
            await Save(Path.Combine(folder,"source.json"),new ImportedBook("Harbour.pdf","harbour",4,[],[]));
            await Save(Path.Combine(folder,CastRelationshipReport.FileName),new CastRelationshipReport(1,
                [profile with { Period="Ch. 1",Levels=new Dictionary<string,string>{{"cruelty","High"},{"sadism","None shown"}} },
                 profile with { Period="Ch. 2",Levels=new Dictionary<string,string>{{"cruelty","Low"},{"sadism","Unknown"}} }],[])
                {Psychology=new Dictionary<string,ProfileAspect[]>{{"Iva",[new("privateIntentions",null,"Wait for the pilot.")]}}});
            var themes=WebUtility.HtmlDecode(await Get($"/manuscripts/{project.Id}/review?tab=themes&member=Iva"));
            Check.That(themes.Contains("Iva → Lee") && themes.Contains("Wait for the pilot.") &&
                themes.Contains("Trait changes by period") && themes.Contains("None shown") && themes.Contains("Unknown") &&
                themes.Contains("Review story responses") && themes.Contains("Ch. 2"),
                "the private directed matrix distinguishes an unobserved motive from an unknown one and links to review");
            var pair=WebUtility.HtmlDecode(await Get($"/manuscripts/{project.Id}/review?tab=themes"+
                "&firstTrait=cruelty&secondTrait=sadism&firstLevel=High&secondLevel=None%20shown"));
            Check.That(pair.Contains("2 paired periods") && pair.Contains("High and None shown, 1 period") &&
                pair.Contains("Low and Unknown, 1 period") && pair.Contains("Author profile · Ch. 1") &&
                !pair.Contains("Author profile · Ch. 2"),"cross-tabulated author ratings open exactly the selected evidence");
            Console.WriteLine("Passed Studio cast periods, citations, trait ratings, conflict and identity filters.");
        }
        finally { temp.Delete(true); }
    }
}
