using System.Net;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class CausalDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-cause-display-");
        try
        {
            var (source,draft,actor)=await CausalReadingChecks.PrepareAsync(
                Directory.CreateDirectory(Path.Combine(root.FullName,"case")).FullName);
            var study=draft.Causality!;
            var reading=study.Perspectives.Single(r=>r.Viewpoint==actor);
            var supported=reading.Findings.First(f=>f.Decision=="supported");
            var disputed=reading.Findings.First(f=>f.Decision=="disputed");
            var name=draft.Cast.Single(c=>c.Id==actor).Name;
            var earlier=reading.Passages.Single(p=>p.Index==supported.From);
            var later=reading.Passages.Single(p=>p.Index==supported.To);
            await using var host=new StudioReviewHost(root);
            var workspace=host.Workspace;
            var project=new StudioProject(Guid.NewGuid(),"The causal review","Author","causal-review","1.0","",name,
                source.FileName,source.PageCount,source.Chapters.Count,source.Chapters.Sum(c=>c.Paragraphs.Count),
                DateTimeOffset.UtcNow,Draft:"v1");
            var folder=Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            var manuscript=Path.Combine(folder,"source.json");
            var file=workspace.DraftPath(project);
            static Task Save<T>(string path,T value) =>
                File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            await Save(Path.Combine(folder,"project.json"),project);
            await Save(manuscript,source);
            var url=$"/manuscripts/{project.Id}/review?tab=analysis&q=Causal%20readings";
            async Task<string> View(string suffix="") => WebUtility.HtmlDecode(await host.GetAsync(url+suffix));

            await Save(file,draft with { Causality=null });
            Check.That(!(await View()).Contains("Private manuscript review"),"Legacy drafts have no invented causal coverage.");
            await Save(file,draft);
            var page=await View();
            Check.That(page.Contains("Private manuscript review") && page.Contains("Direct observations confirmed") &&
                page.Contains("Incomplete requests") && page.Contains("Causal readings · Supported") &&
                page.Contains("Causal readings · Disputed") && page.Contains(disputed.Reason) &&
                page.Contains("No matching proposal") && !page.Contains("Compare original and alternative paths"),
                "The private review includes disagreements and coverage even without a playable intervention.");
            foreach (var section in new[]{earlier.Chapter,later.Chapter})
            {
                var match=await View("&chapter="+section);
                Check.That(new[]{name,supported.Forward!,supported.Backward!,supported.Mechanism!,supported.Alternative!,
                        supported.Reason,"Competing explanation",earlier.Evidence.Quote,later.Evidence.Quote,
                        "#"+earlier.Evidence.ParagraphId+"\"","#"+later.Evidence.ParagraphId+"\""}
                    .All(word=>match.Contains(word,StringComparison.Ordinal)),
                    "Either section locates the two readings, competing explanation and both source links.");
            }
            Check.That(!(await View("&chapter=99")).Contains("Competing explanation"),
                "An unrelated section has no claim on the pair.");
            await Save(file,draft with { Causality=study with { Fingerprint="stale" } });
            var stale=await View();
            Check.That(stale.Contains("could not verify the causal readings") && !stale.Contains(supported.Mechanism!),
                "A stale assessment cannot show private explanations.");
            await Save(file,draft);
            await Save(manuscript,source with { Chapters=source.Chapters.Select(c=>c with
                { Paragraphs=c.Paragraphs.Select(p=>p.Id==earlier.Evidence.ParagraphId ?
                    p with { Text="The passage has changed." } :p).ToArray() }).ToArray() });
            var changed=await View();
            Check.That(changed.Contains("could not verify the causal readings") && !changed.Contains(supported.Mechanism!),
                "The original source hash alone cannot authorize a missing quotation.");
            var fresh=await CausalDiscoveryChecks.PrepareAsync(Path.Combine(root.FullName,"discovery"));
            await Save(manuscript,fresh.Source);
            await Save(file,fresh.Draft);
            var reread=await View();
            Check.That(reread.Contains("New links confirmed") && reread.Contains("Found on rereading") &&
                reread.Contains("Cause in the text") && reread.Contains("Evidence for the correction"),
                "recovered causes, exact quotations and a corrected rival explanation can be reviewed");
            var split=await SplitEventChecks.PrepareAsync(Path.Combine(root.FullName,"split"));
            var directory=Path.Combine(root.FullName,"edition");
            EditionCompiler.Write(directory,"clocktower","1.0","Gate","Author",split.Draft,split.Source,[split.Actor]);
            var report=await EditionPlaytest.RunAsync(StoryPackage.Load(directory),split.Draft,source:split.Source);
            await HistoryComparisonChecks.RenderAsync(split.Draft,split.Source,directory,report,longRoute:false);
            Console.WriteLine("Passed Studio causal readings, independent interpretations, evidence, coverage and stale-source checks.");
        }
        finally { root.Delete(true); }
    }
}
