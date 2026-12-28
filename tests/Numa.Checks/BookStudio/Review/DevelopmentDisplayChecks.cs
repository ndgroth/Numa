using System.Net;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class DevelopmentDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-development-review-");
        try
        {
            var (source,draft,actor)=await DevelopmentImportChecks.PrepareAsync(root.CreateSubdirectory("case").FullName);
            var study=draft.Ambitions!;
            var change=study.Development!;
            string Name(string id)=>draft.Cast.Single(p=>p.Id==id).Name;
            await using var host=new StudioReviewHost(root);
            var workspace=host.Workspace;
            var project=new StudioProject(Guid.NewGuid(),"A second chance","Writer","development-review",
                "1.0","",Name(actor),source.FileName,source.PageCount,source.Chapters.Count,
                source.Chapters.Sum(c=>c.Paragraphs.Count),DateTimeOffset.UtcNow,Draft:"v1");
            var directory=Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            var manifest=Path.Combine(directory,"project.json");
            var file=workspace.DraftPath(project);
            static Task Save<T>(string path,T value)=>
                File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            await Save(manifest,project);
            await Save(Path.Combine(directory,"source.json"),source);
            await Save(file,draft);
            const string filter="events&q=Character%20development";
            async Task<string> View(string tab=filter)=>WebUtility.HtmlDecode(
                await host.GetAsync($"/manuscripts/{project.Id}/review?tab="+tab));

            var proposed=await View();
            Check.That(proposed.Contains("Private interpretation") && proposed.Contains("No current playtest") &&
                !proposed.Contains("Completed readings") && (await View("quality")).Contains(">Character development</a>"),
                "a proposed change can be reviewed from quality before the two readings are tested");
            foreach (var person in new[]{change.First,change.Second})
            {
                var name=Name(person.ActorId);
                var byName=await View("events&q="+Uri.EscapeDataString(name));
                Check.That(new[]{name,person.AfterSuccess,person.AfterSetback,person.Evidence.Quote,
                        person.SuccessEvidence!.Quote,person.SetbackEvidence!.Quote,
                        "#"+person.Evidence.ParagraphId+"\""}
                    .All(word=>proposed.Contains(word) && byName.Contains(word)),
                    "the search for either actor finds the private explanations and the linked source");
            }
            foreach (var plan in study.Plans)
            {
                var page=await View(filter+"&chapter="+plan.Chapter);
                Check.That(page.Contains(plan.Resource) && page.Contains(plan.First.Aim) && page.Contains(plan.Second.Aim) &&
                    page.Contains(plan.First.Evidence.Quote) && page.Contains(plan.Second.Evidence.Quote) &&
                    page.Contains("#"+plan.First.Evidence.ParagraphId+"\"") && page.Contains(change.First.AfterSuccess),
                    "both earlier and later ambitions have source links in the comparison");
            }
            Check.That(!(await View(filter+"&chapter=9999")).Contains(change.First.AfterSuccess),
                "development stays within the cited encounters");
            await Save(file,draft with { Ambitions=study with { Development=change with
                { First=change.First with { AfterSuccess="This interpretation changed." } } } });
            Check.That(!(await View()).Contains(change.Second.AfterSetback) &&
                !(await View("quality")).Contains(">Character development</a>"),
                "an altered interpretation hides both sides and the shortcut");
            await Save(file,draft);

            project=project with { Build=project.Draft };
            var build=workspace.BuildPath(project);
            EditionCompiler.Write(build,project.BookId,project.Edition,project.Title,project.Author,draft,source,[actor]);
            var report=await EditionPlaytest.RunAsync(StoryPackage.Load(build),draft,source:source);
            var coverage=report.Ambitions!;
            var played=coverage.Development!;
            var result=Path.Combine(Directory.CreateDirectory(Path.Combine(build,"authoring")).FullName,EditionPlaytest.FileName);
            await Save(result,report);
            await Save(manifest,project);
            var comparison=await View("events&q=Character%20ambitions");
            Check.That(played.Verified && comparison.Contains("The earlier result changed who took") &&
                comparison.Contains("Private interpretation") && comparison.Contains("Readings with a returned favor") &&
                comparison.Contains("Characters who acted differently") && comparison.Contains("Distinct winners") &&
                (await View(filter+"&chapter="+study.Plans[1].LaterChapter)).Contains("Completed readings"),
                "a matched playtest displays changes separately from the editorial interpretations");

            await Save(result,report with { Ambitions=coverage with { Development=new(1,0,0,1,false) } });
            var partial=await View();
            Check.That(partial.Contains("could not confirm") && partial.Contains("Completed readings"),
                "a single completed reading is visible without confirming a changed decision");
            foreach (var invalid in new[]{coverage with { Version=1,Development=null },
                coverage with { Development=null },
                coverage with { Development=played with { Readings=3 } },
                coverage with { Development=played with { NewOutcomes=1 } },
                coverage with { Development=played with { ChangedDecisions=0 } },
                coverage with { Development=new(1,1,0,1,false) },
                coverage with { Development=new(1,0,2,1,false) }})
            {
                await Save(result,report with { Ambitions=invalid });
                var page=await View();
                Check.That(page.Contains("does not match this draft") && !page.Contains("Completed readings") &&
                    page.Contains(change.First.AfterSuccess),"contradictory playtest counts cannot verify an interpretation");
            }
            await Save(result,report with { CheckedWorldDigest="old" });
            Check.That(!(await View()).Contains("Completed readings"),"a different world cannot verify character development");
            Console.WriteLine("Passed Studio character development, private interpretations, citations and matched readings.");
        }
        finally {root.Delete(true);}
    }
}
