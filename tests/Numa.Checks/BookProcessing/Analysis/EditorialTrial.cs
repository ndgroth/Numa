using Numa.BookStudio;
using Numa.Web.Services;
using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    internal static async Task ScanAsync(string file, string model, string cache,bool scanOnly=false,string? criticModel=null,bool review=false)
    {
        var source = await ManuscriptImporter.ImportAsync(Path.GetFullPath(file), default, false);
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http, model);
        IStoryProvider provider = new TrialProvider(new LiteraryAudit.LocalAnalysis(http, installed.Name,editorial:true));
        var folder = Directory.CreateDirectory(Path.Combine(cache, ManuscriptCast.Hash(new { installed.Digest, source.Sha256, protocol=2 }))).FullName;
        Console.WriteLine($"{source.FileName} · {source.Chapters.Count} chapters · {installed.Name} · {installed.Digest}");
        var cast = await ManuscriptCast.ReadAsync(source, null, provider, folder, readLiterature:true);
        if (scanOnly)
        {
            Console.WriteLine($"Scan complete · {cast.Literary!.ReviewedWindows} windows · {cast.Literary.Observations.Count} observations.");
            return;
        }
        var criticName = installed.Name;
        if (criticModel != null)
        {
            var reviewer = await OllamaStoryEmbeddings.InstalledAsync(http,criticModel);
            if (reviewer.Digest == installed.Digest) throw new InvalidDataException("Choose a distinct critic.");
            criticName = reviewer.Name;
            provider = new EditorialModels(provider,new TrialProvider(new LiteraryAudit.LocalAnalysis(http,reviewer.Name,editorial:true)));
            folder = Directory.CreateDirectory(Path.Combine(folder,ManuscriptCast.Hash(new { reviewer.Digest }))).FullName;
        }
        await CompileAsync(source,cast,provider,folder,installed.Name,installed.Digest,criticName,review);
    }

    private static async Task CompileAsync(ImportedBook source,ManuscriptCast cast,IStoryProvider provider,string folder,
        string name,string digest,string criticName,bool review=false)
    {
        using var meter=new ImportMeasurement();
        var result = await WholeBookAnalysis.ReadAsync(source,cast.Literary!,provider,folder,null,null,default);
        var reading = result.Reading;
        Console.WriteLine($"Read {reading.ReviewedWindows}/{reading.Windows} windows, {reading.Observations.Count} observations, {reading.Assessment?.Findings.Count ?? 0} initial interpretations.");
        var whole = reading.WholeBook ?? throw new InvalidDataException("This trial needs two distinct source passages.");
        Console.WriteLine($"Whole-book review · {whole.Proposals} proposals · {whole.Findings.Count} reviewed · {whole.Rejected} invalid · {whole.Unverified} incomplete passes.");
        var request = new StudioRequest("Blind trial","Independent manuscript","",[]) { Threads=result.Threads };
        var draft = FullBookCompiler.CreateDraft(source,request,analysis:cast) with { Literary=reading };
        draft=cast.Reconcile(draft,source);
        if (review)
        {
            var connections=await NarrativeConnections.ReadAsync(source,reading,draft.Cast,provider,folder,
                "standard",null,default);
            reading=reading with {Connections=connections};
            draft=draft with {Literary=reading};
        }
        draft = await FullCastProfiles.EnrichAsync(draft,provider,folder,source:source);
        draft = await CausalReading.PrepareAsync(draft,source,provider,folder,null,default,recoverMissing:true,discover:true);
        draft = await FullRoleEnrichment.EnrichAsync(draft,provider,folder,concurrency:1,source:source);
        draft = await AlternativeHistories.PrepareAsync(draft,source,provider,folder,null,default);
        var temp = Directory.CreateTempSubdirectory("numa-editorial-");
        try
        {
            var roles = draft.Cast.Select(c => c.Id).Where(id => id != FullBookCompiler.BaselineId).ToArray();
            if (review)
            {
                draft=ParticipationImport.Prepare(draft,source,default);
                draft=await BenchmarkReview.PrepareAsync(draft,source,roles,null,provider,folder,null,default);
                draft=await LiteraryDirection.PrepareAsync(draft,source,provider,folder,null,default,draft.BenchmarkReview?.Priorities);
            }
            var baseline=draft;
            if (review) draft=await LiterarySpecialists.PrepareAsync(draft,source,roles,provider,folder,null,default);
            draft = await ConsequenceEditing.ImproveAsync(draft,source,roles,provider,folder,null,default);
            draft = await AlternativeHistories.DevelopAsync(draft,source,roles,provider,folder,null,default);
            if (review && baseline.BenchmarkReview is {} initial)
                draft=await initial.ConfirmAsync(baseline,draft,source,roles,null,default);
            var edition = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(edition,"editorial-trial","1.0",request.Title,request.Author,draft,source,roles);
            var package = StoryPackage.Load(edition);
            var play = await EditionPlaytest.RunAsync(package,draft,default,source);
            var report = new { version=1, source.Sha256, name, digest, criticName, reading.ReviewedWindows,
                observations=reading.Observations.Count, reading.Assessment, wholeBook=whole,
                roles=roles.Length, developments=result.Threads.Count, reading.UnverifiedGroups, reading.RejectedObservations,
                passages=draft.Scenes.Count(s => s.Viewpoint != FullBookCompiler.BaselineId),
                adapted=draft.Scenes.Count(s => s.RoleEnriched), play.AlternateEndingsPlayed,
                play.Editorial, play.Intelligence, play.Agency, draft.DecisionReview, draft.ConsequencePlans,play.PlannedChoices,
                play.Histories,draft.Causality,draft.BenchmarkReview,play.Benchmark,reading.Connections,
                draft.Direction,draft.Specialists,effort=ImportMeasurement.Snapshot() };
            var output = Path.Combine(folder,review ? "reviewed.json" : "result.json");
            await File.WriteAllBytesAsync(output,JsonSerializer.SerializeToUtf8Bytes(report,JsonSerializerOptions.Web));
            Console.WriteLine($"Played a compiled edition with {roles.Length} character routes. Private report saved to {output}.");
        }
        finally { temp.Delete(true); }
    }

    // The local decoder can stall on the deeply nested optional branches of
    // action schemas. Use its JSON mode for those calls. The production
    // validator and correction budget still apply to every response.
    private sealed class TrialProvider(LiteraryAudit.LocalAnalysis local) : IStoryProvider
    {
        private int remaining = 120;
        internal int Calls => 120-remaining;
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Count();
            return local.AskAsync(task,instruction,input,Math.Min(2400,maxTokens),cancellationToken);
        }

        public Task<JsonElement?> AskStructuredAsync(StoryTask task,string instruction,object input,JsonElement schema,
            int maxTokens,CancellationToken cancellationToken=default)
        {
            if (schema.GetRawText().Length > 3000 || instruction.StartsWith("NUMA_LITERARY_CONNECTIONS",StringComparison.Ordinal))
                return AskAsync(task,instruction,input,maxTokens,cancellationToken);
            Count();
            return local.AskStructuredAsync(task,instruction,input,schema,Math.Min(2400,maxTokens),cancellationToken);
        }

        private void Count()
        {
            if (Interlocked.Decrement(ref remaining) < 0) throw new InvalidDataException("This trial has reached its 120-request limit.");
        }
    }
}
