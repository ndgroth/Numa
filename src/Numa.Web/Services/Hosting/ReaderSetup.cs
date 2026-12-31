using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Numa.Core;
using Numa.BookStudio;

namespace Numa.Web.Services;

public static class ReaderSetup
{
    internal const string Scheme = "Numa.Reader";

    internal static async Task ValidateAccountAsync(CookieValidatePrincipalContext context, IWebHostEnvironment env)
    {
        if (!context.Principal!.HasClaim("numa.account", "true")) return;
        var http = context.HttpContext;
        var aborted = http.RequestAborted;
        var id = context.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
        try
        {
            if (!aborted.IsCancellationRequested && id is not null && AccountEndpoints.AllowsAccount(id, env) &&
                await http.RequestServices.GetRequiredService<IReadingStore>()
                    .IsAccountActiveAsync(id, ReaderSession.PasswordVersion(context.Principal), aborted))
                return;
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            // The browser left during validation. Never accept an unchecked ticket or revoke it for the next visit.
            context.RejectPrincipal();
            return;
        }

        context.RejectPrincipal();
        if (!aborted.IsCancellationRequested) await http.SignOutAsync(Scheme);
    }

    public static IServiceCollection AddNumaReader(this IServiceCollection services, IConfiguration config, IWebHostEnvironment env)
    {
        if (config.GetValue<bool>(DeviceProfiles.Setting))
            services.AddSingleton<DeviceProfiles>();
        services.AddAuthentication(Scheme).AddCookie(Scheme, opts =>
        {
            opts.Cookie.Name = env.IsEnvironment(HomeReader.EnvironmentName) ? "__Host-numa.reader" : "numa.reader";
            opts.Cookie.HttpOnly = true;
            opts.Cookie.SameSite = SameSiteMode.Lax;
            opts.Cookie.IsEssential = true;
            opts.ExpireTimeSpan = TimeSpan.FromDays(365);
            opts.Cookie.SecurePolicy = env.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            opts.Events.OnValidatePrincipal = context => ValidateAccountAsync(context, env);
        });
        services.AddAuthorization();
        services.AddCascadingAuthenticationState();
        services.AddSingleton(_ => new BookCatalog());
        services.AddReaderWorker<CatalogRefreshService>();
        services.AddSingleton(_ => new PostgresReadingStore(config["Numa:Database:ConnectionString"]
            ?? throw new InvalidOperationException("Start the local Numa PostgreSQL cluster using scripts/Start-Local.ps1, or configure Numa:Database:ConnectionString for a dedicated Numa database."), config));
        services.AddSingleton<IReadingStore>(sp => sp.GetRequiredService<PostgresReadingStore>());
        services.AddSingleton<IChapterPlanStore>(sp => sp.GetRequiredService<PostgresReadingStore>());
        services.AddSingleton<IChapterWorkStore>(sp => sp.GetRequiredService<PostgresReadingStore>());
        var chapters=new ChapterExecutionOptions(External:config.GetValue<bool>(ChapterExecutionOptions.ExternalKey));
        services.AddSingleton(chapters);
        services.AddSingleton<ChapterPlanning>();
        if (!chapters.External) services.AddReaderWorker<ChapterRecovery>();
        services.AddSingleton<ArrivalCoordinator>();
        if (ReviewWorkers.ForReader(config) is {} reviews)
        {
            services.AddSingleton(reviews);
            services.AddSingleton<IReviewLedger>(sp=>sp.GetRequiredService<PostgresReadingStore>());
            if (!reviews.SubmitOnly) services.AddReaderWorker<ReviewRecovery>();
        }
        services.AddSingleton<IAiCreditStore>(sp => sp.GetRequiredService<PostgresReadingStore>());
        services.AddSingleton(sp=>new InferenceResources(allowNvidia:env.IsDevelopment(),
            timeProvider:sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<ReadingPredictions>();
        services.AddSingleton<IPersonalPredictionStore>(sp=>sp.GetRequiredService<PostgresReadingStore>());
        services.AddSingleton<IPredictionStore>(sp=>sp.GetRequiredService<PostgresReadingStore>());
        services.AddSingleton<TrainPredictions>(Numa.Learning.PredictionTrainer.RefineAsync);
        services.AddSingleton<Numa.Intelligence.ReadingSeriesForecast>(Numa.Learning.ReadingSeries.Forecast);
        services.AddReaderWorker<PredictionRefinement>(forSignIn:true);
        services.AddSingleton<AiCreditAccess>();
        services.AddReaderWorker<ReadingRetention>();
        services.AddSingleton<IModelSettingsRepository>(sp => sp.GetRequiredService<PostgresReadingStore>());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<PasswordResetDelivery>();
        services.AddReaderWorker<PasswordResetWorker>(forSignIn: true);
        services.AddSingleton<SoundDirector>();
        services.AddSingleton(_ => new BrowsingMusic(NumaDataPaths.Root(env.ContentRootPath, config), typeof(BrowsingMusic).Assembly));
        services.AddSingleton<ReaderMediaScope>();
        services.AddReaderWorker<ReaderImages>();
        // Standalone Studio configures its database before the host starts.
        // The reader prepares both the connection and the books during startup.
        services.AddSoundLibrary(addRefinementWorker: false);
        services.AddReaderWorker<FoleyRefinement>();
        services.AddSingleton<ModelSettingsCatalog>();
        services.AddSingleton<IModelTaskSettings>(sp => sp.GetRequiredService<ModelSettingsCatalog>());
        services.AddHttpClient<IStoryProvider, OpenRouterClient>(client => client.Timeout = TimeSpan.FromSeconds(130))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect=false,UseCookies=false });
        services.AddRoutedStoryWriter(config, env.IsDevelopment());
        services.AddScoped<MenuComposer>();
        services.AddSingleton(new BookPromotions(config));
        if (env.IsDevelopment()) services.AddSingleton<IWorkerHealthSource,WorkerHealthSource>();
        services.AddScoped<ReaderLibrary>();
        services.AddScoped<ServiceOperations>();
        services.AddSingleton<ProfileEditions>(sp =>
        {
            var store = sp.GetRequiredService<PostgresReadingStore>();
            var source = sp.GetService<LinkedProfileAuthors>();
            return new(store, (IProfileAuthorStore?)source ?? store, (IProfileEstimateStore?)source ?? store,
                sp.GetService<Numa.BookStudio.LlamaProfileReader>());
        });
        services.AddSingleton<IProfileEditionSource>(sp => sp.GetRequiredService<ProfileEditions>());
        if (env.IsDevelopment() || env.IsEnvironment(HomeReader.EnvironmentName))
            services.AddSingleton(sp => new LinkedProfileAuthors(sp.GetRequiredService<PostgresReadingStore>(), config, env));
        if (env.IsDevelopment())
        {
            services.AddScoped<ChapterJumpService>();
            services.AddScoped<CharacterProfileService>();
            services.AddSingleton<IExchangeReader, Numa.BookStudio.LlamaExchangeReader>();
            services.AddSingleton<IConductReader, Numa.BookStudio.LlamaConductReader>();
        }
        services.AddScoped<SharedChapterPreparation>();
        services.AddScoped<SharedLibrary>();
        services.AddSingleton<Microsoft.AspNetCore.Identity.IPasswordHasher<string>, Microsoft.AspNetCore.Identity.PasswordHasher<string>>();
        services.AddScoped<AccountView>();
        return services;
    }

