using Numa.BookStudio;
using Numa.Core;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Numa.Checks;

internal static class NetworkDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-network-review-");
        try
        {
            await Published();
            await using var host=new StudioReviewHost(root);
            await SocialMap(host);
            await GroupEvidence(host,root.CreateSubdirectory("guilds").FullName);
            await Continuity(host,root.CreateSubdirectory("long").FullName);
            Console.WriteLine("Passed Studio social network, gap review, directed evidence, filters and continuous playtest checks.");
        }
        finally {root.Delete(true);}
    }

    private static async Task Published()
    {
        static byte[] Json(object value)=>JsonSerializer.SerializeToUtf8Bytes(value,JsonSerializerOptions.Web);
        var text=Encoding.UTF8.GetBytes("### Chapter 1: Arrival\nNia met Joel and Rosa at the pier.\n\n"+
            "### Chapter 2: Return\nRosa and Joel waited on deck for Nia.\n");
        var profiles=new[]{ "Nia","Joel","Rosa","Absent" };
        var hashes=profiles.ToDictionary(name=>name+".md",name=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name))));
        var files=new Dictionary<string,byte[]>
        {
            ["references.json"]=Json(new { edition="1",bookId="ferry",manuscript=new { path="story.md",
                sha256=Convert.ToHexString(SHA256.HashData(text)) },cast=Array.Empty<object>() }),
            ["authoring/cast.json"]=Json(new { version=1,
                files=hashes.ToDictionary(p=>p.Key,p=>"cast-"+p.Value+".md"),
                characters=profiles.Select(name=>new {name,profile=name+".md",roles=new[]{name}}) }),
            ["manuscript.md"]=text
        };
        var relationship=new CastRelationship("n","Nia","j","Joel","Level in the cited scenes",null,null,[1,2],
            new Dictionary<string,string>(),"Nia looks out for Joel.","Checks the boat.","cast/Nia.md",
            hashes["Nia.md"],"profile",null,null,null);
        const string record="authoring/cast-relationships.json";
        files[record]=Json(new {version=1,records=new[]{relationship}});
        async Task<CastNetworkReport?> Read()
        {
            var review=new AuthoredReview((name,_)=>Task.FromResult<byte[]?>(files.GetValueOrDefault(name)));
            await review.LoadAsync("1","ferry",true,default);
            return await review.PublishedNetworkAsync("1",default);
        }
        var report=await Read();
        Check.That(report is {Chapters:2,Roles:3,GroupCount:1,DirectedPairCount:1,Gaps:0,Priorities.Count:0} &&
            report.People.All(p=>p.Name!="Absent") &&
            BookReviewRecords.NetworkEntries(report,"relationships","Nia",published:true).Single() is {} direction &&
            direction.Title=="Nia → Joel" && direction.Evidence.Any(e=>e.Chapter==2 && string.IsNullOrEmpty(e.Quote)) &&
            BookReviewRecords.NetworkEntries(report,"people",null,published:true).All(e=>!e.Summary!.Contains("reviewed")),
            "an authored publication uses its own profile directions and chapters without invented names or import scores");
        files[record]=Json(new {version=1,records=new[]{relationship with {SourceSha256=hashes["Joel.md"]}}});
        Check.That((await Read())?.DirectedPairCount==0,"another profile revision cannot authorize the relationship");
        files["manuscript.md"]=Encoding.UTF8.GetBytes("### Chapter 1: Another story\nNia left.");
        Check.That(await Read()==null,"the stored manuscript must match the publication manifest");
    }

    private static Task Save<T>(string path,T value)=>
        File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));

    private static async Task<StudioProject> Project(StudioWorkspace workspace,ImportedBook source,StudioDraft draft,string name)
    {
        var project=new StudioProject(Guid.NewGuid(),"The harbour","Writer","network-review",
            "1.0","",name,source.FileName,source.PageCount,source.Chapters.Count,
            source.Chapters.Sum(c=>c.Paragraphs.Count),DateTimeOffset.UtcNow,Draft:"v1");
        var directory=Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
        await Save(Path.Combine(directory,"project.json"),project);
        await Save(Path.Combine(directory,"source.json"),source);
        await Save(workspace.DraftPath(project),draft);
        return project;
    }

    private static async Task<string> View(StudioReviewHost host,StudioProject project,string tab)=>
        WebUtility.HtmlDecode(await host.GetAsync($"/manuscripts/{project.Id}/review?tab="+tab));

    private static async Task SocialMap(StudioReviewHost host)
    {
        var (source,draft)=CastNetworkChecks.Create();
        var report=CastNetwork.Build(draft,source);
        var project=await Project(host.Workspace,source,draft,report.People.First().Name);
        Task<string> Show(string view)=>View(host,project,"network&networkView="+view);
        var hub=await Show("");
        Check.That(hub.Contains("Across the manuscript") && hub.Contains("Pairs with directed evidence") &&
            hub.Contains("Characters needing review") && hub.Contains("name=\"member\"") &&
            (await View(host,project,"quality")).Contains(">passages to review</a>"),
            "Studio offers cast evidence, review priorities and membership filters from the current manuscript");

        var priority=report.Priorities.First();
        var gaps=await Show("gaps&member="+Uri.EscapeDataString(priority.Name));
        Check.That(gaps.Contains(priority.Reason) && gaps.Contains(priority.Evidence.Quote) &&
            gaps.Contains("#"+priority.Evidence.ParagraphId+"\"") && gaps.Contains("Passage to review"),
            "a priority passage links to the source behind a sparse timeline");
        var single=report.People.First(p=>p.FirstChapter!=p.LastChapter);
        var timeline=await Show("people&member="+Uri.EscapeDataString(single.Name));
        Check.That(timeline.Contains($"Sections {single.FirstChapter}–{single.LastChapter}") &&
            timeline.Contains($"{single.ReviewedChapters} of {single.Chapters} sections reviewed") &&
            timeline.Contains("#"+single.Moments.First().Evidence.ParagraphId+"\""),
            "personal review separates the full span, reviewed sections and sampled source material");

        var link=report.Pairs.SelectMany(p=>p.Moments).First(m=>m.From!=null && m.To!=null);
        var shown=await Show("relationships&member="+Uri.EscapeDataString(link.From!)+"&chapter="+link.Chapter);
        Check.That(shown.Contains($"{link.From} → {link.To}") && shown.Contains("Follow a connection") &&
            shown.Contains("class=\"review-kind\">Directed relationship") &&
            shown.Contains("#"+link.Evidence.ParagraphId+"\"") && shown.Contains(link.Evidence.Quote),
            "the selected person and section show direction and original evidence");
        Check.That((await Show("relationships&chapter=9999")).Contains("No records match these filters."),
            "section filters cannot assign a relationship to an uncited chapter");
        var groups=await Show("groups");
        Check.That(report.Groups.First().Names.All(groups.Contains) && groups.Contains("appear together") &&
            !groups.Contains("class=\"review-kind\">Directed relationship"),
            "recurring sets of names are shown separately from directed findings");
        var mentions=await Show("mentions");
        Check.That(mentions.Contains("A relationship still needs evidence.") &&
            !mentions.Contains("class=\"review-kind\">Directed relationship"),
            "a co-mention alone cannot be presented as a directed relationship");
        await Save(host.Workspace.DraftPath(project),draft with { IncludesCompleteSource=false });
        Check.That(!(await Show("")).Contains("Across the manuscript"),
            "a partial draft cannot show a whole-book review");
    }

    private static async Task GroupEvidence(StudioReviewHost host,string folder)
    {
        var (source,draft,actor)=await GroupReviewChecks.PrepareAsync(folder);
        var project=await Project(host.Workspace,source,draft,draft.Cast.Single(c=>c.Id==actor).Name);
        var group=draft.Groups!;
        var page=await View(host,project,"network&networkView=groups");
        Check.That(page.Contains("Cooperation between groups") && page.Contains(group.Interpretation) &&
            page.Contains(group.Earlier.Quote) && page.Contains(group.Later.Quote) &&
            group.First.Members.Concat(group.Second.Members).All(m=>page.Contains(m.Name) &&
                page.Contains("#"+m.Evidence.ParagraphId+"\"")),
            "two named groups need both membership evidence and a cited change in their relationship");
        await Save(host.Workspace.DraftPath(project),draft with {Groups=group with {Relation="compete"}});
        Check.That(!(await View(host,project,"network&networkView=groups")).Contains(group.Interpretation),
            "editing the approved group relationship invalidates the displayed claim");
    }

    private static async Task Continuity(StudioReviewHost host,string folder)
    {
        var (source,draft,actor)=await NetworkImportChecks.PrepareAsync(folder);
        var project=await Project(host.Workspace,source,draft,draft.Cast.Single(c=>c.Id==actor).Name);
        var study=draft.Ambitions!;
        var segments=study.Segments!;
        var first=segments[0].Circle!;
        var second=segments[1].Circle!;
        const string query="events&q=Social%20network";
        Task<string> Show(string tab=query)=>View(host,project,tab);
        Check.That((await Show()).Contains("No current playtest") &&
            (await Show("network")).Contains(">Continuous social playtest</a>") &&
            (await Show("quality")).Contains(">Social circle</a>"),
            "an unplayed network has a private proposal with links to both comparisons");
        var early=await Show("events&q=Social%20circle&chapter="+study.Plans[0].Chapter);
        var late=await Show("events&q=Social%20circle&chapter="+study.Plans[^1].Chapter);
        Check.That(early.Contains(first.Interpretation) && !early.Contains(second.Interpretation) &&
            late.Contains(second.Interpretation) && !late.Contains(first.Interpretation) &&
            late.Contains("#"+second.Confidence!.ParagraphId+"\""),
            "the earlier and later reports retain their own support and timeline");

        project=project with { Build=project.Draft };
        var build=host.Workspace.BuildPath(project);
        EditionCompiler.Write(build,project.BookId,project.Edition,project.Title,project.Author,draft,source,[actor]);
        var report=await EditionPlaytest.RunAsync(StoryPackage.Load(build),draft,source:source);
        var coverage=report.Ambitions!;
        var result=Path.Combine(Directory.CreateDirectory(Path.Combine(build,"authoring")).FullName,EditionPlaytest.FileName);
        await Save(result,report);
        await Save(Path.Combine(host.Workspace.Folder(project.Id),"project.json"),project);
        var played=await Show();
        Check.That(played.Contains("The playtest followed 4 encounters") && played.Contains("Continuous readings") &&
            played.Contains("Reputation gains") && played.Contains("Highest reputation") &&
            (await Show("events&q=Social%20circle")).Contains("formed a new alliance"),
            "a continuous reading and the individual comparisons are each verified");

        var parts=coverage.Segments!;
        var broken=parts[0] with { Circle=parts[0].Circle! with { Reports=2 } };
        foreach (var invalid in new[]{coverage with { Segments=[broken,parts[1]] },coverage with { Segments=null },
            coverage with { Network=coverage.Network! with { Reports=50 } }})
        {
            await Save(result,report with { Ambitions=invalid });
            var page=await Show();
            Check.That(page.Contains("does not match this draft") && !page.Contains("Highest reputation"),
                "an inconsistent comparison cannot certify the whole reading");
        }
        await Save(result,report with { CheckedWorldDigest="old" });
        Check.That(!(await Show()).Contains("Highest reputation"),"a stale build cannot claim reputation gains");
        await Save(host.Workspace.DraftPath(project),draft with { Literary=draft.Literary! with {SourceHash="old"} });
        Check.That(!(await Show("network")).Contains("Across the manuscript"),
            "a source mismatch hides the social review");
    }
}
