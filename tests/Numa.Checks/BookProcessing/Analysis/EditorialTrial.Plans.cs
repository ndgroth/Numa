using System.Text.Json;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    // Isolate the new stage on short source texts. No prior analysis,
    // reviewed choices, cast package, supplied answers or payment service.
    internal static async Task PlansAsync(string file,string output,string model)
    {
        var source = await ManuscriptImporter.ImportAsync(Path.GetFullPath(file),default,false);
        var evidence = source.Chapters.SelectMany(ch => ch.Paragraphs)
            .Select(p => new StudioEvidence(p.Id,p.Text)).ToArray();
        if (evidence.Length is <2 or >36 || evidence.Any(e => e.Quote.Length > 360))
            throw new InvalidDataException("This exercise needs 2 to 36 short source paragraphs.");
        var windows = StudioSource.Windows(source).Count();
        var literary = new LiteraryReading(1,source.Sha256,windows,windows,evidence.Sum(e => (long)e.Quote.Length),[])
        {
            EmptyWindows=windows,WholeBook=new(2,source.Sha256,source.Chapters.Count,source.Chapters.Count,
                evidence.Length,0,0,0,[]) { Evidence=evidence }
        };
        var draft = FullBookCompiler.CreateDraft(source,new("Planning trial","Author","",[])) with { Literary=literary };
        var roles = draft.Cast.Select(c => c.Id).Where(id => id != FullBookCompiler.BaselineId).ToArray();
        Check.That(roles.Length>0 && EditionCompiler.Check(draft,source,roles).Count==0,
            "The original draft must be playable before generating plans.");
        var exchange = model=="--exchange";
        string name="Independent editorial exchange", digest="consequence-exchange-v1";
        using var http = LiteraryAudit.LocalClient();
        if (!exchange)
        {
            var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
            name=installed.Name;
            digest=installed.Digest;
        }
        var dir = Directory.CreateDirectory(Path.Combine(output,source.Sha256,ManuscriptCast.Hash(digest))).FullName;
        var files = new ReviewExchange(dir);
        IStoryProvider provider = exchange ? files : new TrialProvider(new LiteraryAudit.LocalAnalysis(http,name,editorial:true));
        var temp = Directory.CreateTempSubdirectory("numa-planned-");
        try
        {
            var prepared = await ConsequencePlanning.PrepareAsync(draft,source,provider,exchange ? temp.FullName : dir,null,default);
            Console.WriteLine($"{source.FileName} · {roles.Length} viewpoint(s), {prepared.ConsequencePlans?.Considered ?? 0} pairs · {files.Pending} pending.");
            if (files.Pending>0) return;
            var target = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(target,"planned","1.0","Planning trial","Author",prepared,source,roles);
            var package = Numa.Core.StoryPackage.Load(target);
            var report = await EditionPlaytest.RunAsync(package,prepared,default,source);
            var value = new { version=1,source.Sha256,name,digest,roles=roles.Length,
                prepared.ConsequencePlans,report.PlannedChoices,report.Agency,report.Editorial };
            await File.WriteAllBytesAsync(Path.Combine(dir,"plans.json"),JsonSerializer.SerializeToUtf8Bytes(value,JsonSerializerOptions.Web));
            Console.WriteLine($"Verified plans {prepared.ConsequencePlans?.Plans.Count ?? 0}. Private report saved to {dir}.");
        }
        finally { temp.Delete(true); }
    }
}
