using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Numa.Checks;

// Reads the registered profiles in memory. It never imports a production
// manuscript into a project, clones an edition or writes a reading.
internal static class RelationshipAudit
{
    internal static async Task RunAsync(string project,string path,string? planPath=null)
    {
        var edition=StoryPackage.Load(Path.GetFullPath(path));
        var book=edition.Book;
        async Task<byte[]> Input(string relative)
        {
            BookProjectFiles.CheckPath(relative);
            return await File.ReadAllBytesAsync(Path.Combine(project,relative));
        }
        var index=JsonSerializer.Deserialize<JsonElement>(await Input("index.json"));
        Check.That(index.GetProperty("bookId").GetString()==book.Id,"audit must use the matching edition");
        var master=index.GetProperty("source").GetProperty("path").GetString()!;
        BookProjectFiles.CheckPath(master);
        var manuscript=await ManuscriptImporter.ImportAsync(Path.GetFullPath(Path.Combine(project,master)),default,false);
        var chapters=manuscript.Chapters.ToDictionary(c=>c.Number,c=>c.Title);
        var passages=book.Scenes.Where(s=>!s.Ending && s.ViewpointId==FullBookCompiler.BaselineId)
            .ToLookup(s=>s.Chapter);
        var matchingText=manuscript.Chapters.Count(c=>passages[c.Number].Any(s=>s.Title==c.Title &&
            s.Passage==string.Join("\n\n",c.Paragraphs.Select(p=>p.Text))));
        Console.WriteLine($"Master · {matchingText}/{chapters.Count} complete titles and passages match.");
        var castPath=index.GetProperty("registers").GetProperty("cast").GetString()!;
        var manifest=JsonSerializer.Deserialize<JsonElement>(await Input(castPath));
        using var buffer=new MemoryStream();
        using (var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true))
        {
            async Task Add(string name,byte[] content)
            {
                await using var target=zip.CreateEntry(name).Open();
                await target.WriteAsync(content);
            }
            var entries=new List<object>();
            foreach (var group in manifest.GetProperty("groups").EnumerateArray())
            {
                var register=group.GetProperty("register").GetString()!;
                var data=await Input(register);
                var people=JsonSerializer.Deserialize<JsonElement>(data);
                var reference=new BookProjectReference(register,Convert.ToHexString(SHA256.HashData(data)));
                foreach (var entry in people.GetProperty("characters").EnumerateArray())
                {
                    var name=entry.GetProperty("name").GetString()!;
                    var source=entry.GetProperty("profile").GetString()!;
                    var profile=$"member-{entries.Count}/profile.md";
                    await Add(profile,await Input(source));
                    var origin=ProfileOrigin.FromRegister(entry,name,source,reference,chapters);
                    entries.Add(new {profile,origin});
                }
            }
            await Add("cast.json",JsonSerializer.SerializeToUtf8Bytes(new {version=2,characters=entries},StudioWorkspace.Json));
        }
        var cast=await CastPackage.LoadAsync(buffer,Convert.ToHexString(SHA256.HashData(buffer.ToArray())),default);
        var fresh=cast.Relationships;
        var archive=new AuthoredReview(async (file,token)=>{
            BookProjectFiles.CheckPath(file);
            var input=Path.Combine(path,file);
            return File.Exists(input) ? await File.ReadAllBytesAsync(input,token) : null;
        });
        await archive.LoadAsync(book.Edition,book.Id,true,default);
        if (archive.Manifest?.Manuscript is {} registered)
            Check.That(registered.Sha256.Equals(manuscript.Sha256,StringComparison.OrdinalIgnoreCase),
                "the edition and registered manuscript must have the same source fingerprint");
        var stored=await archive.PublishedRelationshipsAsync(book.Edition,default) ??
            throw new InvalidDataException("This edition needs its cast and relationship archive.");
        foreach (var (label,report) in new[]{("Published",stored),("Current project",fresh)})
        {
            var review=new ThemeReview(report,null,null,book,null,null);
            Console.WriteLine($"{label} · {book.Title} · {book.Edition} · {review.Imported} psychology profiles, "+
                $"{review.Authored} periods, {report.Findings.Count} warnings, {report.Records.Count(r=>r.CitedChapters.Count==0)} uncited.");
            Check.That(review.Periods.Length==report.Records.Count &&
                review.Entries(default).Count()>=report.Records.Count,"Studio review includes all relationship periods");
        }
        foreach (var finding in fresh.Findings.Take(20)) Console.WriteLine(finding);
        var matching=fresh.Records.Select(r=>r.ActorId).Distinct().Count(id=>
            fresh.ForActor(id).First().SourceSha256==stored.ForActor(id).FirstOrDefault()?.SourceSha256);
        Console.WriteLine($"{matching} identical profile digests. {book.Responses?.Count ?? 0} compiled responses.");
        var ids=JsonSerializer.Deserialize<CastIdentityReview>(await File.ReadAllBytesAsync(Path.Combine(path,"authoring",
            CastIdentityReview.FileName)),StudioWorkspace.Json)!;
        var profiles=new ThemeReview(fresh,null,null,book,null,null,ids);
        var attitudes=profiles.Attitudes;
        Console.WriteLine($"Directed attitudes · {attitudes.Length}, {attitudes.Count(a=>a.Reverse!=null)/2} reciprocal pairs, "+
            $"{attitudes.Count(a=>a.ParallelChapters.Length>0)} have choices on both routes in a chapter, "+
            $"{attitudes.Count(a=>a.Encounters.Length>0)} with confirmed co-presence.");
        Check.That(attitudes.All(a=>a.FromId!=a.ToId && (a.Reverse==null ||
            attitudes.Any(b=>b.FromId==a.ToId && b.ToId==a.FromId && b.Text==a.Reverse))),"a reverse account comes from the other authoring profile");
        if (planPath!=null)
        {
            var plans=await ThemeRehearsal.LoadAsync(planPath,book,manuscript.Sha256,default);
            Console.WriteLine($"Verified {plans.WardrobeNotes.Count} cited observations · "+
                $"{plans.WardrobeNotes.Where(n=>n.Identified).DistinctBy(n=>n.Article.Key).Count()} linked articles · "+
                $"{plans.WardrobeNotes.Where(n=>n.ByClass).DistinctBy(n=>n.Article.Key).Count()} article classes · "+
                $"{plans.WardrobeNotes.Count(n=>n.Echo!=null)} material comparisons · "+
                $"{plans.WardrobeNotes.Count(n=>n.Unlinked)} unlinked details · "+
                $"{plans.WardrobeNotes.Count(n=>n.Signal!=null)} sensory associations · "+
                $"{plans.WardrobeNotes.Count(n=>n.Article.EffectiveRiseMm.HasValue)} measured footwear references.");
            int verified=0,suggested=0;
            var start=System.Diagnostics.Stopwatch.StartNew();
            foreach (var plan in plans.Proposals)
            {
                var match=ThemeRehearsal.Run(plan,book,edition.StartReading,stored,ids,default);
                var proof=match.Proof;
                Console.WriteLine($"{plan.Chapter}–{plan.LaterChapter} · {plan.Title} · {proof.Status} · "+
                    $"suggested {proof.Suggested} · skipped {proof.ControlExcluded} · reloaded {proof.Replayed}");
                if (proof.Status=="verified") verified++;
                if (proof.Suggested) suggested++;
            }
            Console.WriteLine($"Verified {verified}/{plans.Proposals.Count} reactions with later choices, "+
                $"{suggested} suggested, {start.Elapsed.TotalSeconds:F2}s. No publication.");
            Check.That(verified==plans.Proposals.Count,"every proposed reaction must change the later choice and survive a reload");
            var replay=new AgencyPlaytest(edition);
            int matches=0,distinct=0;
            foreach(var pair in plans.Comparisons)
            {
                var left=replay.Inspect(pair.First,default);
                var right=replay.Inspect(pair.Second,default);
                if (left.Played!=null && right.Played!=null)
                {
                    if (left.Viewpoint!=right.Viewpoint) distinct++;
                    matches++;
                }
                else Console.WriteLine($"Inconclusive · {pair.Title} · {left.Unverified ?? "OK"}/{right.Unverified ?? "OK"}");
            }
            Console.WriteLine($"Replayed {matches}/{plans.Comparisons.Count} editorial comparisons, {distinct} across viewpoints.");
            await CheckPageAsync(path,planPath,book,plans,
                attitudes.Where(a=>a.ParallelChapters.Length>0 && a.Reverse!=null)
                    .OrderByDescending(a=>a.ParallelChapters.Length).FirstOrDefault());
            return;
        }
        var sites=RelationshipOpportunity.Find(book,ids,fresh).ToArray();
        var candidates=sites.GroupBy(s=>s.Scene).ToDictionary(g=>g.Key,g=>g.Select(s=>s.Period));
        Console.WriteLine($"Authored candidates only · {sites.Length} co-present pairs in scenes with choices, "+
            $"{sites.DistinctBy(s=>s.Period).Count()} distinct periods toward {sites.DistinctBy(s=>s.Period.SubjectId).Count()} subjects. These are not verified responses.");
        var probe=new AgencyPlaytest(edition);
        int reached=0,acted=0;
        var periods=new HashSet<CastRelationship>();
        foreach (var scene in StudioSource.Sample(candidates.Keys.ToArray(),24))
        {
            var before=probe.HistoryVisits(scene,default).FirstOrDefault();
            if (before==null) continue;
            reached++;
            var menu=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,before));
            var eligible=menu.FirstOrDefault(a=>RouteReview.IsSceneChoice(a) &&
                scene.Actions.Any(original=>original.Id==a.Id) && StoryEngine.MatchAction(menu,a.Label)==a.Id);
            if (eligible==null) continue;
            var played=StoryEngine.Apply(book,before,eligible.Id);
            var restored=EditionPlaytest.Restore(played);
            Check.That(played.Turns[^1].Passage==restored.Turns[^1].Passage &&
                StoryEngine.Available(book,played).Select(a=>a.Id).SequenceEqual(
                    StoryEngine.Available(book,restored).Select(a=>a.Id)),"played candidate retains the same result and pool");
            periods.UnionWith(candidates[scene]);
            acted++;
        }
        Console.WriteLine($"Real openings · {reached}/{Math.Min(candidates.Count,24)} sampled scenes reached, "+
            $"{acted} decisions applied and reloaded across {periods.Count} periods. These verify choices, not motives.");
    }

    private static async Task CheckPageAsync(string path,string planPath,BookEdition book,ThemeRehearsal plans,
        CharacterAttitude? link)
    {
        var root=Directory.CreateTempSubdirectory("numa-proposal-display-");
        try
        {
            string[] names=["references.json","authoring/cast.json","authoring/cast-relationships.json",
                "authoring/cast-identity-review.json"];
            var files=names.ToDictionary(n=>n,n=>File.ReadAllBytes(Path.Combine(path,n)));
            await using var host=new StudioReviewHost(root,title:book.Id,plans:planPath,
                editorial:new BookReviewChecks.StoredEditorial(files));
            host.LoadTitle(CatalogStorageChecks.ReadPackages(path,new BookCatalog(path)));
            var url=$"/manuscripts/{book.Id}/review?tab=themes";
            if (plans.Proposals.FirstOrDefault() is {} plan)
            {
                var page=System.Net.WebUtility.HtmlDecode(await host.GetAsync(url+"&rehearse=1"));
                Check.That(page.Contains("Verified after reload.") && page.Contains(plan.Reaction) &&
                    page.Contains(plan.Reflection) && page.Contains(plan.Alternative) && page.Contains(plan.Label),
                    "published Studio review must show the matched proposal, counter-reading and verified consequence");
                var histories=await host.GetAsync(url+"&compareChapter="+plan.Chapter);
                Check.That(histories.Contains("Chapter coverage") && histories.Contains("comparisons from real openings"),
                    "Studio must compare actual histories for the chosen chapter");
            }
            if (plans.WardrobeNotes.Count>0)
            {
                var note=plans.WardrobeNotes[0];
                var filter=note.Unlinked ? "Unlinked material observation" : note.ByClass ? "Article class" : "Proposed wardrobe reference";
                var clothes=System.Net.WebUtility.HtmlDecode(await host.GetAsync(url+"&q="+Uri.EscapeDataString(filter)));
                Check.That(clothes.Contains("Wardrobe evidence") && clothes.Contains(note.Article.Evidence),
                    "the published review separates private article histories from worn objects");
                if (plans.WardrobeNotes.Where(n=>n.Echo!=null).OrderBy(n=>book.FindScene(n.SceneId)!.Chapter)
                    .FirstOrDefault() is { Echo:{} linkNote } echo)
                {
                    var comparison=System.Net.WebUtility.HtmlDecode(await host.GetAsync(url+"&q="+
                        Uri.EscapeDataString("Material comparison · "+linkNote.Relation)));
                    Check.That(comparison.Contains(linkNote.EarlierEvidence) && comparison.Contains(echo.Article.Evidence) &&
                        comparison.Contains(linkNote.Alternative),"the editor sees both quotations and another interpretation");
                }
            }
            await host.GetAsync(url+"&rehearse=0",400);
            await host.GetAsync(url+"&compareChapter=-1",400);
            if (link!=null)
            {
                var target=url+"&member="+Uri.EscapeDataString(link.From)+"&compareChapter="+link.ParallelChapters[0];
                var actors=System.Net.WebUtility.HtmlDecode(await host.GetAsync(target+"&counterpart="+Uri.EscapeDataString(link.ToId)));
                Check.That(actors.Contains("Two private accounts") && actors.Contains(link.Text) && actors.Contains(link.Reverse!),
                    "the selected characters keep their own accounts");
                await host.GetAsync(target+"&counterpart=unknown-test-counterpart",400);
            }
            if (plans.Chapters.FirstOrDefault(c=>c.Revisit!=null) is {} returnSite)
            {
                var page=System.Net.WebUtility.HtmlDecode(await host.GetAsync(url+"&compareChapter="+returnSite.Chapter));
                Check.That(page.Contains("Both paths replayed and reloaded.") && page.Contains(returnSite.Revisit!.Reflection),
                    "a private reflection is identified as a proposed change after matching both paths");
            }
            if (plans.Chapters.FirstOrDefault() is {} annotation)
            {
                var test=System.Net.WebUtility.HtmlDecode(await host.GetAsync(url+"&compareChapter="+annotation.Chapter));
                Check.That(test.Contains(annotation.Reading) && test.Contains(annotation.Alternative) &&
                    test.Contains(annotation.Question) && test.Contains(annotation.OutcomeCue) &&
                    test.Contains("Played and reloaded"),"a chapter reading must distinguish both interpretations and demonstrate the decision");
            }
            if (plans.Comparisons.FirstOrDefault() is {} contrast)
            {
                var view=System.Net.WebUtility.HtmlDecode(await host.GetAsync(url+"&contrast=1"));
                Check.That(view.Contains(contrast.Interpretation) && view.Contains(contrast.Alternative) &&
                    view.Contains(contrast.First.Quote) && view.Contains(contrast.Second.Quote),"compare two positions without merging knowledge");
                await host.GetAsync(url+"&contrast=-1",400);
            }
            Console.WriteLine("Passed the Studio rehearsal page, comparison, proposal filtering and invalid selection.");
        }
        finally {root.Delete(true);}
    }
}
