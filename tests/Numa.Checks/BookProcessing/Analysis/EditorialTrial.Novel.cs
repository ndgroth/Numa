using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    internal static async Task ThemesAsync(string file,string model,string reviewer,string[] areas,string? reference=null)
    {
        var source=await ManuscriptImporter.ImportAsync(Path.GetFullPath(file),default,false);
        using var http=LiteraryAudit.LocalClient();
        var author=await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var critic=await OllamaStoryEmbeddings.InstalledAsync(http,reviewer);
        if (author.Digest==critic.Digest) throw new InvalidDataException("Choose two distinct local models.");
        var writer=new TrialProvider(new LiteraryAudit.LocalAnalysis(http,author.Name,quiet:true,editorial:true,context:4096));
        var reader=new TrialProvider(new LiteraryAudit.LocalAnalysis(http,critic.Name,quiet:true,editorial:true,context:4096));
        var windows=StudioSource.Windows(source).Count();
        var draft=new StudioDraft(new("","",[],[],[]),[],[]) {IncludesCompleteSource=true,
            Literary=new(1,source.Sha256,windows,windows,source.Chapters.SelectMany(c=>c.Paragraphs)
                .Sum(p=>(long)p.Text.Length),[]){EmptyWindows=windows}};
        var cache=Directory.CreateTempSubdirectory("numa-specialist-check-");
        try
        {
            var timer=System.Diagnostics.Stopwatch.StartNew();
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(8));
            // Both readers see the exact same nominations. Rank once to avoid
            // a second embedding pass and unnecessary local model swaps.
            var selection=LiterarySpecialists.ThemeSelection(areas);
            List<LiterarySpecialists.ThemeTarget>? extra=reference==null ? null : [];
            var targets=LiterarySpecialists.ThemeTargets(source,draft.Literary.Observations,selection,timeout.Token,extra);
            if (reference!=null)
            {
                var calibration=await LiterarySpecialists.ReadReferenceAsync(Path.GetFullPath(reference),null,timeout.Token)
                    ?? throw new InvalidDataException("Check the theme reference.");
                targets=await LiterarySpecialists.SemanticTargetsAsync(calibration,targets,extra!,selection,null,timeout.Token);
                Console.WriteLine($"Semantic search · {extra!.Count} candidates, {targets.Count(t=>t.Pair.SemanticMatch)} of {targets.Count} selected · {timer.Elapsed.TotalSeconds:F1}s.");
            }
            await LiterarySpecialists.ReviewTargetsAsync(draft,source,new EditorialModels(writer,StudioModelCalls.CacheOnly),
                cache.FullName,null,timeout.Token,selection,targets);
            var result=await LiterarySpecialists.ReviewTargetsAsync(draft,source,new EditorialModels(StudioModelCalls.CacheOnly,reader),
                cache.FullName,null,timeout.Token,selection,targets);
            if (result.ThemeStudy is not {} study || !LiterarySpecialists.ThemesValid(result,source))
                throw new InvalidDataException("Unverified specialist study.");
            Console.WriteLine($"{source.FileName} · {source.Chapters.Count} sections · {writer.Calls} proposals and retries · "+
                $"{reader.Calls} reviews and retries · {timer.Elapsed.TotalSeconds:F1}s · {study.Findings.Count} reviewed findings");
            foreach (var a in study.Assignments ?? [])
            {
                var finding=study.Findings.FirstOrDefault(f=>f.Area==a.Area && f.Chapter==a.Chapter && f.EarlierChapter==a.EarlierChapter);
                Console.WriteLine($"{a.Area} · {a.EarlierChapter}–{a.Chapter} · {a.Outcome} · {finding?.Decision}"+
                    (finding?.Assessment is {} votes ? $" · {votes.Proposal.Position}/{votes.Review.Position}" : ""));
            }
        }
        finally { cache.Delete(true); }
    }

    // A whole-source scan and a bounded review are separate measurements.
    // No manual cast, earlier literary findings or prepared role actions.
    internal static async Task NovelAsync(string file,string output,string model,string reviewer,string? adjudicator=null)
    {
        var source=await ManuscriptImporter.ImportAsync(Path.GetFullPath(file),default,false);
        using var http=LiteraryAudit.LocalClient();
        var author=await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var critic=await OllamaStoryEmbeddings.InstalledAsync(http,reviewer);
        if (author.Digest==critic.Digest) throw new InvalidDataException("Choose two distinct local models.");
        var provider=new EditorialModels(new TrialProvider(new LiteraryAudit.LocalAnalysis(http,author.Name,editorial:true)),
            new TrialProvider(new LiteraryAudit.LocalAnalysis(http,critic.Name,editorial:true)));
        if (adjudicator!=null)
        {
            var referee=await OllamaStoryEmbeddings.InstalledAsync(http,adjudicator);
            if (referee.Digest==author.Digest || referee.Digest==critic.Digest)
                throw new InvalidDataException("A blind comparison requires a third independent local model.");
            // Exercise the same supplementary request cap. All three models
            // run locally. These are simulated reservations, never a charge.
            provider=new EditorialModels(provider,provider.Reviewer)
            {
                Specialist=new(new TrialProvider(new LiteraryAudit.LocalAnalysis(http,referee.Name,editorial:true)),
                    referee.Digest,0.02m,0.01m)
            };
        }
        var key=ManuscriptCast.Hash(new {author=author.Digest,critic=critic.Digest,protocol=3});
        await NovelPassAsync(source,provider,output,author.Name,critic.Name,key,adjudicator);
    }

    private static async Task NovelPassAsync(ImportedBook source,IStoryProvider provider,string output,
        string author,string critic,string key,string? adjudicator)
    {
        var directory=Directory.CreateDirectory(Path.Combine(output,source.Sha256,key)).FullName;
        var windows=StudioSource.Windows(source).Count();
        var literary=new LiteraryReading(1,source.Sha256,windows,windows,
            source.Chapters.SelectMany(c=>c.Paragraphs).Sum(p=>(long)p.Text.Length),[]){EmptyWindows=windows};
        var draft=FullBookCompiler.CreateDraft(source,new("Novel trial","Independent manuscript","",[])) with { Literary=literary };
        var scan=LiteraryDirection.Scan(draft,source);
        var network=CastNetwork.Build(draft,source);
        Console.WriteLine($"{source.FileName} · {source.Chapters.Count} chapters · {network.Paragraphs} paragraphs · {network.Roles} names · {scan.RecurringRoles} recurring routes · {scan.Targets.Count} comparisons.");
        var whole=await WholeBookAnalysis.AssessAsync(source,literary,provider,directory,null,default);
        if (whole.WholeBook is {} report && !WholeBookAnalysis.Valid(report,source))
            throw new InvalidDataException("A whole-book finding could not be verified.");
        Console.WriteLine($"Whole-book sample · {whole.WholeBook?.RepresentedChapters} chapters · "+
            $"{whole.WholeBook?.Proposals} proposals · {whole.WholeBook?.Findings.Count} reviewed.");
        var reviewed=await LiteraryDirection.PrepareAsync(draft with {Literary=whole},source,provider,directory,null,default);
        var direction=reviewed.Direction;
        if (!LiteraryDirection.Valid(reviewed,source)) throw new InvalidDataException("Unverified reading.");
        if (adjudicator!=null)
        {
            var roles=draft.Scenes.Select(s=>s.Viewpoint).Distinct().ToArray();
            var examined=await LiterarySpecialists.PrepareAsync(reviewed,source,roles,provider,directory,null,default);
            if (!LiterarySpecialists.Valid(examined,source)) throw new InvalidDataException("Unverified specialist study.");
            var findings=examined.Specialists;
            var comparison=new {version=1,source.Sha256,author,critic,adjudicator,scan.Chapters,network.Paragraphs,
                whole.WholeBook,direction,specialists=findings};
            await File.WriteAllBytesAsync(Path.Combine(directory,"specialists.json"),
                JsonSerializer.SerializeToUtf8Bytes(comparison,JsonSerializerOptions.Web));
            Console.WriteLine($"{findings?.Readings??0} specialist readings · {findings?.Findings.Count??0} checked · "+
                $"{findings?.Recoveries??0} recovered · {findings?.Disputes??0} disputed.");
            return;
        }
        var outcome=new {version=1,source.Sha256,author,critic,scan.Chapters,network.Paragraphs,network.Roles,
            scan.RecurringRoles,network.PairCount,network.GroupCount,network.SkippedCrowds,
            examined=scan.Targets.SelectMany(t=>new[]{t.EarlierChapter,t.Chapter}).Distinct().Order(),whole.WholeBook,direction};
        await File.WriteAllBytesAsync(Path.Combine(directory,"review.json"),
            JsonSerializer.SerializeToUtf8Bytes(outcome,JsonSerializerOptions.Web));
        Console.WriteLine($"{direction?.Proposed??0} proposals · {direction?.Reviewed??0} reviewed · "+
            $"{direction?.Findings.Count(f=>f.Decision=="supported")??0} supported · {direction?.Findings.Count(f=>f.Decision=="ambiguous")??0} ambiguous.");
    }
}
