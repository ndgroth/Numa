using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace Numa.Web.Services;

public sealed class ReaderImages(PostgresReadingStore store, IServiceScopeFactory scopes, IModelTaskSettings models,
    IConfiguration config,IWebHostEnvironment environment, ILogger<ReaderImages> log) : BackgroundService
{
    private sealed record Job(string Key, byte[] Hash, PublishedBook Book, ReaderImagePlan Plan, string ApiKey,
        Guid Reading, int Turn, long Enqueued);
    private readonly Channel<Job> jobs = Channel.CreateBounded<Job>(12);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte> active = new();
    private readonly MemoryCache failures = new(new MemoryCacheOptions { SizeLimit = 256 });

    internal async Task<ImageProgress> ResolveAsync(string owner, PublishedBook book, ReaderImagePlan plan,
        Guid reading, int turn, CancellationToken token)
    {
        // The illustration belongs to an edition, a reader, and the disclosed
        // action. Replay keeps it even if the configured model is later changed.
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { format="numa-reader-illustration-v1", owner, book.Digest, plan }));
        var key = Convert.ToHexString(hash);
        if (active.ContainsKey(key)) return new(key,true);
        if (await store.HasGeneratedImageAsync(hash,token)) return new(key,false);
        var enabled = config.GetValue<bool?>("Numa:Ai:Tasks:Image:ReaderEnabled") ??
            (environment.IsDevelopment() && config.GetValue<bool>("Numa:Ai:Enabled"));
        var apiKey = config["Numa:Ai:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
        if (failures.TryGetValue(key,out _)) return new(null,false);
        if (!enabled || string.IsNullOrWhiteSpace(apiKey)) return new(null,false,UseAuthored:true);
        if (!active.TryAdd(key,0) || jobs.Writer.TryWrite(new(key,hash,book,plan,apiKey,reading,turn,
            System.Diagnostics.Stopwatch.GetTimestamp()))) return new(key,true);
        active.TryRemove(key,out _);
        return new(null,true);
    }

    internal bool Pending(byte[] hash) => active.ContainsKey(Convert.ToHexString(hash));
    internal bool Failed(byte[] hash) => failures.TryGetValue(Convert.ToHexString(hash),out _);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var stop = stoppingToken.Register(() => jobs.Writer.TryComplete());
        await Task.WhenAll(ConsumeAsync(stoppingToken), ConsumeAsync(stoppingToken));
    }

    private async Task ConsumeAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in jobs.Reader.ReadAllAsync())
        {
            if (stoppingToken.IsCancellationRequested) break;
            using var activity = StoryMetrics.Start("reader-image")?.SetTag("reading", job.Reading).SetTag("turn", job.Turn)
                .SetTag("queueMs", System.Diagnostics.Stopwatch.GetElapsedTime(job.Enqueued).TotalMilliseconds);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            try { await store.GetOrCreateImageAsync(job.Hash,ct => GenerateAsync(job,ct),timeout.Token); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                StoryMetrics.Fail(activity, ex);
                failures.Set(job.Key,true,new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(TimeSpan.FromMinutes(2)));
                log.LogWarning("A reader illustration could not be prepared ({ErrorType}).",ex.GetType().Name);
            }
            finally { active.TryRemove(job.Key,out _); }
        }
    }

    private async Task<CandidateImage> GenerateAsync(Job job,CancellationToken token)
    {
        IReadOnlyList<byte[]> references = [];
        if (job.Plan.Reference is { } file)
        {
            var bytes = await job.Book.AssetBytesAsync(file,store.BookAssetAsync,token)
                ?? throw new InvalidDataException("The illustration reference is unavailable.");
            OpenRouterImages.ValidateReference(bytes,file.EndsWith(".png",StringComparison.OrdinalIgnoreCase)
                ? "image/png" : "image/jpeg");
            references = [bytes];
        }
        using var scope = scopes.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<OpenRouterImages>();
        var model = await models.GetAsync(StoryTask.Image,token);
        return await provider.GenerateReaderAsync(model,job.ApiKey,job.Plan,references,token);
    }

    public override void Dispose()
    {
        jobs.Writer.TryComplete();
        base.Dispose();
        failures.Dispose();
    }

    internal sealed record ImageProgress(string? Key,bool Pending,bool UseAuthored = false);
}

