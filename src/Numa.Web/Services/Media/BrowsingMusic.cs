namespace Numa.Web.Services;

// Only this deliberately installed recording belongs to the reader shell.
// The rest of the external brand folder is never exposed as a static directory.
internal sealed class BrowsingMusic(string dataRoot)
{
    internal const string Route = "/brand/browsing-music.mp3";
    private readonly string path = Path.Combine(dataRoot, "brand", "browsing-music.mp3");

    internal string? Source => Version is { } version ? $"{Route}?v={version}" : null;

    private string? Version
    {
        get
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length is 0 or > 32 * 1024 * 1024 ||
                file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                file.Directory!.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            return $"{file.LastWriteTimeUtc.Ticks:x}-{file.Length:x}";
        }
    }

    internal IResult Play(HttpContext context)
    {
        if (!SoundAssetEndpoints.IsEmbeddedPlayback(context, studio: false, allowAudio: true) ||
            Version is not { } version || context.Request.Query["v"] != version)
            return Results.NotFound();

        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(path, "audio/mpeg", enableRangeProcessing: true);
    }
}
