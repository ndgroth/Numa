using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    private sealed record Key(int Version,string Status,string[][] Cases);
    internal sealed record ThemeExample(string Area,string Label,string Subject,ImportedBook Source,StudioDraft Draft)
    {
        internal string? ExpectedCue { get; init; }
        internal string? Location { get; init; }
        internal LiterarySpecialists.ThemeTarget Target
        {
            get
            {
                StudioEvidence Quote(int i)
                {
                    var p=Source.Chapters[i].Paragraphs.Single();
                    return new(p.Id,p.Text);
                }
                return new(Area,1,2,new(Quote(0),Quote(1),null,null));
            }
        }
    }

    internal static async Task<ThemeExample[]> ThemeExamplesAsync()
    {
        var path=Program.Fixture("specialist-readers","theme-contrasts.json");
        var key=JsonSerializer.Deserialize<Key>(await File.ReadAllBytesAsync(path),StudioWorkspace.Json)!;
        Check.That(key.Version==1 && key.Status.StartsWith("Proposed",StringComparison.Ordinal) &&
            key.Cases.All(row=>row.Length==5) &&
            LiterarySpecialists.ThemeAreas.All(a=>key.Cases.Where(c=>c[0]==a.Id)
                .Select(c=>c[1]).Order().SequenceEqual(["counters","open","supports"])) &&
            key.Cases.Length==30,"each proposed theme question has a positive, negative and ambiguous case");
        return key.Cases.Select(row=>
        {
            var chapters=row.Skip(3).Select((text,i)=>new ImportedChapter(i+1,$"Part {i+1}",
                [new($"p{i}",i+1,i+1,text)])).ToArray();
            var source=new ImportedBook("contrast.md",ManuscriptCast.Hash(chapters),2,chapters,[]);
            var draft=new StudioDraft(new("","",[],[],[]),[],[]) {IncludesCompleteSource=true,
                Literary=new(1,source.Sha256,2,2,row[3].Length+row[4].Length,[]){EmptyWindows=2}};
            return new ThemeExample(row[0],row[1],row[2],source,draft);
        }).ToArray();
    }

    internal static string ThemeResult(SpecialistStudy study,string subject)
    {
        if (study.Findings.SingleOrDefault() is not {Assessment:{} assessment} finding) return "missing";
        if (finding.Decision=="withheld") return "withheld";
        if (!assessment.Agrees) return "disputed";
        if (assessment.Proposal.Position=="open") return "open";
        if (assessment.Proposal.Subject!=subject) return "misattributed";
        return assessment.Proposal.Position;
    }

    internal static async Task ThemeEvidenceAsync(string model,string reviewer,string[] areas,ThemeExample[]? blind=null)
    {
        var all=blind ?? await ThemeExamplesAsync();
        var selection=LiterarySpecialists.ThemeSelection(areas);
        var cases=all.Where(r=>selection.Length==0 || selection.Contains(r.Area)).ToArray();
        using var http=LiteraryAudit.LocalClient();
        var author=await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var critic=await OllamaStoryEmbeddings.InstalledAsync(http,reviewer);
        if (author.Digest==critic.Digest) throw new InvalidDataException("Use two distinct installed models.");
        var writer=new TrialProvider(new LiteraryAudit.LocalAnalysis(http,author.Name,quiet:true,editorial:true,context:4096));
        var reader=new TrialProvider(new LiteraryAudit.LocalAnalysis(http,critic.Name,quiet:true,editorial:true,context:4096));
        var cache=Directory.CreateTempSubdirectory("numa-contrast-review-");
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(9));
        try
        {
            Console.WriteLine($"Proposed synthetic reference, no author approval · {author.Name} / {critic.Name} · {cases.Length} pairs");
            var timer=System.Diagnostics.Stopwatch.StartNew();
            async Task<SpecialistStudy> Read(ThemeExample item,EditorialModels models)
            {
                var result=blind==null ? await LiterarySpecialists.PrepareThemesAsync(item.Draft,item.Source,models,cache.FullName,
                    null,timeout.Token,[item.Area]) : await LiterarySpecialists.ReviewTargetsAsync(item.Draft,item.Source,models,
                    cache.FullName,null,timeout.Token,[item.Area],[item.Target]);
                return result.ThemeStudy ?? throw new InvalidDataException("Missing study.");
            }
            // Keep one local model resident at a time. Only passages and the discipline
            // enter the import. The expected position and subject stay in this evaluator.
            foreach (var item in cases)
                await Read(item,new(writer,StudioModelCalls.CacheOnly));
            Console.WriteLine($"Proposals complete · {writer.Calls} calls in {timer.Elapsed.TotalSeconds:F1}s");
            var scores=new List<(string Expected,string Actual,bool Located)>();
            foreach (var item in cases)
            {
                var study=await Read(item,new(StudioModelCalls.CacheOnly,reader));
                var actual=ThemeResult(study,item.Subject);
                var finding=study.Findings.SingleOrDefault();
                var votes=finding?.Assessment;
                // Every triplet has the same opening. Credit evidence localisation
                // separately when both selected cues occur only in the changed passage.
                bool Local(ThemeEvidence e)=>item.ExpectedCue!=null ? e.Cue.Contains(item.ExpectedCue,StringComparison.Ordinal) :
                    e.Cue.Length>0 && finding!.Later.Quote.Contains(e.Cue,StringComparison.Ordinal) &&
                    !finding.Earlier.Quote.Contains(e.Cue,StringComparison.Ordinal);
                scores.Add((item.Label,actual,votes!=null && Local(votes.Proposal) && Local(votes.Review)));
                Console.WriteLine($"{item.Location} {item.Area} · expected {item.Label} · {actual} · " +
                    (votes==null ? study.Assignments?.SingleOrDefault()?.Outcome ?? "unselected" :
                        $"{votes.Proposal.Position}/{votes.Review.Position}"));
            }
            foreach (var group in scores.GroupBy(s=>s.Expected))
                Console.WriteLine($"Expected {group.Key} · {group.Count(s=>s.Expected==s.Actual)}/{group.Count()} exact · " +
                    string.Join(", ",group.GroupBy(s=>s.Actual).Select(g=>$"{g.Key} {g.Count()}")));
            var clear=scores.Where(s=>s.Expected!="open").ToArray();
            var calls=scores.Count(s=>s.Actual is "supports" or "counters" or "misattributed");
            Console.WriteLine($"Reviewed {scores.Count(s=>s.Actual!="missing")}/{scores.Count} · "+
                (blind==null ? "Both cues localised to the changed passage " : "Both cues contain the marked evidence ")+
                $"{scores.Count(s=>s.Located)}/{scores.Count} · " +
                $"correct with both cues localised {scores.Count(s=>s.Located && s.Expected==s.Actual)}/{scores.Count}");
            Console.WriteLine($"Clear cases {clear.Count(s=>s.Expected==s.Actual)}/{clear.Length} · " +
                $"correct decisive calls {clear.Count(s=>s.Expected==s.Actual)}/{calls} · " +
                $"unsupported positive calls {scores.Count(s=>s.Expected!="supports" && s.Actual=="supports")} · "+
                $"independent reviews {reader.Calls} · {timer.Elapsed.TotalSeconds:F1}s");
        }
        finally {cache.Delete(true);}
    }
}
