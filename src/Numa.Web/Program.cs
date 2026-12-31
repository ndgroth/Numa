using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using Numa.BookStudio;
using Numa.Web.Components;
using Numa.Foley;
using Numa.Web.Services;

if (args is ["--chapter-worker", .. var workerArguments])
    return await ChapterWorkerHost.RunAsync(workerArguments);
if (args is ["--review-worker", .. var reviewArguments])
    return await ChapterWorkerHost.RunAsync(reviewArguments,reviews:true);

// Authoring speech runs entirely offline, before starting the host or opening
// the catalogue. It never needs a database connection or a provider key.
if (args is ["--prepare-speech", .. var speechArguments])
{
    using var cancellation = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
    var root = NumaLocalConnection.SolutionRoot(AppContext.BaseDirectory);
    return await SpeechPreparation.RunAsync(root, NumaDataPaths.Local(root, "reading-voices"), speechArguments, cancellation.Token);
}

var checkDeployment = args.FirstOrDefault() == "--check-deployment";
if (checkDeployment && args.Skip(1).Any(option => option is not ("--replicas" or "--sales")))
{
    Console.Error.WriteLine("Usage: Numa.Web --check-deployment [--replicas] [--sales]");
    return 2;
}
var builder = WebApplication.CreateBuilder(checkDeployment ? [] : args);
var command = args.FirstOrDefault() is "--create-administrator" or "--import-edition-teaser" or "--import-project-teasers" or "--import-shop-previews" or "--import-books" or "--store-editorial" or "--publish-book" or "--refresh-package" or "--apply-sound-sheet" or "--append-sound-sheet" or "--prepare-foley" or "--cast-foley" or "--apply-reader-media";
command |= args.FirstOrDefault() is "--save-profile-estimates" or "--profile-survey";
command |= args.FirstOrDefault() is "--prediction-status" or "--prediction-rollback";
command |= args.FirstOrDefault() is "--install-soundscapes" or "--sound-gaps";
if (checkDeployment || builder.Environment.IsProduction())
{
    var findings = command
        ? PostgresReadingStore.ProductionConfigurationProblems(builder.Configuration["Numa:Database:ConnectionString"])
        : ReaderHosting.Problems(builder.Configuration, builder.Environment, args.Contains("--replicas"), args.Contains("--sales"));
    foreach (var problem in findings) Console.Error.WriteLine(problem);
    if (findings.Count > 0) return 1;
    if (checkDeployment)
    {
        Console.WriteLine("Production reader configuration passed the static checks.");
        return 0;
    }
}
using var journal = !command && builder.Environment.IsDevelopment() &&
    builder.Configuration["Numa:Diagnostics:Directory"] is { Length: > 0 } directory
    ? new ReadingJournalLog(directory) : null;
try
{
    journal?.Write("host-start", new { });
    await RunReaderAsync(args, builder, journal, command);
}
catch (Exception error)
{
    journal?.Write("host-error", ReadingJournalLog.Describe(error));
    throw;
}
return Environment.ExitCode;