    public static void UseNumaReader(this WebApplication app)
    {
        var profiles = app.Services.GetService<DeviceProfiles>();
        var startup = app.Services.GetRequiredService<ReaderStartup>();
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            // The first document request establishes an anonymous, signed reader profile for Blazor circuits.
            if (context.User.Identity?.IsAuthenticated != true && HttpMethods.IsGet(context.Request.Method) &&
                (context.Request.Path.Value is "/" or "/profiles" or "/bookshelf" or "/_numa/session" or "/catalogue" or "/settings" or "/uploads" or "/administration" or "/credits" ||
                 context.Request.Path.StartsWithSegments("/read") || context.Request.Path.StartsWithSegments("/together")))
            {
                await DeviceProfiles.SetGuestAsync(context, profiles?.Read(context).Guest);
            }
            if (profiles is not null)
            {
                var registered = context.User.HasClaim("numa.account", "true");
                var document = HttpMethods.IsGet(context.Request.Method) && ReaderStartupExtensions.IsReaderPage(context);
                if (DeviceProfiles.IsEntry(context.Request) || !registered && document)
                {
                    await AccountEndpoints.Profiles(context, profiles).ExecuteAsync(context);
                    return;
                }
                if (registered && document && startup.Current is { Ready: false } progress)
                {
                    startup.RequestReader();
                    await ReaderStartupExtensions.ShowSplashAsync(context, progress with { Message = "Loading your library" });
                    return;
                }
                if (!registered && context.Request.Path.StartsWithSegments("/_blazor"))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }
            }
            // Only the local interactive connection gets this capability.
            // It is never issued to an account or stored in the reader cookie.
            if (context.Request.Path.StartsWithSegments("/_blazor") && ChapterJumpService.Available(context) &&
                context.User.Identity?.IsAuthenticated == true)
                context.User.AddIdentity(new ClaimsIdentity([new Claim(ChapterJumpService.LocalDeveloper, "true")]));
            await next();
        });
        app.UseAuthorization();

        // Cold starts serve the shell before authentication is available.
        // Establish the same reader cookie before connecting the circuit.
        app.MapGet("/_numa/session", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            // Older startup scripts still parse the response as JSON.
            return Results.Ok(new { });
        });
    }

    internal static async ValueTask<object?> ServeMediaAsync(EndpointFilterInvocationContext request, EndpointFilterDelegate next)
    {
        // Changing pages can discard several outstanding portraits at once.
        // Keep passing cancellation to the store, but finish abandoned requests here.
        var aborted = request.HttpContext.RequestAborted;
        try
        {
            return await next(request);
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
    }

    public static void MapNumaAssets(this WebApplication app)
    {
        var media = app.MapGroup("").AddEndpointFilter(ServeMediaAsync);
        media.MapReaderImages();
        media.MapPost("/readings/{id:guid}/sound/{revision:int}", async (Guid id, int revision, int? start, int? end, string? source,
            ReaderMediaScope scope, HttpContext ctx,
            BookCatalog catalog, IReadingStore store, [FromServices] SoundEnrichment sound, CancellationToken token) =>
        {
            var owner = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (owner is null || ctx.Request.Headers["X-Numa-Sound"] != "1") return Results.NotFound();
            try
            {
                var (row, edition) = await CurrentMediaAsync(store, catalog, owner, id, SoundFrame.ContextMomentLimit, token);
                if (row.Revision != revision) return Results.Conflict();
                var part = scope.Open(id,row.Save.State.Revision + 1,source);
                if (part < 0) return Results.Conflict();
                var frame = SoundFrame.FromReading(edition, row.Save, start, end,part);
                using var mediaWork=ctx.RequestServices.GetService<AiCreditAccess>()?.ObserveMedia(owner,row,part,start,end,token);
                ctx.Response.Headers.CacheControl = "no-store";
                return Results.Ok(await sound.PlanAsync(ctx.Request.Headers["X-Numa-Sound-Stage"].ToString(),frame,edition.Digest,
                    ctx.Request.Headers["X-Numa-Local"]=="1",() => ctx.RequestServices.GetRequiredService<IStoryProvider>(),
                    cue => edition.Book.SoundFile(cue,frame.Chapter),file => $"/readings/{id:D}/audio/{file}",token,
                    continuousAmbience: ctx.Request.Headers["X-Numa-Ambience"] == "continuous"));
            }
            catch (KeyNotFoundException) { return Results.NotFound(); }
        });

        media.MapGet("/readings/{id:guid}/audio/{name}", async (Guid id, string name, HttpContext ctx,
            IReadingStore store, BookCatalog catalog, PostgresReadingStore database, CancellationToken token) =>
        {
            var owner = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (owner is null || StoryRecording.MediaType(name) is not { } type ||
                !SoundAssetEndpoints.IsEmbeddedPlayback(ctx,studio:false)) return Results.NotFound();
            try
            {
                var book = catalog.For(await store.ReadEditionAsync(owner, id, token));
                var bytes = await book.SoundBytesAsync(name,database.BookAssetAsync,token);
                if (bytes is null) return Results.NotFound();
                ctx.Response.Headers.CacheControl = "private, no-store";
                ctx.Response.Headers.XContentTypeOptions = "nosniff";
                return Results.File(bytes,type);
            }
            catch (KeyNotFoundException) { return Results.NotFound(); }
        });

        media.MapGet("/shop-backdrops", async (ReaderLibrary library, PostgresReadingStore store, CancellationToken token) =>
        {
            var previews = await store.ShopPreviewsAsync(token);
            var listings = ShopPreviewPackage.Merge(library.Catalogue(), previews);
            return Results.Ok(BookBackdrop.From(listings).ToArray());
        });

        media.MapGet("/edition-teasers/{id}/{edition}/{index:int}/{hash}", async (string id, string edition,
            int index, string hash, BookCatalog catalog, PostgresReadingStore store, CancellationToken token) =>
        {
            var video = hash.EndsWith(".mp4", StringComparison.Ordinal);
            if (video) hash = hash[..^4];
            if (hash.Length != 64 || !catalog.Latest.Any(p => p.Book.Id == id && p.Book.Edition == edition &&
                p.Public && p.TeaserSlides.Count > 0)) return Results.NotFound();
            var bytes = await store.EditionTeaserMediaAsync(id, edition, index, hash, video, token);
            return video ? Clip(bytes) : bytes == null ? Results.NotFound() : Results.File(bytes, "image/jpeg");
        });

        static IResult Clip(byte[]? bytes) => bytes == null ? Results.NotFound() :
            Results.File(bytes, "video/mp4", enableRangeProcessing: true);

        media.MapGet("/edition-teasers/{id}/{edition}/intro/{hash}/{name}", async (string id, string edition,
            string hash, string name, BookCatalog catalog, PostgresReadingStore store, HttpContext ctx, CancellationToken token) =>
        {
            if (hash.Length != 64 || !catalog.Latest.Any(p => p.Book.Id == id && p.Book.Edition == edition &&
                p.Public && p.Teaser?.Intro?.HashFor(name)?.Equals(hash, StringComparison.OrdinalIgnoreCase) == true))
                return Results.NotFound();
            var bytes = await store.EditionTeaserTrackAsync(id, edition, name, hash, token);
            if (bytes == null) return Results.NotFound();
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(bytes, name == TeaserIntro.Subtitles ? "text/vtt; charset=utf-8" : "audio/mpeg",
                enableRangeProcessing: true);
        });

        media.MapGet("/shop-clips/{id}/{index:int}/{hash}", async (string id, int index, string hash,
            PostgresReadingStore store, CancellationToken token) =>
            Clip(await store.ShopClipAsync(id, index, hash, token)));

        media.MapGet("/shop-art/{id}/{index:int}", async (string id, int index, PostgresReadingStore store, CancellationToken token) =>
            await store.ShopArtAsync(id, index, token) is { } bytes
                ? Results.File(bytes, "image/jpeg") : Results.NotFound());

        media.MapGet("/book-covers/{bookId}/{edition}", async (string bookId, string edition, int? slide, string? preview, HttpContext ctx, BookCatalog catalog, PostgresReadingStore store) =>
        {
            try
            {
                var book = catalog.Edition(bookId, edition);
                if (!book.Public)
                {
                    if (!ctx.User.HasClaim("numa.account", "true") ||
                        !await store.CanReadUploadAsync(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier),bookId))
                        return Results.NotFound();
                    ctx.Response.Headers.CacheControl = "private, no-store";
                }
                if (preview != null)
                {
                    if (preview == "clip" && slide is int number && book.Metadata.Presentation?.Slides is { } sequence &&
                        number >= 0 && number < sequence.Count && sequence[number] is { Public: true, Video: { } clip })
                        return Clip(await book.AssetBytesAsync(clip, store.BookAssetAsync, ctx.RequestAborted));
                    if (preview == "banner" && book.Metadata.Presentation?.Banner == true && slide == null)
                        return await PictureAsync(book, BookPresentation.Landscape, store, ctx.RequestAborted);
                    var file = preview switch
                    {
                        "trailer" when book.Metadata.Presentation?.Trailer == true => BookPresentation.Movie,
                        "atmosphere" when book.Metadata.Presentation?.Atmosphere == true => BookPresentation.Audio,
                        _ => null
                    };
                    if (file is null || slide != null) return Results.NotFound();
                    var bytes = await book.AssetBytesAsync(file, store.BookAssetAsync, ctx.RequestAborted);
                    ctx.Response.Headers.XContentTypeOptions = "nosniff";
                    return bytes == null ? Results.NotFound() : Results.File(bytes,
                        file == BookPresentation.Movie ? "video/mp4" : "audio/mpeg", enableRangeProcessing: true);
                }
                var image = book.Book.Cover;
                if (slide is int index)
                {
                    if (book.Metadata.Presentation?.Slides is not { } slides || index < 0 || index >= slides.Count || !slides[index].Public)
                        return Results.NotFound();
                    image = slides[index].Image ?? image;
                }
                return await PictureAsync(book, image, store,ctx.RequestAborted);
            }
            catch (KeyNotFoundException) { return Results.NotFound(); }
        });

        media.MapGet("/together/portrait/{bookId}/{edition}/{ticket}", async (string bookId, string edition,
            string ticket, HttpContext ctx, BookCatalog catalog, PostgresReadingStore store, IDataProtectionProvider protection) =>
        {
            if (ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) is not { } owner) return Results.NotFound();
            try
            {
                var book = catalog.Edition(bookId, edition);
                var file = SharedLibrary.PortraitScope(protection, owner, book).Unprotect(ticket);
                ctx.Response.Headers.CacheControl = "private, no-store";
                return await PictureAsync(book, file, store, ctx.RequestAborted);
            }
            catch (Exception ex) when (ex is KeyNotFoundException or System.Security.Cryptography.CryptographicException)
            {
                return Results.NotFound();
            }
        });

        media.MapGet("/readings/{id:guid}/art/{name}", async (Guid id, string name, int? turn, string? source, bool? plate, ReaderMediaScope scope,
            HttpContext ctx, IReadingStore store, BookCatalog catalog, PostgresReadingStore database) =>
        {
            var owner = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (owner is null) return Results.NotFound();
            try
            {
                if (turn is < 0) return Results.NotFound();
                var token = ctx.RequestAborted;
                var first = turn is int requested ? Math.Max(0, requested - 1) : (int?)null;
                var window = await store.ReadWindowAsync(owner, id, first, 2, token);
                if (turn > window.CurrentTurn) return Results.NotFound();
                var book = catalog.For(window.Save);
                var part = scope.Open(id, (plate == true && turn is int recorded ? recorded : window.CurrentTurn) + 1, source);
                if (part < 0) return Results.NotFound();
                if (turn is int historical && historical != window.CurrentTurn)
                {
                    if (!PassageLayout.AllowsHistoricalArt(book, window, name, historical, plate == true))
                        return Results.NotFound();
                }
                else
                {
                    var row = await FullMediaAtSourceAsync(store, book, owner, id, window.Row, token);
                    if (row.Revision != window.Row.Revision || !PassageLayout.AllowsArt(book, row.Save, name,
                        turn.HasValue ? row.Save.Moments.Count - 1 : null, part, plate == true))
                        return Results.NotFound();
                }
                ctx.Response.Headers.CacheControl = "private, no-store";
                return book.Assets.ContainsKey(name) ? await PictureAsync(book, name, database,ctx.RequestAborted) : Results.NotFound();
            }
            catch (KeyNotFoundException) { return Results.NotFound(); }
        });

        media.MapGet("/readings/{id:guid}/export", async (Guid id, HttpContext ctx, IReadingStore store) =>
        {
            ctx.Response.Headers.CacheControl = "private, no-store";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            var owner = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (owner is null) return Results.NotFound();
            try
            {
                var save = (await store.GetAsync(owner, id, null, ctx.RequestAborted)).Save;
                return Results.File(Encoding.UTF8.GetBytes(ReaderLibrary.Export(save)), "text/markdown; charset=utf-8",
                    $"{save.State.BookId}-{id:N}.md");
            }
            catch (KeyNotFoundException) { return Results.NotFound(); }
        });
    }

    internal static async Task<(StoredRun Row, PublishedBook Book)> CurrentMediaAsync(IReadingStore store, BookCatalog catalog,
        string owner, Guid id, int count, CancellationToken token)
    {
        var window = await store.ReadWindowAsync(owner, id, null, count, token);
        var book = catalog.For(window.Save);
        var row = await FullMediaAtSourceAsync(store, book, owner, id, window.Row, token);
        return (row, row.Revision == window.Row.Revision ? book : catalog.For(row.Save));
    }

    private static async Task<StoredRun> FullMediaAtSourceAsync(IReadingStore store, PublishedBook book, string owner, Guid id,
        StoredRun row, CancellationToken token)
    {
        var save = row.Save;
        // A source marker may be gated by a visit on any earlier turn.
        // Keep the full eligibility check when determining its visible window.
        if (save.State.Turns.Count == save.State.Revision || save.Moments[^1].Detour is not null ||
            book.Scene(save.State.SceneId).Interventions.Count == 0) return row;
        return await store.GetAsync(owner, id, null, token);
    }

    private static async Task<IResult> PictureAsync(PublishedBook book, string name, PostgresReadingStore store,CancellationToken token)
    {
        var bytes = await book.AssetBytesAsync(name,store.BookAssetAsync,token);
        if (bytes is null) return Results.NotFound();
        new FileExtensionContentTypeProvider().TryGetContentType(name, out var type);
        return Results.File(bytes, type ?? "application/octet-stream");
    }

}
