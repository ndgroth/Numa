using System.Net;
using System.Text.Json;
using Numa.BookStudio;

namespace Numa.Checks;

internal static class InfluenceDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-influence-display-");
        try
        {
            await using var host = new StudioReviewHost(root);
            var project = new StudioProject(Guid.NewGuid(),"The harbour","Writer","harbour","1.0","1912","Ara",
                "harbour.md",4,4,9,DateTimeOffset.UtcNow,Draft:"v1");
            var workspace = host.Workspace;
            var folder = Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            const string actor = "private-actor", recipient = "private-recipient", beneficiary = "private-beneficiary";
            const string intention = "the mooring was <safe>";
            var paragraphs = new List<SourceParagraph>();
            InfluenceCitation Quote(int chapter,string id,string quote,string cue)
            {
                paragraphs.Add(new(id,chapter,chapter,quote));
                return new(chapter,new(id,quote),cue);
            }
            var attempt = Quote(1,"line1","Ara wanted Vale to believe the mooring was <safe>.","wanted Vale to believe");
            var early = Quote(2,"line2","Vale believed the lie and trusted Ara more.","believed the lie");
            var gain = Quote(2,"line3","Kemi gained the last berth.","gained the last berth");
            var late = Quote(3,"line4","Vale rejected the story and lost faith in Ara.","rejected the story");
            var suspicion = Quote(3,"line5","Ara suspected Vale knew the truth.","suspected Vale knew");
            var answer = Quote(4,"line6","Ara admitted the truth about the damaged rope.","admitted the truth");
            var primary = new InfluenceEpisode(actor,recipient,"mooring",intention,attempt,[
                new("response",recipient,"accepted",early),
                new("trust",recipient,"rose",early with { Cue="trusted Ara more" }),
                new("benefit",beneficiary,"gained",gain),
                new("response",recipient,"rejected",late),
                new("trust",recipient,"fell",late with { Cue="lost faith in Ara" }),
                new("awareness",actor,"suspects",suspicion),
                new("adaptation",actor,"admits",answer)
            ]);
            var heard = new InfluenceEpisode(recipient,actor,"sounding","the sounding was over",
                Quote(1,"heard1","Vale wanted Ara to think the sounding was over.","wanted Ara to think"),
                [new("response",actor,"heard",Quote(2,"heard2","Ara heard Vale’s message.","heard Vale’s message"))]);
            var unknown = new InfluenceEpisode(actor,beneficiary,"launch","the launch was delayed",
                Quote(1,"lost","Ara tried to convince Kemi the launch was delayed.","tried to convince"),[]);
            var review = new InfluenceStudy(1,4,1,[primary,heard,unknown]);
            var indirect = new InfluenceEpisode(actor,recipient,"warehouse","the warehouse was secure",
                Quote(1,"key1","Ara falsely assured Vale the warehouse was secure.","falsely assured"),[
                new("trust",recipient,"rose",Quote(2,"key2","For the first time, Vale left the keys with Ara.",
                    "left the keys with Ara")) { Witness="conduct" },
                new("benefit",beneficiary,"gained",Quote(3,"key3","Kemi gained the contract because Vale stopped guarding the warehouse.",
                    "gained the contract")) { Witness="narrated" },
                new("trust",recipient,"fell",Quote(4,"key4","After the break-in, Vale took the keys back from Ara.",
                    "took the keys back")) { Witness="conduct" }
            ]);
            var source = new ImportedBook(project.Pdf,"source",4,Enumerable.Range(1,4).Select(n =>
                new ImportedChapter(n,$"Visit {n}",paragraphs.Where(p => p.Page == n).ToArray())).ToArray(),[]);
            var reading = new LiteraryReading(1,source.Sha256,4,4,paragraphs.Sum(p => (long)p.Text.Length),[]);
            var draft = new StudioDraft(new("1912","Harbour",[],[],[]),[
                new(actor,"Ara",[],"","","",[]),new(recipient,"Vale",[],"","","",[]),
                new(beneficiary,"Kemi",[],"","","",[])
            ],[]) { Literary=reading };
            static Task Save<T>(string file,T value) =>
                File.WriteAllBytesAsync(file,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            await Save(Path.Combine(folder,"project.json"),project);
            await Save(Path.Combine(folder,"source.json"),source);
            await Save(workspace.DraftPath(project),draft);
            var url = $"/manuscripts/{project.Id}/review?tab=analysis";
            Check.That(!(await host.GetAsync(url)).Contains("Social influence"),
                "an earlier study has no invented social conclusions");
            await Save(workspace.DraftPath(project),draft with { Literary=reading with { Influence=review } });
            var all = WebUtility.HtmlDecode(await host.GetAsync(url));
            Check.That(all.Contains("Social influence") && all.Contains("3 of 4") &&
                all.Contains("Ara heard the claim. Whether Ara believed it is unknown.") &&
                all.Contains("Kemi’s response is unknown.") && all.Contains("Who benefited") &&
                !all.Contains("private-"),"Studio preserves hearing, missing evidence and direction without exposing cast IDs");

            foreach (int chapter in new[] { 1,4 })
            {
                var html = await host.GetAsync($"{url}&chapter={chapter}&q=mooring");
                var text = WebUtility.HtmlDecode(html);
                Check.That(text.Contains("Ara → Vale · mooring") && text.Contains("Intended belief") &&
                    text.Contains(intention) && !html.Contains("<safe>") &&
                    text.Contains("Vale rejected the claim.") && text.Contains("Vale trusted Ara more") &&
                    text.Contains("Vale trusted Ara less") && text.Contains("Kemi benefited") &&
                    text.Contains("Ara suspected Vale had learned the truth") && text.Contains("Ara admitted the truth") &&
                    text.IndexOf("Vale accepted the claim",StringComparison.Ordinal) <
                        text.IndexOf("Vale trusted Ara less",StringComparison.Ordinal) &&
                    !text.Contains("sounding was over") && !text.Contains("launch was delayed"),
                    "an influence episode is searchable at either endpoint, including trust, beneficiary and reaction");
                Check.That(Enumerable.Range(1,6).All(i => text.Split($"#line{i}\"").Length == 2) &&
                    text.Contains("Attempt · Section 1 · line1") && text.Contains("Follow-up · Section 4 · line6"),
                    "each distinct cited passage has one source link even when it supports multiple steps");
            }
            var metric = IntelligenceReport.InfluenceCoverage(review);
            var summary = JsonSerializer.Serialize(metric);
            Check.That(metric is { Passed:3,Total:4 } &&
                metric.Evidence.Contains("0 accepted, 0 doubted, 1 rejected, 1 heard only, 1 unknown") &&
                metric.Evidence.Contains("Trust rose · 1. Trust fell · 1.") &&
                metric.Evidence.Contains("Gains · 1. Signs of discovery · 1. Reactions to discovery · 1.") &&
                new[] { "Ara","Vale","Kemi","mooring","safe","berth","private-","line1" }.All(s => !summary.Contains(s)),
                "aggregate review completion counts final outcomes once without exposing the private evidence");

            var extended = new InfluenceStudy(2,2,0,[primary,indirect]);
            await Save(workspace.DraftPath(project),draft with { Literary=reading with { Influence=extended } });
            var interpretation = WebUtility.HtmlDecode(await host.GetAsync($"{url}&chapter=3&q=warehouse"));
            Check.That(interpretation.Contains("Section 2 · Trust · Private interpretation") &&
                interpretation.Contains("Vale’s actions suggest greater trust in Ara") &&
                interpretation.Contains("Section 4 · Trust · Private interpretation") &&
                interpretation.Contains("Vale’s actions suggest less trust in Ara") &&
                !interpretation.Contains("Vale trusted Ara") &&
                interpretation.Contains("Section 3 · Narrated benefit") &&
                interpretation.Contains("The narrator describes Kemi’s gain") &&
                interpretation.Contains("That alone cannot establish what Kemi knew") &&
                interpretation.Contains("Vale’s response is unknown.") &&
                Enumerable.Range(1,4).All(i => interpretation.Split($"#key{i}\"").Length == 2),
                "private conduct interpretations and narrated benefits retain their source links without implying belief or knowledge");
            var aggregate = IntelligenceReport.InfluenceCoverage(extended);
            var totals = JsonSerializer.Serialize(aggregate);
            Check.That(aggregate is { Passed:2,Total:2 } &&
                aggregate.Evidence.Contains("Trust rose · 1. Trust fell · 1.") &&
                aggregate.Evidence.Contains("Actions suggesting more trust · 1. Actions suggesting less trust · 1.") &&
                aggregate.Evidence.Contains("Gains · 2.") && aggregate.Evidence.Contains("Gains from narration alone · 1.") &&
                new[] { "Ara","Vale","Kemi","warehouse","contract","private-","key2" }.All(s => !totals.Contains(s)),
                "trust inferred from conduct is counted separately and each narrated benefit contributes to the total once");
            Console.WriteLine("Passed directed social influence, trust changes, hearing, unknowns, source links and report privacy.");
        }
        finally { root.Delete(true); }
    }
}
