using System.Net;
using System.Text.Json;
using Numa.BookStudio;

namespace Numa.Checks;

internal static class OutlookDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-outlook-display-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var workspace = host.Workspace;
            var project = new StudioProject(Guid.NewGuid(),"The survey","Writer","survey","1.0","1920","Ida",
                "survey.md",4,4,13,DateTimeOffset.UtcNow,Draft:"v1");
            var folder = Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            const string actor = "private-surveyor", other = "private-guide";
            var paragraphs = new List<SourceParagraph>();
            OutlookPoint Point(int chapter,string line,string cue,int delta)
            {
                string id = $"ref{paragraphs.Count+1}";
                paragraphs.Add(new(id,chapter,chapter,line));
                return new(chapter,new(id,line),cue,delta);
            }
            var study = new OutlookStudy(1,8,1,[
                new(actor,null,"ridge map","confidence",[
                    Point(1,"Ida felt surer reading the ridge map.","felt surer",1),
                    Point(2,"A missing <mark> shook Ida’s confidence in the ridge map.","shook Ida’s confidence",-1),
                    Point(4,"Ida regained confidence in the ridge map.","regained confidence",1)]),
                new(actor,other,"field notes","boundary",[
                    Point(1,"Ida grew firmer about keeping her field notes from Yan.","grew firmer",1),
                    Point(3,"Ida relaxed her rule on sharing field notes with Yan.","relaxed her rule",-1)]),
                new(other,actor,"expedition","loyalty",[
                    Point(1,"Yan became more committed to Ida’s expedition.","more committed",1),
                    Point(3,"Yan grew more loyal to Ida’s expedition.","more loyal",1)]),
                new(actor,null,"tunnel","fear",[
                    Point(2,"Ida grew afraid of the tunnel.","grew afraid",1),
                    Point(3,"Ida feared the tunnel even more.","feared the tunnel even more",1)]),
                new(actor,null,"climb","risk",[
                    Point(1,"Ida grew less willing to risk the climb.","less willing",-1),
                    Point(3,"Ida became more cautious about the climb.","more cautious",-1)]),
                new(other,null,"departure","assertiveness",[
                    Point(2,"Yan grew bolder about setting the departure time.","grew bolder",1),
                    Point(3,"Yan spoke more firmly about departure.","more firmly",1)])
            ]);
            var source = new ImportedBook(project.Pdf,"source",4,Enumerable.Range(1,4).Select(n =>
                new ImportedChapter(n,$"Day {n}",paragraphs.Where(p => p.Page == n).ToArray())).ToArray(),[]);
            var reading = new LiteraryReading(1,source.Sha256,4,4,paragraphs.Sum(p => (long)p.Text.Length),[]);
            var draft = new StudioDraft(new("1920","Mountain",[],[],[]),[
                new(actor,"Ida",[],"","","",[]),new(other,"Yan",[],"","","",[])
            ],[]) { Literary=reading };
            static Task Save<T>(string path,T value) =>
                File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            await Save(Path.Combine(folder,"project.json"),project);
            await Save(Path.Combine(folder,"source.json"),source);
            await Save(workspace.DraftPath(project),draft);
            var url = $"/manuscripts/{project.Id}/review?tab=analysis";
            Check.That(!(await host.GetAsync(url)).Contains("Character outlook"),"earlier drafts show no inferred outlook");
            await Save(workspace.DraftPath(project),draft with { Literary=reading with { Outlook=study } });
            var all = WebUtility.HtmlDecode(await host.GetAsync(url));
            Check.That(all.Contains("Character outlook") && all.Contains("7 of 8") &&
                all.Contains("Ida → Yan · field notes") && all.Contains("Yan → Ida · expedition") &&
                all.Contains("A change in a boundary never establishes consent.") && all.Contains("Loyalty strengthened") &&
                all.Contains("Fear grew") && all.Contains("Less willing to take risks") && all.Contains("More assertive") &&
                !all.Contains("private-"),"Studio preserves the actor and counterpart and avoids unsupported conclusions");

            foreach (int chapter in new[] { 1,2,4 })
            {
                var html = await host.GetAsync($"{url}&chapter={chapter}&q=confidence");
                var text = WebUtility.HtmlDecode(html);
                int early = text.IndexOf("Section 1 · More confident",StringComparison.Ordinal);
                int setback = text.IndexOf("Section 2 · Less confident",StringComparison.Ordinal);
                int recovery = text.LastIndexOf("Section 4 · More confident",StringComparison.Ordinal);
                Check.That(early >= 0 && setback > early && recovery > setback &&
                    text.Contains("Ida · ridge map") && text.Contains("Private interpretation · Section 4 · More confident.") &&
                    text.Contains("Some earlier evidence points the other way.") &&
                    text.Contains("only if the character witnesses its matching passage") &&
                    text.Contains("A missing <mark>") && !html.Contains("<mark>") && !text.Contains("Ida → Yan · field notes"),
                    "the whole private arc remains searchable and ordered at every cited section");
                Check.That(Enumerable.Range(1,3).All(i => text.Split($"#ref{i}\"").Length == 2) &&
                    text.Contains("Evidence · Section 1 · ref1") && text.Contains("Counterevidence · Section 2 · ref2") &&
                    text.Contains("Counterevidence · Section 4 · ref3"),"both reversals retain their individual source links");
            }
            Check.That(!(await host.GetAsync($"{url}&chapter=3&q=confidence")).Contains("ridge map"),
                "the arc is absent from an unrelated section");
            var coverage = IntelligenceReport.OutlookCoverage(study);
            var summary = JsonSerializer.Serialize(coverage);
            Check.That(coverage is { Passed:7, Total:8, Sample:true } &&
                coverage.Evidence.Contains("Character arcs · 6. Cited changes · 13.") &&
                coverage.Evidence.Contains("Arcs with evidence in both directions · 2.") &&
                new[] { "Ida","Yan","private-","ridge map","field notes","ref1","felt surer" }.All(s => !summary.Contains(s)),
                "aggregate outlook coverage counts each mixed arc once and keeps private details out");
            Console.WriteLine("Passed Studio outlook direction, counterevidence, source links, filtering and aggregate privacy.");
        }
        finally {root.Delete(true);}
    }
}
