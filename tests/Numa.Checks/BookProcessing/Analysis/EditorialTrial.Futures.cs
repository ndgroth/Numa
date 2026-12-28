using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    // A controlled stage trial. The role, original choice, citations and causal
    // links are supplied. Only the later future and its review are being tested.
    internal static async Task FutureAsync(string output,string model,bool specialist=false)
    {
        var temp=Directory.CreateTempSubdirectory("numa-future-trial-");
        try
        {
            var (source,draft,actor)=await ContinuationChecks.FutureBaseAsync(temp.FullName);
            bool exchange=model=="--exchange";
            if (exchange && specialist) throw new InvalidDataException("A local first writer is required.");
            string name="Independent editorial exchange",digest="future-exchange-v1";
            using var http=LiteraryAudit.LocalClient();
            if (!exchange)
            {
                var installed=await OllamaStoryEmbeddings.InstalledAsync(http,model);
                name=installed.Name;
                digest=installed.Digest;
            }
            var key=specialist ? ManuscriptCast.Hash(new { digest,trial="specialist" }) : ManuscriptCast.Hash(digest);
            var dir=Directory.CreateDirectory(Path.Combine(output,source.Sha256,key)).FullName;
            var files=new ReviewExchange(dir);
            IStoryProvider provider=exchange ? files : new TrialProvider(new LiteraryAudit.LocalAnalysis(http,name,editorial:true));
            if (specialist) provider=new EditorialModels(provider,provider)
            {
                Specialist=new(files,"independent-revision",0.10m,0.04m,StoryTask.Prose)
            };
            var prepared=await AlternativeHistories.DevelopAsync(draft,source,[actor],provider,
                exchange || specialist ? temp.FullName : dir,null,default);
            Console.WriteLine($"{name} · {files.Pending} pending · {dir}");
            if (files.Pending>0) return;
            var future=prepared.Histories!.Paths.Single().Future;
            var target=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(target,"lamp","1.0","The lamp","Author",prepared,source,[actor]);
            var package=Numa.Core.StoryPackage.Load(target);
            var report=await EditionPlaytest.RunAsync(package,prepared,source:source);
            var value=new { version=1,source.Sha256,name,digest,future,report.Histories,prepared.Routing };
            await File.WriteAllBytesAsync(Path.Combine(dir,"future.json"),JsonSerializer.SerializeToUtf8Bytes(value,JsonSerializerOptions.Web));
            Console.WriteLine(JsonSerializer.Serialize(report.Histories,JsonSerializerOptions.Web));
        }
        finally { temp.Delete(true); }
    }
}