internal static class ReaderImageEndpoints
{
    internal static void MapReaderImages(this IEndpointRouteBuilder app)
    {
        app.MapGet("/readings/{id:guid}/media/{turn:int}/image", async (Guid id,int turn,string? source,HttpContext ctx,
            IReadingStore store, BookCatalog catalog, ReaderMediaScope scope, [FromServices] ReaderImages images,
            IDataProtectionProvider protection,CancellationToken token) =>
        {
            var owner = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (owner is null || ctx.Request.Headers["X-Numa-Image"] != "1") return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, no-store";
            try
            {
                var (row, book) = await ReaderSetup.CurrentMediaAsync(store, catalog, owner, id, 2, token);
                var reading = row.Save;
                if (turn != reading.State.Revision) return Results.Conflict();
                var part = scope.Open(id,reading.State.Revision+1,source);
                var plan = ReaderImagePlan.For(book,reading,part);
                if (plan is null) return Authored(ctx);
                var state = await images.ResolveAsync(owner,book,plan,id,turn,token);
                if (state.UseAuthored) return Authored(ctx);
                if (state.Key is { } key)
                {
                    var ticket = Ticket(protection,owner,id).Protect(key,TimeSpan.FromHours(2));
                    if (!state.Pending) return Ready(id,ticket);
                    ctx.Response.Headers.Location = $"/readings/{id:D}/media/image-status?ticket={Uri.EscapeDataString(ticket)}";
                }
                return state.Pending ? Results.StatusCode(StatusCodes.Status202Accepted) : Results.NoContent();
            }
            catch (KeyNotFoundException) { return Results.NotFound(); }
        });

        app.MapGet("/readings/{id:guid}/media/image-status", async (Guid id,string ticket,HttpContext ctx,
            IDataProtectionProvider protection, [FromServices] ReaderImages images,PostgresReadingStore store,CancellationToken token) =>
        {
            if (OpenTicket(ctx,protection,id,ticket) is not { } access) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, no-store";
            if (images.Pending(access.Hash)) return Results.StatusCode(StatusCodes.Status202Accepted);
            if (await store.HasGeneratedImageAsync(access.Hash,token)) return Ready(id,ticket);
            return images.Failed(access.Hash) ? Results.NoContent() : Results.StatusCode(StatusCodes.Status202Accepted);
        });

        app.MapGet("/readings/{id:guid}/media/image", async (Guid id,string ticket,HttpContext ctx,
            IDataProtectionProvider protection, PostgresReadingStore store,CancellationToken token) =>
        {
            if (OpenTicket(ctx,protection,id,ticket) is not { } access) return Results.NotFound();
            var image = await store.GeneratedReadingImageAsync(access.Owner, id, access.Hash, token);
            if (image is null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, no-store";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(image.Bytes,image.Extension == ".png" ? "image/png" : "image/jpeg");
        });
    }

    // An empty result after an attempted render keeps the reader's last picture.
    // Only an intentional skip should restore the edition's current plate.
    private static IResult Authored(HttpContext ctx)
    {
        ctx.Response.Headers["X-Numa-Image"] = "authored";
        return Results.NoContent();
    }

    private static IResult Ready(Guid id,string ticket) =>
        Results.Ok(new { url = $"/readings/{id:D}/media/image?ticket={Uri.EscapeDataString(ticket)}" });

    private static (string Owner, byte[] Hash)? OpenTicket(HttpContext ctx,IDataProtectionProvider protection,Guid id,string ticket)
    {
        var owner = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (owner is null || ticket.Length > 512) return null;
        try { return (owner, Convert.FromHexString(Ticket(protection,owner,id).Unprotect(ticket))); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return null; }
    }

    private static ITimeLimitedDataProtector Ticket(IDataProtectionProvider protection,string owner,Guid id) =>
        protection.CreateProtector("Numa.ReaderIllustration.v1",owner,id.ToString("N")).ToTimeLimitedDataProtector();
}
