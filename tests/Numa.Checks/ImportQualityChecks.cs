using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Session;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ImportQualityChecks
{
    private sealed class EmptyEditorial : IEditionEditorialFiles
    {
        public Task<byte[]?> EditorialFileAsync(string bookId,string edition,string name,CancellationToken token) =>
            Task.FromResult<byte[]?>(null);
    }

    internal static async Task RunAsync()
    {
        const string first="Iva looked at the clock.";
        const string aside="Tomas Reed smiled. Tomas Reed walked across the square.";
        const string second="Iva returned home.";
        var anchor=new StudioEvidence("clock",first);
        var source = new ImportedBook("Crossing.pdf","source-hash",2,[
            new(1,"The square",[new("clock",1,1,first),new("side",1,1,aside)]),
            new(2,"Return",[new("return",2,2,second)])],[]);
        SceneChoice Choice(string label) => new(label,"Time passes.","",null,null,"","");
        var square = new AdaptedScene(1,1,"iva","The square","Square",first,[],[],[anchor],
            [new("fixture","clock","The face is high above the square.","source",[anchor])],[Choice("Leave the square")]);
        var home = new AdaptedScene(2,2,"iva","Return","Home",second,[],[],[new("return",second)],[],[Choice("Stay")]);
        var draft = new StudioDraft(new("A summer","Square",["Follow the source."],[],[anchor]),
            [new("iva","Iva",[],"A visitor.","","",[anchor])],[square,home]);

        var unclear = draft with
        {
            Cast=[..draft.Cast,new("ben","Ben",["Guide","The clerk"],"A guide.","","",[anchor]),
                new("rey","Rey",["Guide"],"Another guide.","","",[anchor])],
            Scenes=[square with { Present=["ben"],Choices=[Choice("Ask for help") with
                { RelationshipTo="ben",RelationshipState="Grateful." }] },home]
        };
        var gaps = ImportQuality.Inspect(unclear,source);
        Check.That(gaps.Issues["Identity"]>=4 && gaps.Issues["Relationships"]==1 && gaps.Issues["Setting"]>0,
            "ambiguous aliases, a relationship lacking local support and a sparse place are distinct editorial checks");
        Check.That(gaps.Checks[0] is { Priority:true,Area:"Identity" } &&
            gaps.Checks[0].Reason.Contains("Ben") && gaps.Checks[0].Reason.Contains("Rey"),
            "a shared alias outranks ordinary missing evidence");
        Check.Throws<InvalidDataException>(()=>FullBookCompiler.CreateDraft(source,new("Crossing","Writer","",["Guide"]),unclear),
            "an ambiguous alias cannot inherit the first profile in file order");
        var broken = draft with { Scenes=[
            square with { Present=["unknown"], Choices=[Choice("Wait") with { Local=true }],
                SocialNotes=[new("knowledge","Private future information","source",new("return",second))] },
            home with { Choices=[Choice("Go back") with { TargetOrder=1 }] }] };
        var risks=ImportQuality.Inspect(broken,source);
        Check.That(risks.PriorityCount==4 && risks.Checks.Take(4).All(c=>c.Priority) &&
            risks.Issues["Dead ends"]==2 && risks.Issues["Knowledge leaks"]==1 && risks.Issues["Unresolved references"]==1 &&
            !JsonSerializer.Serialize(risks).Contains("Private future information"),
            "unavailable knowledge, missing people, local-only encounters and invalid destinations are prioritized without storing private notes");
        var overflow=ImportQuality.Inspect(draft with { Scenes=Enumerable.Range(1,60)
            .Select(i=>square with { Order=i,Choices=[] }).ToList() },source);
        Check.That(overflow.PriorityCount==60 && overflow.Checks.Count(c=>c.Priority)==48,
            "a long route counts every priority finding and keeps a bounded sample");
        var oldAnchor=anchor with { ParagraphId="previous" };
        var reviewed=draft with
        {
            Cast=[draft.Cast[0] with { Motivation="Make the crossing",IntroductionReviewed=true,
                Evidence=[oldAnchor],Phases=[new(7,"Anxious",oldAnchor)] }],
            Scenes=[square with { Evidence=[oldAnchor], SocialNotes=[new("belief","The clock is slow.","inferred",oldAnchor)] }]
        };
        var rebuilt=FullBookCompiler.CreateDraft(source,new("Crossing","Writer","",["Iva"]),reviewed);
        Check.That(rebuilt.Cast.Single(c=>c.Id=="iva") is { Motivation:"Make the crossing",IntroductionReviewed:true,
                Phases:[{ Chapter:1,Evidence.ParagraphId:"clock" }] } &&
            rebuilt.Scenes.Single(s=>s.Viewpoint=="iva" && s.Chapter==1).SocialNotes is [{ Evidence.ParagraphId:"clock" }],
            "a reviewed profile, outlook and social correction follow a unique source quotation across imports");
        var ignored = ImportQuality.Inspect(draft,source,register:new(source.Sha256,[]) { IgnoredNames=["Tomas Reed"] });
        Check.That(!ignored.Issues.ContainsKey("Possible missing people"),
            "an exact-source cast register can explain false-positive names");
        Check.Throws<OperationCanceledException>(()=>ImportQuality.Inspect(draft,source,new CancellationToken(true)),
            "a cancelled import stops before source analysis");

        var temp = Directory.CreateTempSubdirectory("numa-quality-");
        try
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.Configuration["Numa:Studio:Path"]=temp.FullName;
            builder.Services.AddDistributedMemoryCache();
            builder.Services.AddSession();
            await using var app = builder.Build();
            var workspace = new StudioWorkspace(builder.Configuration,app.Services,app.Lifetime);
            var project = new StudioProject(Guid.NewGuid(),"Crossing","Writer","crossing","1.0","A summer","Iva",
                "Crossing.pdf",2,2,3,DateTimeOffset.UtcNow,Draft:"v1",Build:"v1");
            var directory = workspace.BuildPath(project);
            Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
            async Task Save<T>(string file,T value) => await File.WriteAllBytesAsync(file,JsonSerializer.SerializeToUtf8Bytes(value,JsonSerializerOptions.Web));
            await Save(Path.Combine(workspace.Folder(project.Id),"project.json"),project);
            await Save(Path.Combine(workspace.Folder(project.Id),"source.json"),source);
            await Save(workspace.DraftPath(project),draft);
            EditionCompiler.Write(directory,project.BookId,project.Edition,project.Title,project.Author,draft,source,["iva"]);
            var report = await EditionPlaytest.RunAsync(StoryPackage.Load(directory),draft,source:source);
            var path = Path.Combine(directory,"authoring",EditionPlaytest.FileName);
            await Save(path,report);
            var quality = workspace.PlaytestReport(project)!.Quality!;
            Check.That(quality.Origins[ImportQualityReport.Original]>0 && quality.Origins[ImportQualityReport.Inference]>0 &&
                quality.Origins[ImportQualityReport.Proposal]>0 && quality.Origins[ImportQualityReport.Reader]==0 &&
                quality.Checks.Single(c=>c.Area=="Possible missing people") is { Title:"Tomas Reed",Section:1,Paragraph:"side" } &&
                !File.ReadAllText(path).Contains(aside),"the playtest records candidate evidence and provenance without copying the manuscript");

            using var cache = new MemoryCache(new MemoryCacheOptions());
            var playtest = new PlaytestEdition(builder.Configuration,new EmptyEditorial());
            var session = app.Services.GetRequiredService<ISessionStore>().Create("quality",TimeSpan.FromMinutes(10),
                TimeSpan.FromMinutes(1),()=>true,true);
            var published = new BookCatalog(directory).Current(project.BookId);
            var opening = PreviewNavigation.Open(published,published.StartReading("as-iva"));
            var rain = await PreviewNavigation.AdvanceAsync(published,opening,null,"It starts raining",()=>null,environment:true);
            session.Set($"studio-reading:{project.Id:D}:{project.Build}",JsonSerializer.SerializeToUtf8Bytes(rain.State));
            ReviewModel Page() => new(workspace,cache,playtest)
            {
                PageContext = new PageContext { HttpContext=new DefaultHttpContext { Session=session,RequestServices=app.Services } }
            };
            var review = Page();
            Check.That(await review.OnGetAsync(project.Id.ToString("D"),"quality","Tomas",1) is PageResult &&
                review.Records.Single().Evidence.Single() is { Paragraph:"side",Quote:aside } &&
                review.Quality?.Origins[ImportQualityReport.Reader]==1 &&
                workspace.PlaytestReport(project)!.Quality!.Origins[ImportQualityReport.Reader]==0,
                "review filters jump to the exact source and current preview changes stay session-local");
            var levels=new Dictionary<string,string> { ["Trust"]="Unknown" };
            var link=new CastRelationship("iva","Iva",null,"Guide","Ch. 1",1,1,[1],levels,"Wait until dark","",
                "Iva/profile.md","hash","Interaction with Guide",null,"cast.json","digest")
                { ConflictingRegisterEntry=new("Ch. 1",levels,"Leave at noon","") };
            await Save(Path.Combine(workspace.Folder(project.Id),CastRelationshipReport.FileName),new CastRelationshipReport(1,[link],[]));
            var priority=Page();
            Check.That(await priority.OnGetAsync(project.Id.ToString("D"),"quality","Priority review",1) is PageResult &&
                priority.Quality?.PriorityCount==2 && priority.Records.Count==2 &&
                priority.Records[0].Kind.Contains("Motive conflicts") && priority.Records[1].Kind.Contains("Unresolved subjects") &&
                !JsonSerializer.Serialize(priority.Quality).Contains("Wait until dark") &&
                workspace.PlaytestReport(project)!.Quality!.PriorityCount==0,
                "Studio joins private profile conflicts and unresolved references at review time only");
            await Save(path,report with { Quality=null });
            var prior = await File.ReadAllBytesAsync(path);
            var legacy = Page();
            Check.That(await legacy.OnGetAsync(project.Id.ToString("D"),"quality","Tomas",1) is PageResult &&
                legacy.Records.Count==1 && (await File.ReadAllBytesAsync(path)).SequenceEqual(prior),
                "earlier playtest reports stay readable and unchanged when Studio derives a local quality review");
            var routes = Page();
            Check.That(await routes.OnGetAsync(project.Id.ToString("D"), "routes", "Iva", 2) is PageResult &&
                routes.Records is [{ Id: "iva", Edit: { Kind: "scene", Index: 0 } } route] &&
                route.Chapters.SequenceEqual([1, 2]) && route.Evidence.Any(e => e.Paragraph == "clock"),
                "filtering by a later chapter still links to the start of the character's longest stretch and its source");
            var single = Page();
            single.CompareRole = "iva";
            Check.That(await single.OnGetAsync(project.Id.ToString("D"), "routes", "Single options only", null) is PageResult &&
                single.Total == 1 && single.ComparisonMessage != null,
                "a route with single options remains searchable and cannot manufacture a comparison");
            const string line = "Will you check the clock for me?";
            var initiative = new StoryEventRule("clock-help", new("square", "ask"), "iva", "square", "Watch the crossing.")
            {
                Delay = 8, Evidence = first, Initiative = new(7)
                {
                    Request = new(line) { DeclineAfterBreach = true }, Cost = 2, DisclosureCost = 1, GraceMinutes = 3
                },
                Discoveries = [new("square", "There is a mark on the dial.") { Sense = "sight", Interrupt = true }]
            };
            await Save(Path.Combine(workspace.Folder(project.Id),"project.json"),project with { Build = null });
            await Save(workspace.DraftPath(project), draft with { EventRules = [initiative] });
            var events = Page();
            Check.That(await events.OnGetAsync(project.Id.ToString("D"),"events",line,null) is PageResult &&
                events.Records is [{ Kind: "Character initiative" } entry] &&
                entry.Fields.Any(f => f is { Label: "Decision maker", Value: "Iva" }) &&
                entry.Fields.Any(f => f is { Label: "Disclosure cost", Value: "1" }) &&
                entry.Fields.Any(f => f.Label.Contains("broken") && f.Value == "Yes") &&
                entry.Fields.Any(f => f.Value?.Contains("requires sight") == true && f.Value.Contains("interrupts a wait")) &&
                entry.Evidence.Any(e => e.Quote == first),
                "Book Review finds the speaker's words, decision costs, promise rule, discovery conditions and source evidence");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed import evidence coverage, confidence categories, source navigation, preview isolation and older reports.");
    }
}