static async Task RunReaderAsync(string[] args, WebApplicationBuilder builder, ReadingJournalLog? journal, bool maintenance)
{
    if (journal is not null)
    {
        builder.Services.AddSingleton(journal);
        builder.Logging.AddProvider(journal);
    }
    if (!maintenance)
    {
        builder.ConfigureReaderHost();
        LocalReaderLifetime.Register(builder);
    }
    builder.Services.AddSingleton<ReaderStartup>();
    if (maintenance)
        await LocalDevelopmentDatabase.ConfigureAsync(builder.Configuration, builder.Environment);
    else
        builder.Services.AddHostedService(sp => sp.GetRequiredService<ReaderStartup>());
    builder.Services.AddRazorComponents().AddInteractiveServerComponents();
    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = (context, _) =>
        {
            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                context.HttpContext.Response.Headers.RetryAfter =
                    Math.Ceiling(retry.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return ValueTask.CompletedTask;
        };
        options.AddPolicy("account", context =>
            System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(15), QueueLimit = 0 }));
        options.AddPolicy("feedback", context =>
            System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 8, Window = TimeSpan.FromMinutes(15), QueueLimit = 0 }));
        options.AddFixedWindowLimiter("reading-diagnostics", options =>
        {
            options.PermitLimit = 120;
            options.Window = TimeSpan.FromMinutes(1);
            options.QueueLimit = 0;
        });
    });
    builder.Services.AddNumaReader(builder.Configuration, builder.Environment);
    builder.Services.AddPersonalBookProcessing();
    builder.Services.AddAuthorStudio();
    builder.Services.AddScoped<UploadService>();
    builder.Services.AddHttpClient(nameof(BookDownloads), client => client.DefaultRequestHeaders.UserAgent.ParseAdd("Numa/1.0 (book catalogue)"))
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    builder.Services.AddSingleton<BookDownloads>();
    builder.Services.AddSingleton<GutenbergCatalogue>();
    builder.Services.AddSingleton<InternetArchiveCatalogue>();
    builder.Services.AddSingleton<FreeBookCatalogue>();
    builder.Services.AddSingleton<StripeMarketplace>();
    if (builder.Configuration.GetValue("Numa:Uploads:WorkerEnabled", true))
        builder.Services.AddReaderWorker<UploadProcessor>();
    builder.Services.AddReaderWorker<FeedbackMailWorker>();

    var app = builder.Build();
    if (maintenance)
    {
        await using (app)
            await RunMaintenanceAsync(app, args);
        return;
    }

    app.UseReaderHost();
    app.Use(BrowsingMusic.ServeAsync);
    if (!app.Environment.IsDevelopment())
    {
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/_design"))
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            else
                await next(context);
        });
    }
    app.UseApplicationImages();
    app.UseReaderStartup();
    if (journal is not null)
    {
        app.UseReadingDiagnostics();
        app.MapReadingDiagnostics(journal);
        app.Lifetime.ApplicationStopping.Register(() => journal.Write("host-stop", new { }));
    }
    app.UseNumaReader();
    app.UseAuthorStudio();
    app.UseRateLimiter();
    app.UseAntiforgery();
    app.MapStaticAssets().ShortCircuit();
    app.MapNumaAssets();
    app.MapSoundLibrary();
    app.MapAccountEndpoints();
    app.MapPersonalUploads();
    app.MapPayments();
    app.MapExperienceFeedback();
    app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
    if (app.Environment.IsDevelopment() && OperatingSystem.IsWindows() && app.Configuration.GetValue<bool>("Numa:OpenBookshelf"))
        app.Lifetime.ApplicationStarted.Register(() => app.OpenLocalBookshelf());
    await app.RunAsync();
}

