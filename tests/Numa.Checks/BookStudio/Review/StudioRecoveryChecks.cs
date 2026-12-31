using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Numa.BookStudio;
using Numa.Web.Services;
using Numa.Core;
using Numa.Intelligence;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Numa.Checks;

internal static class StudioRecoveryChecks
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-upload-restart-");
        try
        {
            await CheckPersonalProcessingAsync(root.FullName);
            await CheckIllustratedUploadAsync(root.FullName);
            var retryId = Guid.NewGuid();
            WriteProject(retryId);
            await CheckPreparationRetryAsync(retryId);
            var id = Guid.NewGuid();
            WriteProject(id);
            var firstProvider = new WaitingProvider();
            using (var host = Start(firstProvider))
            {
                var workspace = host.Services.GetRequiredService<StudioWorkspace>();
                await workspace.GenerateAsync(id,"Crossing","Author","crossing","1.0", "Rural crossing","",completeBook:true,automaticUpload:true);
                await firstProvider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Check.That(ReadStatus(id).ResumeUpload,"an accepted upload carries durable permission to resume after a crash");
                host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
                await Until(() => ReadStatus(id).Stage=="Interrupted");
                Check.That(ReadStatus(id).ResumeUpload,"shutdown preserves an active upload's continuation");
            }

            var paused = Guid.NewGuid();
            WriteProject(paused);
            File.WriteAllText(Path.Combine(root.FullName,paused.ToString("N"),"status.json"),
                """{"stage":"Paused","detail":"Resume manually.","completed":0,"total":0,"busy":false}""");
            var finished = Guid.NewGuid();
            WriteProject(finished,Guid.NewGuid().ToString("N"));
            WriteStatus(finished,new("Queued","Waiting",Busy:true,ResumeUpload:true));
            var secondProvider = new WaitingProvider();
            using (var host = Start(secondProvider))
            {
                var workspace = host.Services.GetRequiredService<StudioWorkspace>();
                await workspace.ResumeUploadsAsync(default);
                await secondProvider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await workspace.ResumeUploadsAsync(default);
                Check.That(secondProvider.Calls==1 && ReadStatus(paused).Stage=="Paused" && ReadStatus(finished).Stage=="Ready to play",
                    "startup queues interrupted work once and recognizes both an old manual pause and a committed edition");
                if (OperatingSystem.IsWindows())
                {
                    // Simulate a file watcher which holds a handle without
                    // delete sharing just as an author pauses generation.
                    using var watcher = File.OpenRead(Path.Combine(root.FullName,id.ToString("N"),"status.json"));
                    var release = Task.Run(async () => { await Task.Delay(60); watcher.Dispose(); });
                    await workspace.CancelAsync(id);
                    await release;
                }
                else await workspace.CancelAsync(id);
                await Until(() => workspace.Status(id).Stage=="Paused" && !workspace.Status(id).Busy);
                Check.That(!ReadStatus(id).ResumeUpload,"the author's pause clears the restart intent");
            }

            var failed = Guid.NewGuid();
            WriteProject(failed);
            WriteStatus(failed,new("Queued","Waiting",Busy:true,ResumeUpload:true));
            var disabled = new WaitingProvider(enabled:false);
            using (var host = Start(disabled))
            {
                var workspace = host.Services.GetRequiredService<StudioWorkspace>();
                await workspace.ResumeUploadsAsync(default);
                Check.That(ReadStatus(failed).Stage=="Needs attention" && !ReadStatus(failed).ResumeUpload,
                    "a startup configuration error is terminal and does not become an unattended retry loop");
            }
            var lastProvider = new WaitingProvider();
            using (var host = Start(lastProvider))
            {
                await host.Services.GetRequiredService<StudioWorkspace>().ResumeUploadsAsync(default);
                Check.That(lastProvider.Calls==0 && !ReadStatus(id).ResumeUpload && !ReadStatus(failed).ResumeUpload,
                    "later Studio starts leave paused, failed and completed jobs alone");
            }

            IHost Start(WaitingProvider provider)
            {
                var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName=Environments.Production });
                builder.Configuration["Numa:Studio:Path"] = root.FullName;
                builder.Services.AddSingleton<IStoryProvider>(provider);
                builder.Services.AddSingleton<StudioWorkspace>();
                return builder.Build();
            }
            async Task CheckPreparationRetryAsync(Guid projectId)
            {
                var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName=Environments.Production });
                builder.Configuration["Numa:Studio:Path"] = root.FullName;
                var model = new RetryProvider();
                builder.Services.AddSingleton<IStoryProvider>(model);
                builder.Services.AddSingleton<StudioWorkspace>();
                using var host = builder.Build();
                var studio = host.Services.GetRequiredService<StudioWorkspace>();
                async Task Generate(bool automatic, string period = "Rural crossing")
                {
                    await studio.GenerateAsync(projectId,"Crossing","Author","crossing","1.0",period,"",completeBook:true,automaticUpload:automatic);
                    await Until(() => !studio.Status(projectId).Busy);
                    Check.That(studio.Status(projectId).Stage=="Needs attention", "the controlled failure leaves the upload retryable");
                }
                await Generate(true);
                int voiceCalls = model.VoiceCalls;
                var failedWorldCalls = model.WorldCalls;
                Check.That(voiceCalls>0 && failedWorldCalls>0 && studio.Project(projectId).Draft==null,
                    "a failed physical preparation retains the original character routes privately");
                model.AllowWorld = true;
                await Generate(true);
                var ready = studio.Project(projectId);
                Check.That(model.VoiceCalls==voiceCalls && ready.PreparedFor!=null && ready.Build==null && model.SectionCalls>0,
                    "the retry uses the original routes and commits a prepared draft before section generation");
                Check.That(studio.Draft(ready).Literary is { Version: 1, ReviewedWindows: 1, EmptyWindows: 1 },
                    "the complete import records coverage even when no development is grounded");
                var sections = model.SectionCalls;
                var token = studio.ResumeToken(ready,studio.Source(projectId),studio.Draft(ready),studio.Status(projectId));
                Check.That(token!=null,"Studio offers a resume action for an incomplete import");
                await studio.ResumeGenerationAsync(projectId,token!,ready.Draft);
                await Until(() => !studio.Status(projectId).Busy);
                Check.That(model.VoiceCalls==voiceCalls && model.SectionCalls>sections,"editorial resume uses the saved preparation");
                await Check.ThrowsAsync<InvalidOperationException>(()=>studio.ResumeGenerationAsync(projectId,token!,ready.Draft),
                    "a stale resume request cannot overwrite a more recent draft");
                sections = model.SectionCalls;
                // Simulate process recovery from a crash in the final build.
                WriteStatus(projectId, new("Queued","Waiting",Busy:true,ResumeUpload:true));
                await studio.ResumeUploadsAsync(default);
                await Until(() => !studio.Status(projectId).Busy);
                Check.That(model.VoiceCalls==voiceCalls && model.SectionCalls>sections && model.WorldCalls==failedWorldCalls+1,
                    "the recovered job goes directly to final compilation");
                var legacy = studio.Project(projectId) with { PreparedFor=null, PendingCompleteBook=null };
                File.WriteAllText(Path.Combine(studio.Folder(projectId),"project.json"),JsonSerializer.Serialize(legacy,JsonSerializerOptions.Web));
                sections = model.SectionCalls;
                await Generate(true);
                Check.That(model.VoiceCalls==voiceCalls && model.SectionCalls>sections,
                    "an older, interrupted complete draft with verified world preparation resumes on its original source");
                await Generate(true,"A different setting");
                Check.That(model.VoiceCalls>voiceCalls,"changed generation settings invalidate both preparation checkpoints");
                voiceCalls=model.VoiceCalls;
                await Generate(false,"A different setting");
                Check.That(model.VoiceCalls>voiceCalls,"an explicit regeneration rebuilds the routes");
            }
            void WriteProject(Guid projectId,string? build=null)
            {
                var folder=Directory.CreateDirectory(Path.Combine(root.FullName,projectId.ToString("N"))).FullName;
                var project=new StudioProject(projectId,"Crossing","Author","crossing","1.0","Rural crossing","","original.pdf",1,1,1,DateTimeOffset.UtcNow,Build:build);
                var source=new ImportedBook("Crossing.pdf","digest",1,[new(1,"The river",[new("opening",1,1,"The ferry moved away from the bank.")])],[]);
                File.WriteAllText(Path.Combine(folder,"project.json"),JsonSerializer.Serialize(project,JsonSerializerOptions.Web));
                File.WriteAllText(Path.Combine(folder,"source.json"),JsonSerializer.Serialize(source,JsonSerializerOptions.Web));
            }
            StudioStatus ReadStatus(Guid projectId) => JsonSerializer.Deserialize<StudioStatus>(
                File.ReadAllText(Path.Combine(root.FullName,projectId.ToString("N"),"status.json")),JsonSerializerOptions.Web)!;
            void WriteStatus(Guid projectId,StudioStatus status) => File.WriteAllText(Path.Combine(root.FullName,projectId.ToString("N"),"status.json"),
                JsonSerializer.Serialize(status,JsonSerializerOptions.Web));
        }
        finally {root.Delete(true);}
        Console.WriteLine("Passed interrupted upload recovery, author pause and terminal job handling.");
    }

    private static async Task CheckPersonalProcessingAsync(string root)
    {
        var privateRoot = Path.Combine(root, "personal");
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName=Environments.Production });
        builder.Configuration["Numa:Uploads:Path"] = privateRoot;
        var reader = new WaitingProvider();
        builder.Services.AddSingleton<IStoryProvider>(reader);
        builder.Services.AddPersonalBookProcessing();
        var processing = new WaitingProvider(enabled:false);
        builder.Services.AddKeyedSingleton<IStoryProvider>("book-analysis", processing);
        using var host = builder.Build();
        var uploads = host.Services.GetRequiredService<StudioWorkspace>();
        Check.That(host.Services.GetRequiredService<IStoryProvider>() == reader, "upload services preserve the reader's model configuration");
        Check.That(!uploads.Projects().Any() && !Directory.Exists(privateRoot),
            "the reader can start before any manuscript workspace directory exists");

        var pdf = Program.Fixture("pdf", "mixed-scan.pdf");
        await using var file = File.OpenRead(pdf);
        var project = await uploads.ImportAsync(new FormFile(file,0,file.Length,"pdf","Crossing.pdf"), default);
        var bookId = $"upload-{project.Id:N}";
        await uploads.SaveSetupAsync(project.Id, "Crossing", "Author", bookId, project.Edition, "", "");
        var source = uploads.Source(project.Id);
        var draft = FullBookCompiler.CreateDraft(source, new("Crossing","Author","",[]));
        await using var savedDraft = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(draft,JsonSerializerOptions.Web));
        await uploads.UpdateDraftAsync(project.Id, new FormFile(savedDraft,0,savedDraft.Length,"file","draft.json"), null, default);
        var prepared = uploads.Project(project.Id);
        var edition = new BookCatalog(uploads.BuildPath(prepared)).Current(bookId);
        var playtest = uploads.PlaytestReport(prepared);
        Check.That(playtest is {RoutesCompleted: > 0, ScenesVisited: > 0, VirtualReaders.Paths.Count: > 0} && playtest.BookId == bookId &&
            playtest.RoutesCompleted == edition.Book.Scenes.Single(s => s.Id == edition.Book.StartScene).Actions.Count,
            "a newly compiled personal manuscript has a readable playtest report for every viewpoint");
        Check.That(uploads.Projects().Single().Id == project.Id && edition.StartReading(null).BookId == bookId &&
            reader.Calls == 0, "an imported personal PDF and a prepared draft produce a private playable book offline");
        using var coverage = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(uploads.BuildPath(prepared),"authoring","coverage.json")));
        Check.That(coverage.RootElement.GetProperty("chapterSound").EnumerateArray().Select(c=>c.GetProperty("chapter").GetInt32())
            .SequenceEqual(source.Chapters.Select(chapter=>chapter.Number)),
            "a personal PDF import reviews every chapter for sound without any sound directions or live model");
        await Check.ThrowsAsync<InvalidOperationException>(() => uploads.PublishAsync(project.Id,prepared.Build!),
            "personal projects cannot publish through the editorial shortcut");

        // Even a standalone host accidentally pointed at the private storage path
        // must not see an author’s project through listing or direct GUID lookup.
        var editorial = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Numa:Studio:Path"] = privateRoot }).Build();
        var studio = new StudioWorkspace(editorial,host.Services,host.Services.GetRequiredService<IHostApplicationLifetime>());
        Check.That(!studio.Projects().Any() && !File.Exists(Path.Combine(studio.Folder(project.Id),"project.json")),
            "editorial pages cannot list or address personal manuscripts");
        Check.That(File.Exists(Path.Combine(AppContext.BaseDirectory,"Tools","Read-ScannedPages.ps1")),
            "the shared PDF import component delivers the OCR helper to its hosts");

        var editorialPath = Directory.CreateDirectory(studio.Folder(project.Id)).FullName;
        await Check.ThrowsAsync<InvalidOperationException>(() => studio.DeletePersonalProjectAsync(project.Id),
            "a standalone editorial project cannot be removed by personal account cleanup");
        var unregistered = Guid.NewGuid();
        var interrupted = Directory.CreateDirectory(uploads.Folder(unregistered));
        await File.WriteAllTextAsync(Path.Combine(interrupted.FullName,"original.pdf"),"Partial upload");
        await uploads.DeletePersonalProjectAsync(unregistered);
        Check.That(!Directory.Exists(interrupted.FullName) && Directory.Exists(uploads.BuildPath(prepared)),
            "an interrupted import can be discarded without affecting other projects");

        processing.Enabled = true;
        await uploads.GenerateAsync(project.Id, "Crossing","Author",bookId,project.Edition,"","",completeBook:true,automaticUpload:true);
        await processing.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.WhenAll(uploads.DeletePersonalProjectAsync(project.Id),uploads.DeletePersonalProjectAsync(project.Id))
            .WaitAsync(TimeSpan.FromSeconds(5));
        await uploads.ResumeUploadsAsync(default);
        await Check.ThrowsAsync<IOException>(() => uploads.GenerateAsync(project.Id,"Crossing","Author",bookId,project.Edition,
            "","",completeBook:true,automaticUpload:true),"a stale queue entry cannot restart a deleted upload");
        Check.That(!Directory.Exists(uploads.Folder(project.Id)) && Directory.Exists(editorialPath) &&
            !uploads.Status(project.Id).Busy && processing.Calls == 1 && processing.ReadLiterature,
            "account deletion waits for active generation and removes only that private workspace, even on a repeated cleanup");
    }

    private static async Task Until(Func<bool> ready)
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!ready()) await Task.Delay(20,limit.Token);
    }

    private static async Task CheckIllustratedUploadAsync(string root)
    {
        const string opening = "The doorbell rang. The ferry moved away from the bank.";
        const string later = "A red lantern swung at the far end of the pier.";
        using var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.TimesRoman);
        var page = pdf.AddPage(620,700);
        page.AddText("CHAPTER I",16,new PdfPoint(50,630),font);
        page.AddText(opening+" "+later,11,new PdfPoint(50,550),font);
        await using var file = new MemoryStream(pdf.Build());

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName=Environments.Production });
        builder.Configuration["Numa:Uploads:Path"] = Path.Combine(root,"illustrated");
        builder.Configuration["Numa:Ai:ApiKey"] = "fixture-key";
        builder.Configuration["Numa:Credits:LoadedEuroPerUsd"] = "1.20";
        var credits = new TestUploadCredits();
        var access = new AiCreditAccess(credits);
        var writing = new RetryProvider { AllowWorld=true };
        using var provider = new ImageProvider(later);
        builder.Services.AddPersonalBookProcessing();
        builder.Services.AddHttpClient<OpenRouterImages>().ConfigurePrimaryHttpMessageHandler(() => provider);
        builder.Services.AddSingleton(access);
        builder.Services.AddSingleton<IAiCreditStore>(credits);
        builder.Services.AddSingleton<IGeneratedImageCache>(credits);
        builder.Services.AddSingleton<IModelTaskSettings>(new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>()));
        builder.Services.AddKeyedSingleton<IStoryProvider>(BookProcessingServices.AnalysisClient,writing);
        using var host = builder.Build();
        var uploads = host.Services.GetRequiredService<StudioWorkspace>();
        var project = await uploads.ImportAsync(new FormFile(file,0,file.Length,"pdf","Crossing.pdf"),default);
        var bookId = $"upload-{project.Id:N}";
        writing.Anchor = uploads.Source(project.Id).Chapters.Single().Paragraphs.First().Id;
        async Task BuildAsync(int limit)
        {
            using (access.Authorize("fixture-owner",project.Id,limit))
                await uploads.GenerateAsync(project.Id,"Crossing","Author",bookId,project.Edition,"Rural crossing","",completeBook:true,automaticUpload:true);
            await Until(() => !uploads.Status(project.Id).Busy);
        }

        provider.SmallImage = true;
        await BuildAsync(7);
        Check.That(uploads.Status(project.Id).Stage == "Needs attention" && credits.Charged == 0 && provider.Renders == 1,
            "an unusable sheet is neither charged nor cached");
        provider.SmallImage = false;
        await BuildAsync(7);
        var status = uploads.Status(project.Id);
        Check.That(status.Stage == "AI credits required" && uploads.Project(project.Id).Build == null && provider.Renders == 2 && credits.Charged == 7,
            $"personal artwork is required before readiness and stops at the spending limit ({status.Stage} {status.Detail})");
        await BuildAsync(14);
        status = uploads.Status(project.Id);
        Check.That(status.Stage == "Ready to play" && provider.Renders == 3 && credits.Charged == 14 && writing.SectionCalls == 1,
            $"resuming an upload reuses its cover and reviewed choices without paying for them again ({status.Stage} {status.Detail})");
        var directory = uploads.BuildPath(uploads.Project(project.Id));
        var book = StoryPackage.Load(directory).Book;
        var scene = book.Scenes.Single(s => s.ViewpointId == FullBookCompiler.BaselineId && !s.Ending && s.Chapter == 1);
        Check.That(book.Cover.StartsWith("studio-cover-",StringComparison.Ordinal) && scene.Image?.StartsWith("studio-scene-",StringComparison.Ordinal)==true &&
            scene.Interventions.Count > 0 && scene.PassageSounds?.Any(sound => sound.Cue == "bell")==true &&
            book.PublicImages().All(image => File.Exists(Path.Combine(directory,"assets",image))),
            "one completed private upload packages its source choice, timed sound, cover and scene illustration together");
    }

    internal static async Task ImageExecutionUsageAsync()
    {
        var credits = new TestUploadCredits();
        var access = new AiCreditAccess(credits);
        using var grant = access.Authorize("fixture-owner",Guid.NewGuid(),20);
        using var provider = new ImageProvider("hidden scene");
        using var http = new HttpClient(provider);
        var images = new OpenRouterImages(http,cache:credits,config:new ConfigurationBuilder().Build(),
            creditAccess:access,creditStore:credits);
        Task<CandidateImage> Render() => images.GenerateUploadImageAsync(
            "fixture","fixture","An empty quay.","1:1",[],(16,16),default);
        using (var usage = AiExecutionUsage.Capture())
        {
            Check.That(!(await Render()).Reused && credits.Charged == 7 && usage.CostCents == credits.Charged &&
                usage.InputTokens == 11 && usage.OutputTokens == null, "Paid image usage was lost or counted twice.");
        }
        using (var usage = AiExecutionUsage.Capture())
        {
            Check.That((await Render()).Reused && provider.Renders == 1 && usage.CostCents == null &&
                usage.InputTokens == null && usage.OutputTokens == null, "A cached image repeated provider usage.");
        }
    }

    private sealed class ImageProvider(string later) : HttpMessageHandler
    {
        internal int Renders;
        internal bool SmallImage;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (request.Method == HttpMethod.Get)
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                {
                    endpoints = new[] { new { provider_tag="seed", pricing=new[] { new { billable="output_image", unit="image", cost_usd=0.04m } } } }
                }) };
            Interlocked.Increment(ref Renders);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Check.That(json.RootElement.GetProperty("model").GetString() == OpenRouterImages.UploadModel &&
                json.RootElement.GetProperty("n").GetInt32() == 1 &&
                json.RootElement.GetProperty("provider").GetProperty("only")[0].GetString() == "seed" &&
                !json.RootElement.GetProperty("prompt").GetString()!.Contains(later,StringComparison.Ordinal),
                "the image request uses the quoted endpoint and stays before the source choice");
            int side = SmallImage ? 8 : 192;
            using var png = new MemoryStream();
            new StbImageWriteSharp.ImageWriter().WritePng(new byte[side*side*3],side,side,StbImageWriteSharp.ColorComponents.RedGreenBlue,png);
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
            {
                data = new[] { new { b64_json=Convert.ToBase64String(png.ToArray()), media_type="image/png" } },
                usage = new { cost=0.04m, prompt_tokens=11 }
            }) };
        }
    }

    private sealed class TestUploadCredits : IAiCreditStore, IPaidImageCache
    {
        private readonly Dictionary<string,CandidateImage> images = [];
        private Guid? held;
        internal int Charged;

        public Task<Guid?> ReserveAiCreditsAsync(string owner,Guid operation,int maximumCents,int reservationCents,CancellationToken token)
        {
            Check.That(owner == "fixture-owner" && operation != Guid.Empty && held is null,"the upload authorization reaches each image request");
            return Task.FromResult(held = Charged+reservationCents <= maximumCents ? Guid.NewGuid() : null);
        }

        public Task SettleAiCreditsAsync(Guid reservation,int chargedCents,string? generationId,decimal? providerCostUsd)
        {
            Check.That(held == reservation,"the resulting image settles its own reservation");
            held = null;
            Charged += chargedCents;
            return Task.CompletedTask;
        }

        public async Task<CandidateImage> GetOrCreatePaidImageAsync(byte[] hash,Func<CancellationToken,Task<PaidImage>> create,CancellationToken token)
        {
            var key = Convert.ToHexString(hash);
            if (images.TryGetValue(key,out var stored)) return stored with { Reused=true };
            var paid = await create(token);
            await SettleAiCreditsAsync(paid.Reservation,paid.ChargedCents,paid.GenerationId,paid.Image.CostUsd);
            return images[key] = paid.Image;
        }

        public Task<CandidateImage> GetOrCreateImageAsync(byte[] hash,Func<CancellationToken,Task<CandidateImage>> create,CancellationToken token) =>
            throw new InvalidOperationException("Personal uploads require metered generation.");
        public Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner,Guid operation) => throw new NotSupportedException();
    }

    private sealed class WaitingProvider(bool enabled=true):IStoryProvider
    {
        public bool Enabled { get; set; } = enabled;
        public int Calls {get;private set;}
        public bool ReadLiterature {get;private set;}
        public TaskCompletionSource Started {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Calls++;
            ReadLiterature = instruction.Contains("NUMA_LITERARY_READING_V1",StringComparison.Ordinal);
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan,cancellationToken);
            return null;
        }
    }

    private sealed class RetryProvider : IStoryProvider
    {
        public bool Enabled => true;
        public bool AllowWorld;
        public string? Anchor;
        public int VoiceCalls, WorldCalls, SectionCalls;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            string? reply = null;
            if (task==StoryTask.VoiceAnalysis) Interlocked.Increment(ref VoiceCalls);
            else if (prompt.Contains("NUMA_LITERARY_READING_V1",StringComparison.Ordinal)) reply = """{"people":[],"observations":[]}""";
            else if (prompt.Contains("STUDIO_STORY_THREADS",StringComparison.Ordinal)) reply = """{"threads":[]}""";
            else if (prompt.Contains("NUMA_WORLD_PREPARATION",StringComparison.Ordinal))
            {
                Interlocked.Increment(ref WorldCalls);
                if (AllowWorld) reply = """{"scenes":[{"scene":0,"elements":[],"reason":"The passing ferry is seen at a distance."}]}""";
            }
            else if (prompt.Contains("NUMA_WORLD_REVIEW",StringComparison.Ordinal)) reply = """{"accepted":true,"reason":""}""";
            else if (prompt.Contains("Write ONE optional",StringComparison.Ordinal))
            {
                Interlocked.Increment(ref SectionCalls);
                if (Anchor is not null) return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
                {
                    sections = new[] { new
                    {
                        chapter=1, anchor=Anchor, label="Remember the departing ferry", outcome="The ferry went on.",
                        memory="The ferry moved away.", recall="The ferry's departure came to mind.", ambience="riverbank",
                        offerIntervention=true, interventionQuote="The ferry moved away from the bank.",
                        exploration=new
                        {
                            opening=new { label="Watch the gap widen", aliases=new[] { "watch the water" }, passage="The water opened behind it." },
                            followup=new { label="Look for its wake", aliases=new[] { "find the wake" }, passage="The ripples spread toward the bank." }
                        }
                    } }
                }));
            }
            else if (prompt.Contains("NUMA_SECTION_OBSERVATION_REVIEW",StringComparison.Ordinal))
                reply = """{"sections":[{"chapter":1,"observation":true,"recall":true,"exploration":true}]}""";
            return Task.FromResult<JsonElement?>(reply==null ? null : JsonSerializer.Deserialize<JsonElement>(reply));
        }
    }
}
