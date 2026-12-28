using System.Net;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class SpecialistDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-specialist-display-");
        try
        {
            await using var host=new StudioReviewHost(root);
            var (source,draft,actor)=await SpecialistImportChecks.PrepareAsync(root.CreateSubdirectory("readings").FullName);
            var study=draft.Specialists!;
            var names=draft.Cast.ToDictionary(c=>c.Id,c=>c.Name);
            var project=new StudioProject(Guid.NewGuid(),"The second visit","Writer","specialist-display","1.0","",names[actor],
                source.FileName,source.PageCount,source.Chapters.Count,source.Chapters.Sum(c=>c.Paragraphs.Count),
                DateTimeOffset.UtcNow,Draft:"v1");
            var workspace=host.Workspace;
            var folder=Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            var manifest=Path.Combine(folder,"project.json");
            var draftFile=workspace.DraftPath(project);
            static Task Save<T>(string file,T value)=>
                File.WriteAllBytesAsync(file,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            await Save(manifest,project);
            await Save(Path.Combine(folder,"source.json"),source);
            await Save(draftFile,draft);
            async Task<string> View(string filter="specialists")=>WebUtility.HtmlDecode(await host.GetAsync(
                $"/manuscripts/{project.Id}/review?tab=editorial&editorialView="+filter));

            var overview=await View();
            Check.That(overview.Contains("Specialist readings") && overview.Contains("Disagreements</dt><dd>"+study.Disputes) &&
                overview.Contains("Format recoveries</dt><dd>"+study.Recoveries) &&
                !overview.Contains("In the current build") && !overview.Contains(study.Fingerprint),
                "private review distinguishes source judgements, recovered answers and effects in a current build");
            foreach (var finding in study.Findings)
            {
                var heading=finding.Decision switch
                {
                    "supported"=>"Supported interpretation",
                    "ambiguous"=>"Ambiguous reading",
                    _=>"Withheld interpretation"
                };
                var area=EditorialReview.SpecialistAreas.Single(a=>a.Id==finding.Area);
                var html=await View(finding.Area);
                Check.That(html.Contains(area.Label+" · "+heading) &&
                    study.Findings.Where(f=>f.Area!=finding.Area).All(f=>!html.Contains(
                        "class=\"review-kind\">"+EditorialReview.SpecialistAreas.Single(a=>a.Id==f.Area).Label+" · ")),
                    "the specialist filter isolates one discipline and reports its own verdict");
                foreach (var identity in new[]{finding.Viewpoint,finding.Participant}.OfType<string>())
                foreach (var chapter in new[]{finding.EarlierChapter,finding.Chapter}.Distinct())
                {
                    var page=await View(finding.Area+"&chapter="+chapter+"&q="+Uri.EscapeDataString(names[identity]));
                    Check.That(page.Contains(finding.Interpretation) && page.Contains(finding.Alternative) &&
                        page.Contains(finding.Reason) && page.Contains(finding.Earlier.Quote) && page.Contains(finding.Later.Quote) &&
                        page.Contains("#"+finding.Earlier.ParagraphId+"\"") && page.Contains("#"+finding.Later.ParagraphId+"\""),
                        "each participant and section leads to both readings and both exact source links");
                }
                if (finding.Recovered) Check.That(html.Contains("Evidence recovery"),"mark recovered evidence separately");
                if (finding.Disputed)
                {
                    var result=finding.Resolution switch
                    {
                        "primary"=>"favoured the first reading",
                        "alternative"=>"favoured the alternative",
                        _=>"disagreement remains open"
                    };
                    Check.That(html.Contains(result),"report the independent resolution without changing the original claims");
                }
                if (finding.Tendency==null) Check.That(!html.Contains("Possible response"),
                    "a literary interpretation alone cannot offer a change in behaviour");
                else Check.That(html.Contains("Possible response") && html.Contains(names[finding.Participant!]),
                    "a proposed response stays attached to the right speaker and listener");
            }
            Check.That((await View("specialists&chapter=9999")).Contains("No records match these filters."),
                "unrelated sections cannot acquire a specialist's evidence");

            project=project with { Build=project.Draft };
            var target=workspace.BuildPath(project);
            var roles=draft.Scenes.Select(s=>s.Viewpoint).Distinct().ToArray();
            EditionCompiler.Write(target,project.BookId,project.Edition,project.Title,project.Author,draft,source,roles);
            var package=StoryPackage.Load(target);
            var replay=await EditionPlaytest.RunAsync(package,draft,source:source);
            var results=Path.Combine(Directory.CreateDirectory(Path.Combine(target,"authoring")).FullName,EditionPlaytest.FileName);
            await Save(results,replay);
            await Save(manifest,project);
            foreach (var finding in study.Findings.Where(f=>f.Tendency!=null))
                Check.That((await View(finding.Area)).Contains("In the current build")==SpecialistPlay.Applied(package,draft,finding),
                    "a current build can confirm only the particular response it actually includes");
            await Save(results,replay with { CheckedWorldDigest="obsolete" });
            Check.That(!(await View()).Contains("In the current build"),"an earlier playtest cannot confirm the response");

            var altered=study with { Findings=study.Findings.Select(f=>f with
                {Interpretation="STALE private specialist explanation."}).ToArray() };
            await Save(draftFile,draft with {Specialists=altered});
            var stale=await View();
            Check.That(stale.Contains("specialist readings no longer match") && !stale.Contains("STALE private") &&
                !stale.Contains("Format recoveries"),"a changed interpretation hides every dependent specialist count");
            await Save(draftFile,draft with {Specialists=null});
            Check.That(!(await View()).Contains("Specialist readings"),"legacy reviews have no fabricated specialist results");
            Console.WriteLine("Passed Studio specialist reviews, disagreements, source links, recovery and current response evidence.");
        }
        finally {root.Delete(true);}
    }
}
