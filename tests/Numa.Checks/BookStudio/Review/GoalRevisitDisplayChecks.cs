using Numa.BookStudio;
using Numa.Core;
using System.Net;
using System.Text.Json;

namespace Numa.Checks;

internal static class GoalRevisitDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-later-goal-review-");
        try
        {
            var (source,draft,actor)=await GoalRevisitChecks.PrepareAsync(
                Directory.CreateDirectory(Path.Combine(root.FullName,"case")).FullName);
            var study=draft.Initiatives!;
            var goal=study.Goals.Single(g=>g.Revisits!=null);
            var later=goal.Revisits!.Single();
            string Name(string id)=>draft.Cast.Single(p=>p.Id==id).Name;
            await using var host=new StudioReviewHost(root);
            var workspace=host.Workspace;
            var project=new StudioProject(Guid.NewGuid(),"The second visit","Writer","second-visit","1.0","",Name(actor),
                source.FileName,source.PageCount,source.Chapters.Count,source.Chapters.Sum(c=>c.Paragraphs.Count),
                DateTimeOffset.UtcNow,Draft:"v1");
            var directory=Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            string manifest=Path.Combine(directory,"project.json");
            var document=Path.Combine(directory,"source.json");
            var file=workspace.DraftPath(project);
            static Task Save<T>(string path,T value)=>
                File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            await Save(manifest,project);
            await Save(document,source);
            await Save(file,draft);
            var url=$"/manuscripts/{project.Id}/review?tab=";
            const string filter="events&q=Goals%20across%20chapters";
            async Task<string> View(string tab=filter)=>WebUtility.HtmlDecode(await host.GetAsync(url+tab));

            var proposal=await View();
            Check.That(proposal.Contains("No current playtest") && !proposal.Contains("Playtest across the draft") &&
                (await View("quality")).Contains(">Goals across chapters</a>"),
                "an unpublished proposal is available for review without inventing playtest outcomes");
            foreach (var section in new[]{goal.Chapter,later.Chapter})
            {
                var page=await View(filter+"&chapter="+section);
                Check.That(new[]{Name(goal.ActorId),Name(goal.SourceId),Name(later.ContactId),Name(actor),
                        goal.Objective,later.Purpose,goal.Question,later.Question,"Promises and competing loyalties",
                        "keep it private","The reader keeps control",$"within {later.MaxAgeMinutes} story minute",
                        $"{later.Delay} story minute",goal.Evidence.Quote,later.Evidence.Quote,later.Observation.Quote,
                        "#"+goal.Evidence.ParagraphId+"\"","#"+later.Evidence.ParagraphId+"\"",
                        "#"+later.Observation.ParagraphId+"\""}
                    .All(word=>page.Contains(word,StringComparison.Ordinal)),
                    "both chapters find the original purpose, later alternatives, decision window and source passages");
            }
            Check.That(!(await View(filter+"&chapter=9999")).Contains(later.Purpose) &&
                (await View("events&q="+Uri.EscapeDataString(Name(later.ContactId)))).Contains(later.Purpose),
                "a later contact is searchable and unrelated chapters exclude the plan");
            await Save(file,draft with { Initiatives=study with { EvidenceHash="outdated" } });
            var stale=await View();
            Check.That(stale.Contains("could not verify the goals across chapters") &&
                !stale.Contains(goal.Objective) && !stale.Contains(later.Purpose),
                "a stale review cannot expose the private goal");
            await Save(file,draft);
            await Save(document,source with { Chapters=source.Chapters.Select(c=>c with
            {
                Paragraphs=c.Paragraphs.Select(p=>p.Id==later.Evidence.ParagraphId ?
                    p with { Text="Another passage." } :p).ToArray()
            }).ToArray() });
            Check.That(!(await View()).Contains(later.Purpose),"a missing citation hides the planned return");
            await Save(document,source);

            project=project with { Build=project.Draft };
            var build=workspace.BuildPath(project);
            EditionCompiler.Write(build,project.BookId,project.Edition,project.Title,project.Author,draft,source,[actor]);
            var report=await EditionPlaytest.RunAsync(StoryPackage.Load(build),draft,source:source);
            var coverage=report.Requests!.Revisits!;
            var result=Path.Combine(Directory.CreateDirectory(Path.Combine(build,"authoring")).FullName,EditionPlaytest.FileName);
            await Save(result,report);
            await Save(manifest,project);
            var tested=await View();
            Check.That(tested.Contains("Playtest across the draft") && !tested.Contains("No current playtest") &&
                new[]{ $"reached {coverage.Reached} of {coverage.Proposed}", $"silent in {coverage.Applied}",
                    "Asked a contact","Inspected the evidence","Shared a report","Kept information private",
                    "different actions in separate readings" }.All(word=>tested.Contains(word,StringComparison.Ordinal)),
                "the private report distinguishes reached and completed plans, including deliberate silence");
            await Save(result,report with { Requests=report.Requests with { Revisits=new(1,1,0,1,1,0,0,0) } });
            Check.That(!(await View()).Contains("Playtest across the draft"),"an unreached plan cannot receive credit");
            await Save(result,report with { CheckedBookDigest="outdated" });
            var changed=await View();
            Check.That(changed.Contains("does not match this draft") && changed.Contains("No current playtest") &&
                !changed.Contains("Playtest across the draft"),"changed editions lose test credit while retaining the approved plan");
            Console.WriteLine("Passed Studio goals across chapters, proposal evidence, privacy, timing and checked playtest counts.");
        }
        finally {root.Delete(true);}
    }
}
