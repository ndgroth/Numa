using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class TeaserVideoChecks
{
    private static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Teaser video regression.");
    }

    public static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-video-check-");
        try
        {
            var folder = temp.CreateSubdirectory("shop-previews/fixture");
            var workspace = new TeaserWorkspace(temp.FullName);
            var token = CancellationToken.None;
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(png));
            var teaser = new EditionTeaser(1,"sample","1.0",hash,
                Enumerable.Range(1,8).Select(n => new EditionTeaser.Frame(n,"Local comparison only",hash)).ToArray());
            await TeaserWorkspace.SaveAsync(Path.Combine(folder.FullName,"teaser.json"),teaser,token);
            var scene = (await workspace.ScenesAsync(token))[0];
            await File.WriteAllBytesAsync(scene.Photo, png);
            var fields = new Dictionary<string,StringValues> { ["model"] = TeaserModel.Options[0].Key, ["direction"] = "Hold the shot." };
            var files = new FormFileCollection();
            for (int i = 0; i < VideoPlan.Count; i++)
            {
                fields[$"role{i}"] = $"Detail {i}";
                fields[$"prompt{i}"] = "Private notes";
                var stream = new MemoryStream([..png,(byte)i]);
                files.Add(new FormFile(stream,0,stream.Length,$"image{i}","test.png"));
            }
            var plan = await workspace.DraftAsync(scene,new FormCollection(fields,files),token);
            Require(plan.Complete && !plan.Prompt.Contains("Private") && plan.Prompt.Contains("@Image20 Detail 19"));
            var config = new ConfigurationManager { ["Numa:Ai:ApiKey"] = "fixture-only" };
            var stub = new Stub();
            using var client = new HttpClient(stub);
            var provider = new OpenRouterVideos(client, config);
            var page = new TeaserVideosModel(workspace,provider);
            Require(await page.OnPostJobAsync(plan.Id,"submit",true,token) is StatusCodeResult { StatusCode:403 });
            config["Numa:Studio:TeaserVideos:Enabled"] = "true";
            Require(await page.OnPostJobAsync(plan.Id,"submit",false,token) is StatusCodeResult { StatusCode:403 });
            Require(stub.Calls == 0);
            Require(await page.OnPostJobAsync(plan.Id,"submit",true,token) is RedirectToPageResult);
            Require(await page.OnPostJobAsync(plan.Id,"submit",true,token) is ObjectResult { StatusCode:409 });
            Require(stub.PaidRequests == 1);
            Require(await page.OnPostJobAsync(plan.Id,"refresh",false,token) is RedirectToPageResult);
            var dir = workspace.DirectoryFor(plan.Id);
            var job = await TeaserWorkspace.ReadAsync<VideoJob>(Path.Combine(dir,"job.json"),token);
            Require(job.Progress == 51);
            using var memory = new MemoryStream();
            await provider.DownloadAsync(job with { Status = "completed" },memory,token);
            await File.WriteAllBytesAsync(Path.Combine(dir,"candidate.mp4"),memory.ToArray());
            Require(await page.OnPostJobAsync(plan.Id,"approve",true,token) is RedirectToPageResult);
            using var zip = ZipFile.OpenRead(Path.Combine(dir,"approved.zip"));
            Require(zip.Entries.Count == 2 && zip.GetEntry("scene-1.mp4") != null);
            using var reader = new StreamReader(zip.GetEntry("teaser.json")!.Open());
            var exported = EditionTeaser.Parse(System.Text.Encoding.UTF8.GetBytes(await reader.ReadToEndAsync()));
            Require(exported.Frames[0].VideoSha256?.Length == 64 && exported.Frames[1].VideoSha256 == null);
            Require(EditionTeaser.Parse(await File.ReadAllBytesAsync(scene.Manifest)).Frames[0].VideoSha256 == null);
            Console.WriteLine("Passed offline video submission, privacy, polling, duplicate prevention and export.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Stub : HttpMessageHandler
    {
        public int Calls, PaidRequests;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            Require(request.Headers.Authorization?.Parameter == "fixture-only");
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post)
            {
                PaidRequests++;
                var body = await request.Content!.ReadAsStringAsync(token);
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                Require(path == "/api/v1/videos" && !body.Contains("Private") && !body.Contains("Local comparison"));
                Require(root.GetProperty("generate_audio").GetBoolean() && root.GetProperty("duration").GetInt32() == 29);
                Require(root.GetProperty("input_references").GetArrayLength() == 20 && !root.TryGetProperty("frame_images",out _));
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = path switch
            {
                "/api/v1/videos/models" => JsonContent.Create(new { data = new[] { new { id = "meta/muse-video-2",
                    supported_durations = new[] { 29 }, supported_resolutions = new[] { "720p" }, generate_audio = true,
                    pricing_skus = new { video_output_seconds_720p = "0.08" } } } }),
                "/api/v1/credits" => JsonContent.Create(new { data = new { total_credits = 5, total_usage = 1 } }),
                "/api/v1/videos" => JsonContent.Create(new { id = "job-1", status = "pending", polling_url = "https://eu.openrouter.ai/api/v1/videos/job-1" }),
                "/api/v1/videos/job-1" => JsonContent.Create(new { status = "in_progress", progress = 51 }),
                "/api/v1/videos/job-1/content" => new ByteArrayContent("0000ftypisom"u8.ToArray()),
                _ => throw new InvalidOperationException("Unexpected API route.")
            }};
        }
    }
}
