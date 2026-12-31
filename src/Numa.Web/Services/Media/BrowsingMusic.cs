namespace Numa.Web.Services;

// Only this deliberately installed recording belongs to the reader shell.
// The rest of the external brand folder is never exposed as a static directory.
internal sealed class BrowsingMusic(string dataRoot, System.Reflection.Assembly? bundle = null)
{
    internal const string Route = "/brand/browsing-music.mp3";
    private const string Resource = "Numa.BrowsingMusic.mp3";
    private readonly string path = Path.Combine(dataRoot, "brand", "browsing-music.mp3");
    private readonly string? bundledVersion = bundle?.GetManifestResourceInfo(Resource) is not null
        ? bundle.ManifestModule.ModuleVersionId.ToString("N") : null;

    internal string? Source => Version is { } version ? $"{Route}?v={version}" : null;

    internal static bool IsBrowsing(string path) => path.TrimEnd('/').ToLowerInvariant()
        is "" or "/bookshelf" or "/catalogue" or "/settings" or "/uploads" or "/credits" ||
        path.StartsWith("/together/start/", StringComparison.OrdinalIgnoreCase);

    internal static string? ForPage(HttpContext context)
    {
        var path = context.Request.Path;
        if (!IsBrowsing(path.Value ?? "") && path != "/profiles" && !path.StartsWithSegments("/account"))
            return null;
        return context.RequestServices.GetService<BrowsingMusic>()?.Source;
    }

    private string? Version
    {
        get
        {
            if (bundledVersion is not null) return bundledVersion;
            var file = new FileInfo(path);
            if (!file.Exists || file.Length is 0 or > 32 * 1024 * 1024 ||
                file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                file.Directory!.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            return $"{file.LastWriteTimeUtc.Ticks:x}-{file.Length:x}";
        }
    }

    // The splash and profile picker precede both database startup and sign-in.
    // The host has already checked the device ticket on a paired home reader.
    internal static Task ServeAsync(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        if (request.Path != Route) return next(context);
        var headers = request.Headers;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) ||
            headers["Sec-Fetch-Site"] != "same-origin" || headers["Sec-Fetch-Dest"] != "audio" ||
            headers.ContainsKey("Origin") && headers.Origin != $"{request.Scheme}://{request.Host}")
            return Results.NotFound().ExecuteAsync(context);

        var music = context.RequestServices.GetRequiredService<BrowsingMusic>();
        if (music.Version is not { } version || request.Query["v"] != version)
            return Results.NotFound().ExecuteAsync(context);

        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return music.Play().ExecuteAsync(context);
    }

    private IResult Play() => bundledVersion is not null
        ? Results.Stream(bundle!.GetManifestResourceStream(Resource)!, "audio/mpeg", enableRangeProcessing: true)
        : Results.File(path, "audio/mpeg", enableRangeProcessing: true);
}
