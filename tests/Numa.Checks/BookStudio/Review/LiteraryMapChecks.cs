using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LiteraryMapChecks
{
    private const string Aside="A quiet wave of relief came and went.";

    private static string StudioFolder([CallerFilePath] string file="") =>
        Path.GetFullPath("../../../../src/Numa.BookStudio",Path.GetDirectoryName(file)!);

    internal static async Task RunAsync()
    {
        await FixtureAsync();
        var studio=StudioFolder();
        var config=JsonSerializer.Deserialize<JsonElement>(await File.ReadAllBytesAsync(
            Path.Combine(studio,"appsettings.Development.json"))).GetProperty("Numa").GetProperty("Studio");
        var title=config.GetProperty("PlaytestBook").GetString()!;
        var plan=config.TryGetProperty("ResponseRehearsal",out var setting) && setting.GetString() is { Length: >0 } path
            ? Path.GetFullPath(path,studio) : null;
        await PublicationAsync(Program.LatestBookPath(title),plan);
    }

    private static LiteraryMap Map(BookEdition book,ThemeRehearsal? plans=null) =>
        LiteraryMap.Read(book,ExpansionAssessment.Inspect(book,null,default),plans?.Chapters ?? [],
            plans?.WardrobeNotes ?? [],null,null,default);

    private static BookEdition Fixture(bool young=false,bool approved=true)
    {
        var root=JsonSerializer.SerializeToNode(ExpansionReviewChecks.Fixture().Book,JsonSerializerOptions.Web)!;
        root["cover"]="cover.png";
        root["formatVersion"]=BookEdition.TreatmentFormat;
        var scenes=root["scenes"]!.AsArray();
        var first=scenes[0]!;
        var second=scenes[1]!;
        first["passage"]=ExpansionReviewChecks.Opening+"\n\nThe leather case lay nearby.";
        if (approved)
            first["treatments"]=JsonSerializer.SerializeToNode(new[]
            {
                new LiteraryTreatment("emotion",2,ExpansionReviewChecks.Cue,Aside),
                new LiteraryTreatment("intimacy",1,ExpansionReviewChecks.Cue,"The stillness held their attention for a moment.")
            },JsonSerializerOptions.Web);
        else first.AsObject().Remove("expansion");
        second["ending"]=false;
        second["passage"]="The leather case had gone. The tide had turned.";
        second["actions"]=JsonSerializer.SerializeToNode(new[]{
            new StoryAction{Id="return",Label="Go back",Passage="Lia went home.",To="home"}
        },JsonSerializerOptions.Web);
        second["direction"]=JsonSerializer.SerializeToNode(new SceneDirection("The tide had turned.",
            new Dictionary<string,string>{{"detail","authored only"},{"phase","aftermath"}}),JsonSerializerOptions.Web);
        scenes.Add(JsonSerializer.SerializeToNode(new Scene{ Id="home",Chapter=3,Title="Home",ViewpointId="lia",
            ViewpointName="Lia",Location="Home",Passage="The curtains were closed.",Ending=true },JsonSerializerOptions.Web));
        if (young) root["calendar"]=JsonSerializer.SerializeToNode(new StoryCalendar {FirstYear=2040,
            Ages=[new("lia",2025,1,"room",ExpansionReviewChecks.Cue)]},JsonSerializerOptions.Web);
        var book=root.Deserialize<BookEdition>(JsonSerializerOptions.Web)!;
        book.Validate();
        return book;
    }

    private static async Task FixtureAsync()
    {
        var book=Fixture();
        var map=Map(book);
        Check.That(map.Passages is [{IsApproved:true,Treatments.Count:2},{Protected:true}] &&
            map.Motifs.Any(m=>m.Chapters.SequenceEqual([1,2])) &&
            map.Passages.All(p=>p.Marks.Any(m=>m.Area=="embodiment" && m.Origin==LiteraryOrigin.Wording)) &&
            map.Passages[1].Marks.All(m=>m.Area is not ("intimacy" or "fetishism")),
            "an ordinary case can recur without implying attraction or a permission");
        var played=new AgencyPlaytest(book).ProbeLiterary(map.Passages,default);
        Check.That(played[0] is { Reached:true,Played:true,ExplicitEligible:true,Available.Count:2 } &&
            played[1] is { ExplicitEligible:false,Available.Count:0 },
            "live rules must hold again after restore");
        var young=Fixture(young:true);
        Check.That(new AgencyPlaytest(young).ProbeLiterary(Map(young).Passages,default)[0] is
            {ExplicitEligible:false,Available:[{Kind:"emotion"}]},
            "a known age conflict blocks the intimate treatment even when an editorial approval exists");
        var gap=Map(Fixture(approved:false));
        Check.That(gap.Passages[0].Site.Status==ExpansionStatus.Incomplete && !gap.Passages[0].IsApproved &&
            gap.Passages[0].Suggestions.Any(m=>m.ReviewKind=="dialogue") &&
            gap.Passages.All(p=>p.Suggestions.All(m=>m.ReviewKind!="intimacy")) && gap.Passages[1].Suggestions.Count==0,
            "dialogue can suggest a response, never permission or a treatment inside protected text");
        Check.Throws<OperationCanceledException>(()=>new AgencyPlaytest(book).ProbeLiterary(map.Passages,new(true)),
            "cancel before walking a selected page");
        var temp=Directory.CreateTempSubdirectory("numa-map-");
        try
        {
            var directory=temp.CreateSubdirectory("edition").FullName;
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(directory,book);
            await using var host=new StudioReviewHost(temp.CreateSubdirectory("studio"),title:book.Id,
                editorial:new BookReviewChecks.StoredEditorial(new Dictionary<string,byte[]>()));
            host.LoadTitle(CatalogStorageChecks.ReadPackages(directory,catalog));
            string url=$"/manuscripts/{book.Id}/review?tab=themes";
            async Task<string> View(string fields)=>WebUtility.HtmlDecode(await host.GetAsync(url+fields));
            var summary=await View("&mapPage=1");
            Check.That(summary.Contains("Literary chapter map") && summary.Contains("mapViewpoint") &&
                summary.Contains("Wording · leather") && !summary.Contains(Aside),
                "the private chapter map offers timeline filters without rendering treatment paragraphs");
            var detail=await View("&mapViewpoint=Lia&mapKind=emotion&mapState=approved&mapChapter=1&compareChapter=1");
            Check.That(detail.Contains("Decision played and reloaded") && detail.Contains("Available after reload") &&
                detail.Contains("Explicit access verified after reload") && detail.Contains("Character profile") &&
                detail.Contains("Test choices") && !detail.Contains(Aside),
                "the mapped chapter uses verified visits for this precise viewpoint");
            var denied=await View("&mapState=approved&mapChapter=2");
            Check.That(denied.Contains("No passages match this selection."),"a blocked chapter cannot be approved by a filter");
            var recurring=await View("&mapArea=embodiment&mapEvidence=Wording&mapMotif="+
                Uri.EscapeDataString("Wording · leather")+"&mapChapter=2");
            Check.That(recurring.Contains("Recurring detail timeline") && recurring.Contains("mapChapter=1") &&
                recurring.Contains("Protected text"),"a recurring material links both chapters in order");
            Console.WriteLine("Passed independent chapter map, origin, age, approval, motif filtering and Studio replay checks.");
        }
        finally {temp.Delete(true);}
    }

    internal static async Task PublicationAsync(string path,string? planPath=null)
    {
        var catalog=new BookCatalog(path);
        var edition=catalog.Latest.Single();
        var book=edition.Book;
        ThemeRehearsal? plan=null;
        if (planPath!=null)
        {
            var digest=JsonSerializer.Deserialize<JsonElement>(await File.ReadAllBytesAsync(Path.Combine(path,"references.json")))
                .GetProperty("manuscript").GetProperty("sha256").GetString()!;
            plan=await ThemeRehearsal.LoadAsync(planPath,book,digest,default);
        }
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var map=Map(book,plan);
        var chapters=map.Passages.Select(p=>p.Chapter).Distinct().Count();
        var citations=map.Passages.SelectMany(p=>p.Marks).ToArray();
        var sample=StudioSource.Sample(map.Passages.Where(p=>!p.Narration && p.Scene.Actions.Count>0).ToArray(),4);
        var played=new AgencyPlaytest(book,edition.StartReading).ProbeLiterary(sample,default);
        Check.That(chapters==book.Scenes.Where(s=>!s.Ending && !PovChoices.IsPicker(book,s))
                .Select(s=>s.Chapter).Distinct().Count() &&
            map.Passages.All(p=>p.Marks.Where(m=>m.Origin==LiteraryOrigin.Wording)
                .All(m=>(p.Action?.Passage ?? p.Scene.Passage).Contains(m.Cue!,StringComparison.Ordinal))) &&
            map.Motifs.All(m=>m.Chapters.Count>1 && m.Chapters.SequenceEqual(m.Chapters.Distinct().Order())) &&
            map.Motifs.Count>0 && played.Any(s=>s.Played) &&
            (book.HasExpansions || !map.Passages.Any(p=>p.IsApproved)),
            "all chapter leads are cited, recurring and grounded without manufactured permission");
        if (plan!=null)
            Check.That(plan.Chapters.Count>0 && plan.Chapters.All(a=>map.Passages.Any(p=>p.Scene.Id==a.Site.SceneId &&
                p.Marks.Any(m=>m.Origin==LiteraryOrigin.Proposal && m.Cue==a.Site.Quote))) &&
                plan.WardrobeNotes.All(n=>map.Passages.Any(p=>p.Scene.Id==n.SceneId &&
                    p.Marks.Any(m=>m.Cue==n.Article.Evidence))),
                "the verified private register and independent material cues remain tied to their own scenes");
        Console.WriteLine($"{book.Title} {book.Edition} · {chapters} chapters · {map.Passages.Count} passages · "+
            $"{map.Motifs.Count} recurring details · {citations.Count(m=>m.Origin==LiteraryOrigin.Wording)} wording leads · "+
            $"{plan?.Chapters.Count ?? 0} editorial readings · {map.Passages.Count(p=>p.IsApproved)} approved · "+
            $"{map.Passages.Sum(p=>p.Suggestions.Count)} treatment leads · "+
            $"{played.Count(p=>p.Played)}/{played.Count} decisions played and reloaded · {timer.ElapsedMilliseconds} ms");
        if (planPath!=null && plan!=null)
            await PublishedMapAsync(path,planPath,plan,catalog,book);
    }

    private static async Task PublishedMapAsync(string path,string planPath,ThemeRehearsal plan,
        BookCatalog catalog,BookEdition book)
    {
        var temp=Directory.CreateTempSubdirectory("numa-map-host-");
        try
        {
            string[] names=["references.json","authoring/cast.json","authoring/cast-relationships.json",
                "authoring/cast-identity-review.json"];
            var files=names.Where(n=>File.Exists(Path.Combine(path,n)))
                .ToDictionary(n=>n,n=>File.ReadAllBytes(Path.Combine(path,n)));
            await using var host=new StudioReviewHost(temp,title:book.Id,plans:planPath,
                editorial:new BookReviewChecks.StoredEditorial(files));
            host.LoadTitle(CatalogStorageChecks.ReadPackages(path,catalog));
            var first=plan.Chapters.First();
            var url=$"/manuscripts/{book.Id}/review?tab=themes&mapArea=interpretation&mapEvidence=Proposal";
            var overview=WebUtility.HtmlDecode(await host.GetAsync(url));
            var page=WebUtility.HtmlDecode(await host.GetAsync(url+"&mapChapter="+first.Chapter));
            Check.That(overview.Contains("Literary timeline") && overview.Contains("mapPage=2") &&
                page.Contains("Read the manuscript") && page.Contains(first.Site.Quote) &&
                page.Contains(first.Focus) && page.Contains("Play and reload") && !page.Contains("Compare treatments"),
                "a verified published register links to the passage without offering draft edits");
            Console.WriteLine("Passed published map, original manuscript links, private proposals and pagination.");
            foreach (var (index,voice) in plan.Voices.Index().Where(p=>p.Item.LastChapter>p.Item.FirstChapter).Take(2))
            {
                var speech=WebUtility.HtmlDecode(await host.GetAsync($"/manuscripts/{book.Id}/review?tab=themes"));
                string Field(string name)=>Regex.Match(speech,"name=\""+name+"\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
                var cookie=string.Join("; ",host.Headers.SetCookie.Select(h=>h!.Split(';')[0]));
                using var form=new FormUrlEncodedContent(new Dictionary<string,string>
                {
                    ["__RequestVerificationToken"]=Field("__RequestVerificationToken"),["digest"]=Field("digest"),
                    ["voiceNumber"]=(index+1).ToString(),["voiceWords"]=voice.Request.TrimEnd('.')+"."
                });
                var result=WebUtility.HtmlDecode(await host.SendAsync($"/manuscripts/{book.Id}/review?handler=TryVoice",200,form,cookie));
                Check.That(result.Contains(voice.Recall) && result.Contains(voice.Repair) &&
                    result.Contains("Earlier apology · no reminder") && result.Contains("Skipped request · no reminder"),
                    "the same voice can take the initiative in a later encounter and leave other histories alone");
                Console.WriteLine($"Passed listener period through Studio · chapter {voice.FirstChapter}.");
            }
            foreach(var target in plan.Chapters.Where(r=>r.Exchange!=null).Take(4))
            {
                var comparison=WebUtility.HtmlDecode(await host.GetAsync(
                    $"/manuscripts/{book.Id}/review?tab=themes&compareChapter={target.Chapter}"));
                var reply=target.Exchange!;
                Check.That(comparison.Contains(reply.Insist) && comparison.Contains(reply.Apology) &&
                    comparison.Contains(reply.Withdraw) && comparison.Contains(reply.Explain) &&
                    comparison.Contains("All four paths replayed independently.") &&
                    (reply.Address?.CompanyCue==null || comparison.Contains(reply.Address.CompanyCue) &&
                        comparison.Contains(reply.PublicReply)) &&
                    (reply.Capability?.PublicAmused==null || comparison.Contains(reply.Capability.PublicAmused)) &&
                    (reply.Capability?.PublicAngry==null || comparison.Contains(reply.Capability.PublicAngry)) &&
                    (reply.FollowThrough==null || comparison.Contains(reply.FollowThrough.Resistance)),
                    "the proposed exchange was rehearsed on separate restored paths");
                if (reply.Capability is {} capability && reply.Request is {} request)
                {
                    string Field(string name)=>Regex.Match(comparison,"name=\""+name+"\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
                    var cookie=string.Join("; ",host.Headers.SetCookie.Select(h=>h!.Split(';')[0]));
                    async Task<string> Submit(string words,string mood,int status=200)
                    {
                        using var form=new FormUrlEncodedContent(new Dictionary<string,string>
                        {
                            ["__RequestVerificationToken"]=Field("__RequestVerificationToken"),
                            ["digest"]=status==409 ? "expired" : Field("digest"),
                            ["trialChapter"]=target.Chapter.ToString(),["trialWords"]=words,["trialMood"]=mood
                        });
                        return WebUtility.HtmlDecode(await host.SendAsync($"/manuscripts/{book.Id}/review?handler=TrySpeech",
                            status,form,cookie));
                    }
                    var tried=await Submit(request.TrimEnd('.')+".","angry");
                    var result=tried.Split("Private trial · Reported instruction").Last().Split("</details>").First();
                    var expected=reply.Address?.CompanyCue==null ? capability.Angry : capability.PublicAngry ?? reply.PublicReply;
                    Check.That(tried.Contains("Private trial · Reported instruction") && result.Contains(expected) &&
                        result.Contains("Claimed means blocked") && reply.Address?.Bind().Permits(result)!=false,
                        "the private form replays changed words with the correct audience and preserves concealment");
                    var control=await Submit("I tell the clockmaker to repair the clock.","amused");
                    Check.That(control.Contains("No matching response could be verified") &&
                        !control.Contains("Private trial · Reported instruction"),"the form cannot substitute another listener");
                    await Submit(request,"amused",409);
                }
                Console.WriteLine($"Passed spoken exchange through Studio · chapter {target.Chapter}.");
            }
            foreach (var target in plan.Chapters.Where(r=>r.Adaptation!=null)
                .DistinctBy(r=>book.FindScene(r.Site.SceneId)!.ViewpointId).Take(2))
            {
                var comparison=WebUtility.HtmlDecode(await host.GetAsync(
                    $"/manuscripts/{book.Id}/review?tab=themes&compareChapter={target.Chapter}"));
                var arc=target.Adaptation!;
                Check.That(comparison.Contains(arc.SelfView) && comparison.Contains(arc.Alternative) &&
                    comparison.Contains(arc.Cue) && comparison.Contains(arc.Strategy) &&
                    comparison.Contains("Both histories reached the decision after reload."),
                    "the published routine comparison displays both replayed paths and competing explanations");
                Console.WriteLine($"Passed self-perception through Studio · chapter {target.Chapter}.");
            }
            foreach (var target in plan.Chapters.Where(r=>r.Attention!=null)
                .OrderByDescending(r=>r.Attention!.EarlierChapter!=null)
                .DistinctBy(r=>book.FindScene(r.Site.SceneId)!.ViewpointId).Take(2))
            {
                var comparison=WebUtility.HtmlDecode(await host.GetAsync(
                    $"/manuscripts/{book.Id}/review?tab=themes&compareChapter={target.Chapter}"));
                var detail=target.Attention!;
                Check.That(comparison.Contains(detail.First) && comparison.Contains(detail.Alternative) &&
                    comparison.Contains(detail.Cue) && comparison.Contains(detail.Response) &&
                    comparison.Contains(detail.EarlierChapter==null ? "Cue and choice verified" :
                        "The same detail carried a different meaning"),"the private sensory comparison reaches the cited scene");
                Console.WriteLine($"Passed selective attention through Studio · chapter {target.Chapter}.");
            }
            foreach (var target in plan.Chapters.Where(r=>r.Subtext!=null)
                .DistinctBy(r=>book.FindScene(r.Site.SceneId)!.ViewpointId).Take(2))
            {
                var comparison=WebUtility.HtmlDecode(await host.GetAsync(
                    $"/manuscripts/{book.Id}/review?tab=themes&compareChapter={target.Chapter}"));
                Check.That(comparison.Contains("Audience coverage") && comparison.Contains(target.Subtext!.Purpose) && comparison.Contains(target.Subtext.Alternative) &&
                    (target.Subtext.Perception is not {} study || comparison.Contains(study.Source) &&
                        comparison.Contains(study.Outcome) && comparison.Contains(study.Consequence) &&
                        (study.Spoken==null || comparison.Contains("With the proposed listener present in both histories")) &&
                        comparison.Contains("Recorded in play")) &&
                    comparison.Contains(target.Subtext.Suspicion) && comparison.Contains("The same public outcome survived both replays"),
                    "Studio distinguishes possible intent, observer evidence and a second reading of the same visible choice");
                Console.WriteLine($"Passed private subtext through Studio · chapter {target.Chapter}.");
            }
            foreach (var target in plan.Chapters.Where(r=>r.Expectation!=null)
                .DistinctBy(r=>book.FindScene(r.Site.SceneId)!.ViewpointId).Take(2))
            {
                var comparison=WebUtility.HtmlDecode(await host.GetAsync(
                    $"/manuscripts/{book.Id}/review?tab=themes&compareChapter={target.Chapter}"));
                Check.That(comparison.Contains(target.Expectation!.Question) &&
                    comparison.Contains(target.Expectation.Alternative) &&
                    comparison.Contains(target.Expectation.Signals[^1].Meaning) &&
                    comparison.Contains("Both paths reached this outcome after reload."),
                    "the published review compares replayed histories and keeps the alternatives private");
                Console.WriteLine($"Passed changing expectations through Studio · chapter {target.Chapter}.");
            }
        }
        finally {temp.Delete(true);}
    }
}
