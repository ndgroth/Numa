using Numa.BookStudio;
using Numa.Core;
using System.Net;
using System.Text.Json;

namespace Numa.Checks;

internal static class CircleDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-circle-review-");
        try
        {
            var (source,draft,actor)=await CircleImportChecks.PrepareAsync(root.CreateSubdirectory("case").FullName);
            var study=draft.Ambitions!;
            var circle=study.Circle!;
            string Name(string id)=>draft.Cast.Single(p=>p.Id==id).Name;
            var helper=Name(circle.HelperId);
            var witness=Name(circle.WitnessId);
            var listener=Name(circle.ListenerId);
            await using var host=new StudioReviewHost(root);
            var workspace=host.Workspace;
            var project=new StudioProject(Guid.NewGuid(),"A shared aim","Writer","circle-review",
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
            const string filter="events&q=Social%20circle";
            async Task<string> View(string tab=filter)=>WebUtility.HtmlDecode(
                await host.GetAsync($"/manuscripts/{project.Id}/review?tab="+tab));

            var proposal=await View();
            Check.That(proposal.Contains("Private interpretation") && proposal.Contains("No current playtest") &&
                !proposal.Contains("Reports received") && (await View("quality")).Contains(">Social circle</a>") &&
                (await View("events")).Contains(">Social circle</a>"),
                "the private link is visible from quality and events before a playtest");
            foreach (var quotation in new[]{study.Plans[0].Scarcity,circle.Report,circle.SharedAim,circle.Response,circle.Confidence!})
                Check.That(proposal.Contains(quotation.Quote) && proposal.Contains("#"+quotation.ParagraphId+"\""),
                    "each social inference can be checked against its source paragraph");
            foreach (var person in new[]{helper,witness,listener})
            {
                var page=await View("events&q="+Uri.EscapeDataString(person));
                Check.That(new[]{helper,witness,listener,circle.Interpretation,
                    $"{witness} may tell {listener}",$"{helper} can still decline"}.All(word=>page.Contains(word)),
                    "searching for any participant shows the direction of help and the listener's discretion");
            }
            foreach (var section in study.Plans.SelectMany(p=>new[]{p.Chapter,p.LaterChapter}))
            {
                var page=await View(filter+"&chapter="+section);
                Check.That(study.Plans.All(p=>page.Contains(p.Resource) && page.Contains(p.First.Assist)) &&
                    page.Contains(circle.Interpretation),"the comparison is visible at both encounters and their later discoveries");
            }
            Check.That(!(await View(filter+"&chapter=9999")).Contains(circle.Interpretation),
                "an unrelated section cannot inherit a private social interpretation");
            await Save(file,draft with { Ambitions=study with { Circle=circle with { ListenerId=circle.WitnessId } } });
            Check.That(!(await View()).Contains(circle.Interpretation) && !(await View("quality")).Contains(">Social circle</a>"),
                "a changed listener invalidates the interpretation and shortcut");
            await Save(file,draft);

            project=project with { Build=project.Draft };
            var build=workspace.BuildPath(project);
            EditionCompiler.Write(build,project.BookId,project.Edition,project.Title,project.Author,draft,source,[actor]);
            var package=StoryPackage.Load(build);
            var report=await EditionPlaytest.RunAsync(package,draft,source:source);
            var coverage=report.Ambitions!;
            var played=coverage.Circle!;
            var result=Path.Combine(Directory.CreateDirectory(Path.Combine(build,"authoring")).FullName,EditionPlaytest.FileName);
            await Save(result,report);
            await Save(manifest,project);
            var comparison=await View("events&q=Character%20ambitions");
            Check.That(played.Verified && comparison.Contains($"{witness} told {listener} how {helper} had helped") &&
                comparison.Contains("Reports received") && comparison.Contains($"Changes in how {listener} regards {helper}") &&
                comparison.Contains("New alliances") && comparison.Contains("Distinct winners") &&
                (await View(filter+"&chapter="+study.Plans[1].LaterChapter)).Contains("Completed readings"),
                "the playtest counts successful reports, reputation and alliances separately across readings");

            await Save(result,report with { Ambitions=coverage with { Circle=new(1,1,0,0,1,false) } });
            var partial=await View();
            Check.That(partial.Contains("could not confirm") && partial.Contains("Reports received") &&
                !partial.Contains("formed a new alliance"),"an incomplete reading may report news without verifying a social change");
            foreach (var invalid in new[]{coverage with { Version=1,Circle=null },coverage with { Circle=null },
                coverage with { Development=new(2,2,1,2,true) },
                coverage with { Circle=played with { Readings=3 } },
                coverage with { Circle=played with { Reports=2 } },
                coverage with { Circle=played with { Reports=0,Verified=false } },
                coverage with { Circle=played with { ReputationChanges=0,Verified=false } },
                coverage with { Circle=played with { NewAlliances=0 } },
                coverage with { Circle=played with { NewOutcomes=1 } },
                coverage with { Circle=played with { Verified=false } },
                coverage with { Circle=new(0,1,0,0,0,false) },
                coverage with { Circle=new(1,0,0,0,2,false) }})
            {
                await Save(result,report with { Ambitions=invalid });
                var page=await View();
                Check.That(page.Contains("does not match this draft") && !page.Contains("Reports received") &&
                    page.Contains(circle.Interpretation),"contradictory counts cannot confirm a social circle");
            }
            await Save(result,report with { CheckedWorldDigest="old" });
            Check.That(!(await View()).Contains("Reports received"),"a changed world invalidates the social playtest");
            var relay=package.Book.EventRules.Single(r=>r.Initiative?.Relay?.Circle!=null);
            await Save(file,draft with { Ambitions=study with { Fingerprint="stale" } });
            Check.That(!(await View("events")).Contains(relay.Id),
                "an invalidated proposal also hides the compiled social report from the events list");
            Console.WriteLine("Passed Studio social circle, directional reports, evidence, reputation, alliances and matched readings.");
        }
        finally {root.Delete(true);}
    }
}
