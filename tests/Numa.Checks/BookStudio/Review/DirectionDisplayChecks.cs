using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Numa.Checks;

internal static class DirectionDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-editorial-review-");
        try
        {
            await using var host=new StudioReviewHost(root);
            var (source,draft,actor)=await DirectionImportChecks.PrepareAsync(root.CreateSubdirectory("story").FullName);
            var study=draft.Direction!;
            var project=await Project(host.Workspace,source,draft,actor);
            Task<string> View(string tab="editorial")=>Page(host,project,tab);
            var first=await View();
            Check.That(first.Contains("Evidence across the draft") && first.Contains("After the second reading") &&
                first.Contains("Supported readings") && first.Contains("name=\"editorialView\"") &&
                (await View("quality")).Contains(">Editorial review</a>"),
                "the private editorial tab distinguishes direct observations and questions considered on rereading");
            foreach (var finding in study.Findings)
            {
                var target=study.Targets[finding.Number-1];
                var filter="editorial&editorialView="+target.Area+"&q="+Uri.EscapeDataString(target.Name);
                foreach (var chapter in new[]{target.EarlierChapter,target.Chapter})
                {
                    var html=await View(filter+"&chapter="+chapter);
                    Check.That(html.Contains(finding.Interpretation) && html.Contains(finding.Alternative) &&
                        html.Contains(finding.Reason) && html.Contains(target.Earlier.Quote) &&
                        html.Contains(target.Evidence.Quote) && html.Contains("#"+target.Earlier.ParagraphId+"\"") &&
                        html.Contains("#"+target.Evidence.ParagraphId+"\""),
                        "the proposal, competing reading and both source links stay together under either chapter filter");
                }
            }
            var analysis=EditorialReview.Imported(draft,source,[],default);
            var recorded=LiteraryDirection.Scan(draft,source);
            var additions=study.Findings.Where(f=>f.Decision=="supported")
                .Select(f=>(Person:study.Targets[f.Number-1].ActorId,f.Kind)).Distinct()
                .Count(pair=>recorded.Roles.Any(r=>r.ActorId==pair.Person && r.Missing.Contains(pair.Kind)));
            Check.That(analysis.After-analysis.Before==additions &&
                (await View("editorial&chapter=9999")).Contains("No records match these filters."),
                "unresolved interpretations cannot count towards a character's evidence coverage");
            var altered=study with { Findings=study.Findings.Select(f=>f with
                { Interpretation="STALE private reading from an unrelated scene." }).ToArray() };
            await Save(host.Workspace.DraftPath(project),draft with { Direction=altered });
            var stale=await View();
            Check.That(stale.Contains("no longer match") && !stale.Contains("STALE private") &&
                !stale.Contains("After the second reading"),"a changed interpretation is hidden with its counts");
            await Save(host.Workspace.DraftPath(project),draft with { IncludesCompleteSource=false });
            Check.That(!(await View()).Contains("Evidence across the draft"),
                "a partial draft cannot display whole-book coverage");
            await Comparisons(host,root.CreateSubdirectory("choices").FullName);
            Console.WriteLine("Passed Studio editorial evidence, before and after counts, alternative readings, stale checks and publication samples.");
        }
        finally {root.Delete(true);}
    }

    private static Task Save<T>(string path,T value)=>
        File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));

    private static async Task<StudioProject> Project(StudioWorkspace workspace,ImportedBook source,StudioDraft draft,string actor)
    {
        var name=draft.Cast.Single(c=>c.Id==actor).Name;
        var project=new StudioProject(Guid.NewGuid(),"The new reading","Writer","editorial-review",
            "1.0","",name,source.FileName,source.PageCount,source.Chapters.Count,
            source.Chapters.Sum(c=>c.Paragraphs.Count),DateTimeOffset.UtcNow,Draft:"v1");
        var directory=Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
        await Save(Path.Combine(directory,"project.json"),project);
        await Save(Path.Combine(directory,"source.json"),source);
        await Save(workspace.DraftPath(project),draft);
        return project;
    }

    private static async Task<string> Page(StudioReviewHost host,StudioProject project,string tab)=>
        WebUtility.HtmlDecode(await host.GetAsync($"/manuscripts/{project.Id}/review?tab="+tab));

    private static async Task Comparisons(StudioReviewHost host,string folder)
    {
        var (source,draft,actor)=await DirectionChoiceChecks.PrepareAsync(folder);
        var project=await Project(host.Workspace,source,draft,actor);
        const string view="editorial&editorialView=choices";
        var html=await Page(host,project,view);
        var report=draft.DecisionReview!;
        Check.That(html.Contains("New opportunities verified after reload") &&
            report.Probes!.All(p=>html.Contains(p.Choice) && html.Contains(p.Alternative)) &&
            report.Verified.All(p=>html.Contains(p.Opportunity) && html.Contains(p.Motivation) &&
                html.Contains("#"+p.Later.ParagraphId+"\"")),
            "the comparison distinguishes approved improvements from the initial pair count");
        project=project with { Build=project.Draft };
        var target=host.Workspace.BuildPath(project);
        EditionCompiler.Write(target,project.BookId,project.Edition,project.Title,project.Author,draft,source,[actor]);
        var verified=await EditionPlaytest.RunAsync(StoryPackage.Load(target),draft,source:source);
        var playtest=Path.Combine(Directory.CreateDirectory(Path.Combine(target,"authoring")).FullName,EditionPlaytest.FileName);
        await Save(playtest,verified);
        await Save(Path.Combine(host.Workspace.Folder(project.Id),"project.json"),project);
        Check.That((await Page(host,project,view)).Contains("Confirmed in the finished edition"),
            "a finished edition and its current digests can confirm the earlier rehearsal");
        await Save(playtest,verified with {CheckedBookDigest="outdated"});
        Check.That(!(await Page(host,project,view)).Contains("Confirmed in the finished edition"),
            "an older playtest cannot confirm the current edition");
        await Save(host.Workspace.DraftPath(project),draft with { DecisionReview=report with { Fingerprint="stale" } });
        var stale=await Page(host,project,view);
        Check.That(stale.Contains("do not match these routes") && report.Verified.All(p=>!stale.Contains(p.Opportunity)),
            "stale choices cannot claim a verified improvement");

        // A small synthetic publication exercises the same read-only comparison as the
        // live review. No publisher, workspace fork or saved reading is involved.
        var package=EditionCompiler.Rehearse(draft,source,[actor]);
        var book=new PublishedBook(package.Book,package.Guide,Convert.ToHexString(package.BookDigest.Span),
            new Dictionary<string,string>());
        static byte[] Json(object obj)=>JsonSerializer.SerializeToUtf8Bytes(obj,JsonSerializerOptions.Web);
        var text=Encoding.UTF8.GetBytes(string.Join("\n\n",source.Chapters.Select(c=>
            $"### Chapter {c.Number}: Part {c.Number}\n{c.Paragraphs.Single().Text}")));
        var name=draft.Cast.Single(c=>c.Id==actor).Name;
        var files=new Dictionary<string,byte[]>
        {
            ["references.json"]=Json(new { edition=book.Book.Edition,bookId=book.Book.Id,manuscript=new { path="story.md",
                sha256=Convert.ToHexString(SHA256.HashData(text)) },cast=Array.Empty<object>() }),
            ["authoring/cast.json"]=Json(new {version=1,files=new Dictionary<string,string>
                {["cast.md"]="cast-"+Convert.ToHexStringLower(SHA256.HashData(text))+".md"},
                characters=new[]{new {name,profile="cast.md",roles=new[]{name}}} }),
            ["manuscript.md"]=text
        };
        var authored=new AuthoredReview((file,_)=>Task.FromResult<byte[]?>(files.GetValueOrDefault(file)));
        await authored.LoadAsync(book.Book.Edition,book.Book.Id,true,default);
        var review=await EditorialReview.PublishedAsync(authored,book,default);
        Check.That(review is { Study:null,Choices:null,Samples.Count:1 } &&
            review.Entries("choices").Single().Title==name &&
            review.Entries("notes").Count()==source.Chapters.Count &&
            review.Entries("notes").All(e=>e.Kind=="Chapter coverage" && e.Evidence.Single().Chapter>0) &&
            review.Metrics.Any(m=>m.Label=="Chapters scanned" && m.Count==source.Chapters.Count),
            "an authored edition receives a real preview sample without import scores");
        files["manuscript.md"]=Encoding.UTF8.GetBytes("A different revision.");
        Check.That(await EditorialReview.PublishedAsync(authored,book,default)==null,
            "an invalid manuscript digest cannot produce an editorial summary");
    }
}
