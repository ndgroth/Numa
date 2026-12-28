using System.Diagnostics;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// The generation command accepts a manuscript, an external results directory
// and optionally two installed local models. It has no answer-file argument.
internal static partial class LiteratureSurvey
{
    private sealed record Survey(int Version,string Sha256,int Chapters,int Paragraphs,int Windows,int Selected,
        string[] Names,int RecurrentRoutes,int CoMentions,int CharacterScenes,int AuthoredPairs,string? Models,
        int Requests,int Reused,long Milliseconds,decimal PaidUsd,ConnectionStudy? Connections,
        EditionBenchmark? Before,EditionBenchmark? After,int Inspections,string? Failure,string Fingerprint)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Retrieval[]? Queries {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Intervention[]? Plays {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Address[]? Exchanges {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int Comparisons {get;init;}
    }

    internal sealed record Address(string From,string To,StudioEvidence Evidence);
    internal sealed record Retrieval(StudioEvidence Anchor,IReadOnlyList<StudioEvidence> Results);
    internal sealed record Intervention(StudioEvidence Origin,StudioEvidence? Later,string Outcome);

    private static Retrieval[] Retrieve(ImportedBook source,StudioDraft draft)
    {
        var index=new ManuscriptIndex(source,draft.Literary!,default,draft.Cast);
        var passages=source.Chapters.SelectMany(c=>c.Paragraphs).ToArray();
        return StudioSource.Sample(passages,256).Select(p=>new StudioEvidence(p.Id,ManuscriptIndex.Excerpt(p.Text)))
            .Select(e=>new Retrieval(e,index.Related(e))).ToArray();
    }

    private static Intervention[] Probe(StoryPackage edition,StudioDraft draft)
    {
        var probe=new AgencyPlaytest(edition);
        var sites=draft.Scenes.Where(s=>s.Viewpoint!=FullBookCompiler.BaselineId).GroupBy(s=>s.Viewpoint)
            .SelectMany(g=>g.OrderBy(s=>s.Order).Select((s,i)=>(Id:EditionCompiler.RouteSceneId(g.Key,i),Source:s)))
            .ToDictionary(s=>s.Id,s=>s.Source);
        var results=new List<Intervention>();
        foreach (var scene in StudioSource.Sample(edition.Book.Scenes.Where(s=>sites.ContainsKey(s.Id) &&
            !s.Ending && s.Actions.Any(RouteReview.IsSceneChoice)).ToArray(),24))
        {
            var source=sites[scene.Id];
            var linked=source.Choices.Where(c=>c.CallbackTarget!=null).Select(c=>c.Label).ToHashSet();
            var alternatives=scene.Actions.Where(a=>RouteReview.IsSceneChoice(a) && !a.IsIncidental)
                .OrderByDescending(a=>linked.Contains(a.Label)).Take(2).ToArray();
            if (alternatives.Length==0 || sites[scene.Id].Evidence.FirstOrDefault() is not {} anchor) continue;
            var skip=scene.Actions.FirstOrDefault(ReadingControls.Continue) ?? alternatives.ElementAtOrDefault(1);
            if (skip==null || skip.Id==alternatives[0].Id) continue;
            var result=probe.Probe(scene.Id,alternatives[0].Id,skip.Id,default);
            var target=result.LaterSceneId is {} id ? sites.GetValueOrDefault(id)?.Evidence.FirstOrDefault() : null;
            results.Add(new(anchor,target,result.Status));
        }
        return results.ToArray();
    }

    private static LiteraryReading Empty(ImportedBook source)
    {
        int windows=StudioSource.Windows(source).Count();
        return new(1,source.Sha256,windows,windows,source.Chapters.SelectMany(c=>c.Paragraphs).Sum(p=>(long)p.Text.Length),[])
            {EmptyWindows=windows};
    }

    private static StudioDraft Draft(ImportedBook source) =>
        FullBookCompiler.CreateDraft(source,new("Independent survey","Independent manuscript","",[])) with {Literary=Empty(source)};

    internal static async Task GenerateAsync(string path,string output,string[] models)
    {
        var clock=Stopwatch.StartNew();
        var source=await ManuscriptImporter.ImportAsync(Path.GetFullPath(path),default,false);
        var directory=Directory.CreateDirectory(Path.Combine(Path.GetFullPath(output),source.Sha256)).FullName;
        var draft=Draft(source);
        var scan=LiteraryDirection.Scan(draft,source);
        var network=CastNetwork.Build(draft,source);
        var names=draft.Cast.Where(c=>c.Id!=FullBookCompiler.BaselineId).Select(c=>c.Name).ToArray();
        var selected=WholeBookAnalysis.SelectedChapters(source,draft.Literary!,"comprehensive",default);
        Console.WriteLine($"{source.FileName} · {source.Chapters.Count} sections · {network.Paragraphs} paragraphs · {names.Length} names · {scan.RecurringRoles} recurring routes.");
        using var meter=new ImportMeasurement();
        var queries=Retrieve(source,draft);
        var attribution=new ParticipationImport(draft,source);
        var people=ManuscriptCast.UniqueNames(draft.Cast);
        var rolesById=draft.Cast.ToDictionary(c=>c.Id,c=>c.Name);
        var exchanges=draft.Scenes.Select(s=>ExchangeReview.Read(s,people,attribution)).OfType<ExchangeReview.Account>()
            .DistinctBy(c=>c.Evidence).Take(256).Select(c=>new Address(rolesById[c.Actor],rolesById[c.Listener],c.Evidence)).ToArray();
        Intervention[]? plays=null;
        string? identity=null;
        if (models.Length>0)
        {
            using var http=LiteraryAudit.LocalClient();
            var writer=await OllamaStoryEmbeddings.InstalledAsync(http,models[1]);
            var critic=await OllamaStoryEmbeddings.InstalledAsync(http,models[2]);
            if (writer.Digest==critic.Digest) throw new InvalidDataException("Independent models must have different digests.");
            identity=$"{writer.Name} {writer.Digest} / {critic.Name} {critic.Digest}";
            var provider=new EditorialModels(new LiteraryAudit.LocalAnalysis(http,writer.Name,editorial:true),
                new LiteraryAudit.LocalAnalysis(http,critic.Name,editorial:true));
            var study=await NarrativeConnections.ReadAsync(source,draft.Literary!,draft.Cast,provider,
                Path.Combine(directory,ManuscriptCast.Hash(identity)),"standard",null,default);
            if (study!=null && !NarrativeConnections.Valid(study,source))
                throw new InvalidDataException("The private connection study does not match the source.");
            draft=draft with {Literary=draft.Literary! with {Connections=study}};
        }

        EditionBenchmark? before=null,after=null;
        string? failure=null;
        int inspected=0,comparisons=0;
        var roles=draft.Scenes.Select(s=>s.Viewpoint).Distinct().ToArray();
        var faults=EditionCompiler.Check(draft,source,roles);
        if (faults.Count>0) failure=$"{faults.Count} compiler validation issues. First issue: {faults[0]}";
        else
        {
            try
            {
                var improved=await BenchmarkReview.PrepareAsync(draft,source,roles,null,StudioModelCalls.CacheOnly,directory,null,default);
                before=improved.BenchmarkReview?.Before;
                inspected=improved.BenchmarkReview?.WorldAdditions??0;
                comparisons=improved.BenchmarkReview?.ExchangeAdditions??0;
                var package=EditionCompiler.Rehearse(improved,source,roles);
                after=await EditionBenchmark.MeasureAsync(package);
                if (!after.Matches(package)) throw new InvalidDataException("Final playtest or digest mismatch.");
                plays=Probe(package,improved);
            }
            catch (Exception ex) when (ex is BookValidationException or InvalidDataException or InvalidOperationException)
            { failure=ex.Message; }
        }
        var effort=ImportMeasurement.Snapshot()!;
        var scenes=draft.Scenes.Where(s=>s.Viewpoint!=FullBookCompiler.BaselineId).ToArray();
        var report=new Survey(3,source.Sha256,source.Chapters.Count,network.Paragraphs,draft.Literary!.Windows,selected,
            names,scan.RecurringRoles,network.PairCount,scenes.Length,scenes.Count(s=>s.Choices.Count>=2),
            identity,effort.ModelAttempts,effort.Reused,clock.ElapsedMilliseconds,0,draft.Literary.Connections,
            before,after,inspected,failure,"") {Queries=queries,Plays=plays,Exchanges=exchanges,Comparisons=comparisons};
        report=report with {Fingerprint=ManuscriptCast.Hash(report)};
        string result=Path.Combine(directory,identity==null ? "offline-v3.json" : "local-v3-"+ManuscriptCast.Hash(identity)+".json");
        await File.WriteAllBytesAsync(result,JsonSerializer.SerializeToUtf8Bytes(report,StudioWorkspace.Json));
        Console.WriteLine($"Selected {selected}/{report.Chapters} · {report.Contacts()} · {after?.Played}/{after?.Sampled} opening pairs played · {after?.Measures[4].Passed} exclusive · {inspected} inspections added · {report.Milliseconds} ms · {effort.ModelAttempts} local calls · USD 0");
        if (failure!=null) Console.WriteLine("Playtest unavailable · "+failure);
        Console.WriteLine(result);
    }

    private static string Contacts(this Survey report) => report.Connections is {} study
        ? $"{study.Findings.Count(f=>f.Decision=="supported")}/{study.Selected} supported connections, {study.Failed} failed"
        : "model interpretation unmeasured";
}
