using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static class TeaserDelivery
{
    public static async Task PrepareAsync(OpenRouterVideos provider, VideoJob job, string dir, CancellationToken token)
    {
        var original = Path.Combine(dir, "original.mp4");
        var temp = Path.Combine(dir, "download.tmp");
        var encoded = Path.Combine(dir, "encoding.mp4");
        try
        {
            if (!File.Exists(original))
            {
                await using (var stream = File.Create(temp)) await provider.DownloadAsync(job, stream, token);
                File.Move(temp, original);
            }
            await EncodeAsync(original, encoded, token);
            File.Move(encoded, Path.Combine(dir, "candidate.mp4"));
        }
        finally { File.Delete(temp); File.Delete(encoded); }
    }

    public static async Task EncodeAsync(string original, string encoded, CancellationToken token)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("NUMA_FFMPEG_PATH") ?? "ffmpeg")
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-nostdin", "-v", "error", "-y", "-protocol_whitelist", "file", "-f", "mov", "-i", original,
                "-map","0:v:0","-map","0:a:0","-t","29","-c:v","libx264","-pix_fmt","yuv420p","-b:v","3600k",
                "-maxrate","3900k","-bufsize","3900k","-c:a","aac","-b:a","128k","-movflags","+faststart",encoded }
        };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(4));
        using var process = Process.Start(start) ?? throw new InvalidOperationException("FFmpeg is missing.");
        try { await process.WaitForExitAsync(limit.Token); }
        finally { if (!process.HasExited) process.Kill(true); }
        if (process.ExitCode != 0 || new FileInfo(encoded).Length > BookPresentation.MediaLimit)
            throw new InvalidDataException("Expected a video with sound that fits the reader’s 16 MiB limit.");
        using var file = File.OpenRead(encoded);
        BookPresentation.CheckMedia(file, BookPresentation.Movie);
    }

    // Only the clip and its public manifest leave Studio. The normal importer validates
    // the complete package before making it available to readers.
    public static async Task ApproveAsync(VideoPlan plan, TeaserScene scene, string dir, CancellationToken token)
    {
        var source = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(scene.Photo, token)));
        if (scene.Id != plan.Scene || source != plan.SourceHash)
            throw new InvalidDataException("The original scene has changed. Review it again.");
        var bytes = await File.ReadAllBytesAsync(scene.Manifest, token);
        var manifest = JsonNode.Parse(bytes)!.AsObject();
        var edition = manifest.ContainsKey("frames");
        var frames = edition ? manifest["frames"]! :
            manifest["books"]!.AsArray().Single(b => (string?)b!["id"] == scene.BookId)!["teaser"]!;
        var frame = frames.AsArray().Single(f => (int)f!["image"]! == scene.Number)!;
        if (edition && !source.Equals((string?)frame["sha256"], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The edition photo no longer matches its manifest.");
        var candidate = Path.Combine(dir, "candidate.mp4");
        await using var file = File.OpenRead(candidate);
        BookPresentation.CheckMedia(file, BookPresentation.Movie);
        frame["videoSha256"] = Convert.ToHexString(await SHA256.HashDataAsync(file, token));
        file.Position = 0;
        var updated = JsonSerializer.SerializeToUtf8Bytes(manifest);
        if (edition) EditionTeaser.Parse(updated);
        else ShopPreviewPackage.Parse(updated);
        var name = $"scene-{scene.Number}.mp4";
        var temp = Path.Combine(dir, "export.tmp");
        try
        {
            await using (var zip = new ZipArchive(File.Create(temp), ZipArchiveMode.Create))
            {
                await using (var meta = zip.CreateEntry(Path.GetFileName(scene.Manifest)).Open())
                    await meta.WriteAsync(updated, token);
                await using var video = zip.CreateEntry(edition ? name : scene.BookId + "/" + name, CompressionLevel.NoCompression).Open();
                await file.CopyToAsync(video, token);
            }
            File.Move(temp, Path.Combine(dir, "approved.zip"), true);
        }
        finally { File.Delete(temp); }
    }
}