static async Task RunMaintenanceAsync(WebApplication app, string[] args)
{
    var store = app.Services.GetRequiredService<PostgresReadingStore>();
    if (args.FirstOrDefault() is "--prediction-status" or "--prediction-rollback")
    {
        var stop=app.Lifetime.ApplicationStopping;
        if (args is ["--prediction-rollback",var release] && Guid.TryParse(release,out var id))
        {
            if (!await store.RollbackPredictionsAsync(id,stop))
                throw new InvalidOperationException("The active prediction version changed. Check --prediction-status.");
        }
        else if (args is not ["--prediction-status"])
            throw new ArgumentException("Use --prediction-status or --prediction-rollback <active model id>.");
        var current=await store.PredictionsAsync(stop);
        Console.WriteLine($"Active model {current.Id?.ToString()??"built-in"} · Previous {current.Previous?.ToString()??"built-in"} · Evaluated through {current.TrainedThrough} of {current.Latest} batches.");
        return;
    }
    if (args is ["--create-administrator", var email])
    {
        await AdministratorSetup.CreateAsync(app.Services,app.Environment,email);
        return;
    }
    await store.InitializeCatalogAsync();
    var foley=app.Services.GetRequiredService<FoleyImporter>();
    var token=app.Lifetime.ApplicationStopping;
    if (args is ["--install-soundscapes",var manifest])
    {
        var installed=await store.InstallSoundscapesAsync(manifest,token);
        Console.WriteLine($"Installed {installed} additional soundscape recordings.");
        return;
    }
    if (args is ["--sound-gaps",var soundBook,var reportFile])
    {
        var library=new BookCatalog();
        library.Replace(await store.LoadTitleAsync(soundBook,token:token),token);
        var report=await foley.AuditAsync(library.Current(soundBook),token);
        await using var file=new FileStream(Path.GetFullPath(reportFile),FileMode.CreateNew,FileAccess.Write,
            FileShare.None,81920,useAsync:true);
        await System.Text.Json.JsonSerializer.SerializeAsync(file,report,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web){WriteIndented=true},token);
        Console.WriteLine(report.Summary);
        return;
    }
    if (args is ["--profile-survey", var surveyBook, var reportPath, .. var journals])
    {
        if (!app.Environment.IsDevelopment() ||
            string.IsNullOrWhiteSpace(app.Configuration[$"Numa:Studio:ProfileSources:{surveyBook}"]))
            throw new InvalidOperationException("Choose a local development title with a linked profile source.");
        var catalog = new BookCatalog();
        catalog.Replace(await store.LoadTitleAsync(surveyBook, token:token), token);
        await ProfileSurvey.RunAsync(catalog.Current(surveyBook), app.Services.GetRequiredService<ProfileEditions>(),
            app.Services.GetRequiredService<LinkedProfileAuthors>(), Path.GetFullPath(reportPath), journals, token);
        return;
    }
    if (args is ["--save-profile-estimates", var profileId])
    {
        if (!app.Environment.IsDevelopment() ||
            string.IsNullOrWhiteSpace(app.Configuration[$"Numa:Studio:ProfileSources:{profileId}"]))
            throw new InvalidOperationException("Choose a local development title with a linked profile source.");
        var catalog = new BookCatalog();
        catalog.Replace(await store.LoadTitleAsync(profileId, token: token), token);
        var edition = (await app.Services.GetRequiredService<ProfileEditions>()
            .OpenAsync(catalog.Current(profileId), token)).Edition;
        var source = app.Services.GetRequiredService<LinkedProfileAuthors>();
        await ProfileEstimateImport.SaveAsync(edition, store, source,
            app.Services.GetRequiredService<LlamaProfileReader>(), token);
        return;
    }
    if (args is ["--apply-reader-media",var mediaPath])
    {
        await store.ApplyReaderMediaAsync(Path.GetFullPath(mediaPath),token);
        Console.WriteLine("Verified and applied reader artwork to the selected published edition.");
        return;
    }
    if (args is ["--cast-foley",var castTitle,var input,var destination,var engine] && engine is "local" or "elevenlabs")
    {
        var catalog=new BookCatalog();
        catalog.Replace(await store.LoadTitleAsync(castTitle,token:token),token);
        var casting=app.Services.GetRequiredService<FoleyCasting>();
        var count=await casting.PrepareAsync(catalog.Current(castTitle),Path.GetFullPath(input),Path.GetFullPath(destination),
            engine=="elevenlabs",token);
        Console.WriteLine($"Prepared {count} cast performances for {castTitle} using {engine}.");
        return;
    }
    if (args is ["--prepare-foley",var title,..var options] &&
        options is [] or ["--preview"] or ["--preview",_] or ["--library-only"])
    {
        var catalog=new BookCatalog();
        catalog.Replace(await store.LoadTitleAsync(title,token:token),token);
        var book=catalog.Current(title);
        var plan=await foley.PlanAsync(book,options.Length==0,token);
        if (plan.GapReport is {} soundGaps) Console.WriteLine(soundGaps.Summary);
        var preview=options is ["--preview",..];
        var count=preview ? plan.Additions.Count : await foley.SaveAsync(book,plan,token);
        Console.WriteLine($"{title} {book.Book.Edition} · {book.Book.Scenes.Count} scenes · {plan.Preserved.Count} retained · " +
            $"{count} {(preview ? "proposed" : "added")} · {plan.Reused} library matches · {plan.Rendered} new takes · {plan.Fallbacks} local fallbacks");
        foreach (var missing in plan.Missing) Console.WriteLine($"Unfilled · {missing}");
        if (options is ["--preview",var output])
        {
            var sheet=new SoundPerformanceSheet(1,title,book.Book.Edition,book.Digest,[..plan.Preserved,..plan.Additions]);
            if(sheet.Events.Length>0) sheet.Validate(book);
            await using var file=new FileStream(Path.GetFullPath(output),FileMode.CreateNew,FileAccess.Write,FileShare.None,
                81920,useAsync:true);
            await System.Text.Json.JsonSerializer.SerializeAsync(file,sheet,System.Text.Json.JsonSerializerOptions.Web,token);
        }
        if (plan.SemanticQueries > 0)
            Console.WriteLine($"Semantic search returned candidates for {plan.SemanticQueries} descriptions and matched {plan.SemanticMatches} placements.");
        if (plan.PartialLibrary) Console.WriteLine("The library search was bounded. Paid preparation was skipped.");
        return;
    }
    if (args is ["--append-sound-sheet",var additions])
    {
        var sheet=await SoundPerformanceSheet.ReadAsync(Path.GetFullPath(additions),token);
        var catalog=new BookCatalog();
        catalog.Replace(await store.LoadTitleAsync(sheet.BookId,token:token),token);
        var book=catalog.Current(sheet.BookId);
        sheet.Validate(book);
        var count=await store.AppendAsync(book,sheet.Events,token);
        Console.WriteLine($"Added {count} of {sheet.Events.Length} sound events to {sheet.BookId} {sheet.Edition}.");
        return;
    }
    if (args is ["--apply-sound-sheet", var path,.. var comparison] && comparison is [] or ["--expect",_])
    {
        var sheet = await SoundPerformanceSheet.ReadAsync(Path.GetFullPath(path),token);
        var expected=comparison is ["--expect",var before] ? await SoundPerformanceSheet.ReadAsync(Path.GetFullPath(before),token) : null;
        await store.SavePerformancesAsync(sheet,token,expected);
        Console.WriteLine($"Applied {sheet.Events.Length} sound events to {sheet.BookId} {sheet.Edition}.");
        return;
    }
    if (args is ["--refresh-package", var bookId])
    {
        await store.RefreshDevelopmentPackageAsync(bookId);
        Console.WriteLine("Verified the active development package against the published edition.");
        return;
    }
    if (args is ["--import-project-teasers", var projectFolder])
    {
        var sequence = await ProjectTeasers.AttachAsync(Path.GetFullPath(projectFolder), store, token);
        Console.WriteLine($"Saved {sequence.Frames.Length} Shop scenes and " +
            $"{sequence.Frames.Count(f => f.VideoSha256 != null)} videos for {sequence.BookId}.");
        return;
    }
    if (args is ["--import-edition-teaser", var teaserFolder])
    {
        await store.ImportEditionTeaserAsync(Path.GetFullPath(teaserFolder), token);
        Console.WriteLine("Saved the public teaser for the matching edition.");
        return;
    }
    if (args is ["--import-shop-previews", var folder])
    {
        var count = await store.ImportShopPreviewsAsync(Path.GetFullPath(folder), token);
        Console.WriteLine($"Saved {count} locked shop previews.");
        return;
    }
    if (args is ["--import-books", var packages])
    {
        await store.ImportCatalogAsync(Path.GetFullPath(packages),prepare:foley.PublishedAsync);
        Console.WriteLine("Book packages imported into the Numa database.");
        return;
    }
    if (args is ["--store-editorial", var editionFolder, var sourceRoot])
    {
        await store.ImportEditorialAsync(Path.GetFullPath(editionFolder),Path.GetFullPath(sourceRoot));
        Console.WriteLine("Editorial source snapshot stored in the Numa database.");
        return;
    }
    if (args.Length == 2 && args[0] == "--publish-book")
    {
        await store.PublishEditionAsync(Path.GetFullPath(args[1]),prepare:foley.PublishedAsync);
        Console.WriteLine("Book edition published to the Numa database.");
        return;
    }
    throw new ArgumentException("Invalid arguments for the requested reader command.");
}
