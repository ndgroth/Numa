using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    internal static async Task LocalAsync(string file,string folder,string model)
    {
        var source = await ManuscriptImporter.ImportAsync(Path.GetFullPath(file), default, false);
        using var http = LiteraryAudit.LocalClient();
        var local = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var provider = new TrialProvider(new LiteraryAudit.LocalAnalysis(http,local.Name,editorial:true));
        var cache = Directory.CreateDirectory(Path.Combine(folder,source.Sha256,"local",ManuscriptCast.Hash(local.Digest)));
        await CompareAsync(source,provider,cache.FullName,local.Name,local.Name,local.Digest);
    }

    internal static async Task HostedAsync(string file,string folder,decimal ceiling,bool full)
    {
        var source = await ManuscriptImporter.ImportAsync(Path.GetFullPath(file),default,false);
        const string writer = "openai/gpt-6.1-terra", reviewer = "openai/gpt-6.2-sol";
        var config = new ConfigurationBuilder().AddUserSecrets(typeof(Numa.BookStudio.Pages.ReviewModel).Assembly,optional:true)
            .Build();
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Numa:Ai:Enabled"]="true",["Numa:Ai:TimeoutSeconds"]="100",
            ["Numa:Ai:ApiKey"]=config["Numa:Ai:ApiKey"]
        }).Build();
        using var transport = new EditorialTransport(folder,ceiling);
        using var http = new HttpClient(transport,false) { Timeout=TimeSpan.FromSeconds(110) };
        OpenRouterClient Model(string id) => new OpenRouterClient(http,settings,
            new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>
            {
                [StoryTask.Reasoning]=new(id,"low",null),[StoryTask.Prose]=new(id,"low",null)
            }),NullLogger<OpenRouterClient>.Instance).ForManuscriptPreparation();
        var provider = new EditorialModels(Model(writer),Model(reviewer));
        if (!provider.Enabled) throw new InvalidDataException("A configured server key is required.");
        var directory = Directory.CreateDirectory(Path.Combine(folder,source.Sha256,full ? "import" : "hosted",
            ManuscriptCast.Hash(new { writer,reviewer }))).FullName;
        try
        {
            if (full)
            {
                var cast = await ManuscriptCast.ReadAsync(source,null,provider,directory,readLiterature:true);
                await CompileAsync(source,cast,provider,directory,writer,"hosted",reviewer);
            }
            else await CompareAsync(source,provider,directory,writer,reviewer,"hosted");
        }
        finally
        {
            Console.WriteLine($"Cumulative ledger · {transport.Calls} calls · US${transport.Committed:F6} billed or reserved.");
        }
    }

    // Same direct evidence on both sides. A failed cast scan or a model's
    // preferred evidence cannot alter the passages supplied to its competitor.
    private static async Task CompareAsync(ImportedBook source,IStoryProvider provider,string directory,
        string name,string criticName,string digest)
    {
        var paragraphs = source.Chapters.SelectMany(c => c.Paragraphs).ToArray();
        if (paragraphs.Length is < 2 or > 36 || paragraphs.Any(p => p.Text.Length > 360))
            throw new InvalidDataException("Use 2 to 36 short source paragraphs for an identical-input comparison.");
        int windows = StudioSource.Windows(source).Count();
        var baseline = new LiteraryReading(1,source.Sha256,windows,windows,paragraphs.Sum(p => (long)p.Text.Length),[])
            { EmptyWindows=windows };
        var assessed = await WholeBookAnalysis.AssessAsync(source,baseline,provider,directory,null,default);
        var whole = assessed.WholeBook!;
        Check.That(WholeBookAnalysis.Valid(whole,source) &&
            whole.Evidence.Select(e => (e.ParagraphId,e.Quote)).SequenceEqual(paragraphs.Select(p => (p.Id,p.Text))),
            "The same ordered manuscript paragraphs reach both editors without prior attributions.");
        var output = Path.Combine(directory,"result.json");
        var report = new { version=1,source.Sha256,name,criticName,digest,wholeBook=whole };
        await File.WriteAllBytesAsync(output,JsonSerializer.SerializeToUtf8Bytes(report,JsonSerializerOptions.Web));
        Console.WriteLine($"{source.FileName} · {name} and {criticName} · {whole.EvidenceCount} paragraphs · {whole.Proposals} proposals · {whole.Findings.Count} reviews · {whole.Rejected} invalid · {whole.Unverified} incomplete. {output}");
    }
}
