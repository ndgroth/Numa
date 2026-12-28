using Numa.BookStudio;
using Numa.Core;
using System.Net;
using System.Text.Json;

namespace Numa.Checks;

internal static class AmbitionDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-ambitions-review-");
        try
        {
            var (source,draft,actor)=await AmbitionImportChecks.PrepareAsync(
                Directory.CreateDirectory(Path.Combine(root.FullName,"case")).FullName);
            var study=draft.Ambitions!;
            var plan=study.Plans.Single();
            string Name(string id)=>draft.Cast.Single(p=>p.Id==id).Name;
            await using var host=new StudioReviewHost(root);
            var workspace=host.Workspace;
            var project=new StudioProject(Guid.NewGuid(),"A shared opportunity","Writer","ambition-review",
                "1.0","",Name(actor),source.FileName,source.PageCount,source.Chapters.Count,
                source.Chapters.Sum(c=>c.Paragraphs.Count),DateTimeOffset.UtcNow,Draft:"v1");
            var directory=Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            var manifest=Path.Combine(directory,"project.json");
            var manuscript=Path.Combine(directory,"source.json");
            var file=workspace.DraftPath(project);
            static Task Save<T>(string path,T value)=>
                File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            await Save(manifest,project);
            await Save(manuscript,source);
            var url=$"/manuscripts/{project.Id}/review?tab=";
            const string filter="events&q=Character%20ambitions";
            async Task<string> View(string tab=filter)=>WebUtility.HtmlDecode(await host.GetAsync(url+tab));

            await Save(file,draft with { Ambitions=null });
            Check.That(!(await View("events")).Contains("Character ambitions"),
                "earlier drafts do not acquire a new proposal or a shortcut");
            await Save(file,draft);
            var proposal=await View();
            Check.That(proposal.Contains("No current playtest") && !proposal.Contains("Playtest across the draft") &&
                (await View("quality")).Contains(">Character ambitions</a>"),
                "an unpublished proposal stays separate from verified play and can be found from import quality");
            foreach (var section in new[]{plan.Chapter,plan.LaterChapter})
            {
                var page=await View(filter+"&chapter="+section);
                Check.That(page.Contains(Name(plan.Viewpoint)) && page.Contains(plan.Resource) &&
                    page.Contains("Only one can claim it") && page.Contains("each character decides independently") &&
                    page.Contains("discover the visible result") && page.Contains("Private aim"),
                    "the resource, independent actions and later evidence are visible in both sections");
                foreach (var (side,delay) in new[]{(plan.First,plan.Delay),(plan.Second,plan.Delay+1)})
                    Check.That(new[]{Name(side.ActorId),$"Decision after {delay} story minute",side.Aim,
                        side.Encourage.Label,side.Encourage.Passage,side.Claim,side.Assist,side.Withdraw,
                        side.Trace,side.Followup.Label,side.Followup.Passage}
                        .All(word=>page.Contains(word,StringComparison.Ordinal)),
                        "each character has a private aim, possible actions and a distinct later consequence");
                foreach (var citation in new[]{plan.Scarcity,plan.First.Evidence,plan.Second.Evidence,plan.Return})
                    Check.That(page.Contains(citation.Quote) && page.Contains("#"+citation.ParagraphId+"\""),
                        "all original and later quotations link to the source paragraph");
            }
            Check.That(!(await View(filter+"&chapter=9999")).Contains(plan.First.Aim) &&
                (await View("events&q="+Uri.EscapeDataString(Name(plan.Second.ActorId)))).Contains(plan.First.Aim),
                "character filters include both sides and an unrelated chapter omits the proposal");

            await Save(file,draft with { Ambitions=study with { Fingerprint="stale" } });
            var stale=await View();
            Check.That(stale.Contains("could not verify the character ambitions") &&
                !stale.Contains(plan.First.Aim) && !stale.Contains(plan.Second.Aim),
                "stale approval suppresses private proposals");
            await Save(file,draft);
            await Save(manuscript,source with { Chapters=source.Chapters.Select(c=>c with
            {
                Paragraphs=c.Paragraphs.Select(p=>p.Id==plan.Return.ParagraphId ?
                    p with { Text="Another passage." } :p).ToArray()
            }).ToArray() });
            Check.That(!(await View()).Contains(plan.First.Aim),
                "a changed quote at the later site invalidates the plan despite an unchanged source hash");
            await Save(manuscript,source);

            project=project with { Build=project.Draft };
            var build=workspace.BuildPath(project);
            EditionCompiler.Write(build,project.BookId,project.Edition,project.Title,project.Author,draft,source,[actor]);
            var report=await EditionPlaytest.RunAsync(StoryPackage.Load(build),draft,source:source);
            var coverage=report.Ambitions!;
            var result=Path.Combine(Directory.CreateDirectory(Path.Combine(build,"authoring")).FullName,EditionPlaytest.FileName);
            await Save(result,report);
            await Save(manifest,project);
            var tested=await View();
            Check.That(tested.Contains("Playtest across the draft") && !tested.Contains("No current playtest") &&
                new[]{ $"reached {coverage.Reached} of {coverage.Proposed}", $"verified {coverage.Verified}",
                    "Competition","Alliances","Withdrawals","distinct later action","once per outcome" }
                    .All(word=>tested.Contains(word,StringComparison.Ordinal)),
                "the private report distinguishes proposals from actual play and explains overlapping outcomes");
            await Save(result,report with { Ambitions=coverage with { Reached=0,Verified=1 } });
            Check.That(!(await View()).Contains("Playtest across the draft"),"an unreached plan cannot receive credit");
            await Save(result,report with { Ambitions=coverage with { Consequences=3 } });
            Check.That(!(await View()).Contains("Playtest across the draft"),"one contest cannot create three follow-ups");
            await Save(result,report with { CheckedBookDigest="outdated" });
            var changed=await View();
            Check.That(changed.Contains("does not match this draft") && changed.Contains("No current playtest") &&
                !changed.Contains("Playtest across the draft"),"a different edition cannot supply verified counts");
            Console.WriteLine("Passed Studio character ambitions, contrasting aims, citations, stale evidence and playtest coverage.");
        }
        finally {root.Delete(true);}
    }
}
