using System.Text;
using System.Text.Json;
using System.Data.Common;
using Microsoft.Extensions.Configuration;
using Numa.Web.Services;

namespace Numa.Art;

internal static class Program
{
    private const string Usage = """
        Numa.Art list <bookId@edition | editionDir>
        Numa.Art model <bookId@edition | editionDir>
        Numa.Art brief <bookId@edition | editionDir> <assetId>
        Numa.Art render <bookId@edition | editionDir> <assetId>

        A bookId@edition reads the published edition and art plan from PostgreSQL.
        An edition directory is an optional input for unpublished local plans.
        render requests one review candidate through OpenRouter.
        Set Numa:Ai:ApiKey in local user secrets or OPENROUTER_API_KEY.
        The image model and quality are read from the Numa database.
        """;

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args is ["-h"] or ["--help"]) { Console.WriteLine(Usage); return 0; }
        if (args is not (["list" or "model", _] or ["brief" or "render", _, _]))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        try
        {
            if (args[0] == "model")
            {
                var modelConfig = LocalConfiguration();
                await using var inspectionStore = new PostgresReadingStore(NumaLocalConnection.Resolve(modelConfig, args[1]), modelConfig);
                var selected = await inspectionStore.GetAsync(StoryTask.Image, stop.Token);
                Console.WriteLine($"Image model: {selected.Model}");
                Console.WriteLine($"Image quality: {selected.ImageQuality ?? "provider default"}");
                return 0;
            }
            var plan = await LoadPlanAsync(args[1],stop.Token);
            if (args[0] == "list")
            {
                Console.WriteLine($"{plan.Book.Title} · edition {plan.Book.Edition}");
                foreach (var file in plan.Manifest.Approved) Console.WriteLine($"Approved       {file}");
                foreach (var scene in plan.Manifest.TextOnlyScenes) Console.WriteLine($"Text only      {scene}");
                foreach (var setting in plan.Manifest.MissingSettings) Console.WriteLine($"Missing plate  {setting.Id} · {setting.Title}");
                Console.WriteLine(plan.Manifest.FutureReview);
                return 0;
            }
            var slot = plan.Setting(args[2]);
            var brief = plan.Brief(slot);
            if (args[0] == "brief") { Console.WriteLine(brief); return 0; }

            var config = LocalConfiguration();
            await using var modelStore = new PostgresReadingStore(NumaLocalConnection.Resolve(config, args[1]), config);
            var imageSettings = await modelStore.GetAsync(StoryTask.Image, stop.Token);
            var model = imageSettings.Model;
            if (model.Equals("moonshotai/kimi-k3", StringComparison.OrdinalIgnoreCase))
                throw new FormatException("The configured image task requires an image-generation model.");
            var key = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY")?.Trim();
            if (string.IsNullOrEmpty(key)) key = config["Numa:Ai:ApiKey"]?.Trim();
            var output = CandidateDirectory(args[1]);
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(4) };
            var image = await new OpenRouterImages(http,cache:modelStore).GenerateCachedAsync(
                $"art/{plan.Book.Id}/{plan.Book.Edition}",model,key ?? "",brief,imageSettings.ImageQuality,null,[],stop.Token);
            Console.Error.WriteLine(image.Reused ? $"Reused the stored candidate for {slot.Id}." : $"Stored a new candidate for {slot.Id}.");
            var stem = $"{slot.Id}-{DateTime.UtcNow:yyyyMMddTHHmmssZ}-{Guid.NewGuid():N}";
            var path = Path.Combine(output, stem + image.Extension);
            var partial = Path.Combine(output, stem + ".partial");
            var candidateStream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                await using (candidateStream)
                    await candidateStream.WriteAsync(image.Bytes, stop.Token);
                File.Move(partial, path);
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
            Console.WriteLine(path);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or JsonException or
                                   HttpRequestException or OperationCanceledException or InvalidOperationException or DbException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static IConfiguration LocalConfiguration() => new ConfigurationBuilder()
        .AddUserSecrets(typeof(Program).Assembly, optional: true)
        .AddEnvironmentVariables()
        .Build();

    private static async Task<ArtPlan> LoadPlanAsync(string input,CancellationToken token)
    {
        var split = input.Split('@',2);
        if (split.Length != 2 || !Version.TryParse(split[1],out _) || Directory.Exists(input))
            return ArtPlan.Load(input);
        var configuration = LocalConfiguration();
        await using var store = new PostgresReadingStore(NumaLocalConnection.Resolve(configuration,input),configuration);
        await store.InitializeCatalogAsync();
        var catalog = new BookCatalog();
        catalog.Replace(await store.LoadTitleAsync(split[0],split[1],token));
        var book = catalog.Edition(split[0],split[1]);
        var manifest = await store.EditorialFileAsync(split[0],split[1],"illustrations.json",token)
            ?? throw new InvalidOperationException("No illustration plan has been stored for this edition.");
        return ArtPlan.Load(book,manifest);
    }

    private static string CandidateDirectory(string editionDirectory) =>
        Directory.CreateDirectory(NumaDataPaths.Local(editionDirectory, "art-candidates")).FullName;

}
