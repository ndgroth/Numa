using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

public sealed record TeaserModel(string Id, string Name, string Resolution, int MaxImages, decimal Estimate)
{
    public const int Seconds = 29;
    // Snapshot for offline planning. Recheck the live rate before every paid submission.
    public static IReadOnlyList<TeaserModel> Options { get; } = [
        new("meta/muse-video-2", "Muse Video 2", "720p", 20, 2.32m),
        new("alibaba/happywan", "HappyWan", "720p", 50, 2.90m),
        new("alibaba/happywan", "HappyWan", "1080p", 50, 5.80m),
        new("alibaba/happywan-prime", "HappyWan Prime", "1080p", 50, 8.12m),
        new("bytedance/seedance-2.5", "Seedance 2.5", "720p", 50, 6.71m),
        new("bytedance/seedance-2.5", "Seedance 2.5", "1080p", 50, 16.49m)
    ];
    public string Key => Id + "/" + Resolution;
}

public sealed record VideoJob(string Id, string Status, string PollingUrl, double? Progress = null);

public sealed class OpenRouterVideos(HttpClient client, IConfiguration config)
{
    private const string Api = "https://openrouter.ai/api/v1/";
    private readonly string? key = config["Numa:Ai:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
    public bool Enabled => config.GetValue<bool>("Numa:Studio:TeaserVideos:Enabled") &&
        config.GetValue("Numa:Ai:Enabled", true) && !string.IsNullOrWhiteSpace(key);

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("OpenRouter credentials are missing.");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
        var response = await client.SendAsync(request, token);
        if (response.IsSuccessStatusCode) return response;
        response.Dispose();
        throw new HttpRequestException($"OpenRouter returned HTTP {(int)response.StatusCode}.");
    }

    private async Task<JsonDocument> ReadAsync(string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await SendAsync(request, token);
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
    }

    public async Task<decimal> BalanceAsync(CancellationToken token)
    {
        using var doc = await ReadAsync(Api + "credits", token);
        var data = doc.RootElement.GetProperty("data");
        return data.GetProperty("total_credits").GetDecimal() - data.GetProperty("total_usage").GetDecimal();
    }

    public async Task CheckPriceAsync(TeaserModel model, CancellationToken token)
    {
        if (!Enabled || !TeaserModel.Options.Contains(model))
            throw new InvalidOperationException("Video generation is disabled or this model is unavailable.");
        using var doc = await ReadAsync(Api + "videos/models", token);
        var item = doc.RootElement.GetProperty("data").EnumerateArray().Single(m => m.GetProperty("id").GetString() == model.Id);
        if (!item.GetProperty("supported_durations").EnumerateArray().Any(v => v.GetInt32() == TeaserModel.Seconds)
            || !item.GetProperty("supported_resolutions").EnumerateArray().Any(v => v.GetString() == model.Resolution)
            || !item.GetProperty("generate_audio").GetBoolean())
            throw new InvalidOperationException("This format is no longer available.");
        var prices = item.GetProperty("pricing_skus");
        var hd = model.Resolution == "1080p";
        decimal Rate(string field) => decimal.Parse(prices.GetProperty(field).GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        var perSecond = model.Id switch
        {
            "meta/muse-video-2" => Rate("video_output_seconds_720p"),
            "bytedance/seedance-2.5" => hd ? Rate("video_tokens_1080p") * 48600 : Rate("video_tokens") * 21600,
            _ => Rate("duration_seconds_" + model.Resolution)
        };
        if (perSecond * TeaserModel.Seconds > model.Estimate || await BalanceAsync(token) < model.Estimate)
            throw new InvalidOperationException("Check the updated rate and your available credit before generating.");
    }

    public async Task<VideoJob> SubmitAsync(TeaserModel model, string prompt, IReadOnlyList<string> images, CancellationToken token)
    {
        if (!Enabled || !TeaserModel.Options.Contains(model) || images.Count < 1 || images.Count > model.MaxImages ||
            images.Any(i => !i.StartsWith("data:image/", StringComparison.Ordinal)) || prompt.Length is 0 or > 6000)
            throw new InvalidOperationException("Video generation is disabled or the reference set is invalid.");
        using var request = new HttpRequestMessage(HttpMethod.Post, Api + "videos")
        {
            Content = JsonContent.Create(new {
                model = model.Id, prompt, duration = TeaserModel.Seconds, resolution = model.Resolution,
                aspect_ratio = "16:9", generate_audio = true,
                input_references = images.Select(url => new { type = "image_url", image_url = new { url } })
            })
        };
        using var response = await SendAsync(request, token);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        var root = doc.RootElement;
        var id = root.GetProperty("id").GetString()!;
        return new(id, root.GetProperty("status").GetString()!, root.GetProperty("polling_url").GetString()!);
    }

    // Only the regional OpenRouter job endpoint may receive our bearer token.
    private static string Endpoint(VideoJob job)
    {
        var url = new Uri(job.PollingUrl);
        if (url.Scheme != "https" || !url.IsDefaultPort || url.Host is not ("openrouter.ai" or "eu.openrouter.ai" or "us.openrouter.ai") ||
            !job.Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') || url.PathAndQuery != "/api/v1/videos/" + job.Id)
            throw new InvalidDataException("Unexpected OpenRouter job URL.");
        return url.AbsoluteUri;
    }

    public async Task<VideoJob> PollAsync(VideoJob job, CancellationToken token)
    {
        using var doc = await ReadAsync(Endpoint(job), token);
        var root = doc.RootElement;
        return job with { Status = root.GetProperty("status").GetString()!,
            Progress = root.TryGetProperty("progress", out var value) && value.TryGetDouble(out var progress) ? progress : null };
    }

    public async Task DownloadAsync(VideoJob job, Stream destination, CancellationToken token)
    {
        if (job.Status != "completed") throw new InvalidOperationException("The video is still processing.");
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint(job) + "/content?index=0");
        using var response = await SendAsync(request, token);
        await response.Content.CopyToAsync(destination, token);
    }
}
