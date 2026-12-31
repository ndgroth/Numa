using System.Net.Http.Headers;
using System.Text.Json;
using Numa.Intelligence;

namespace Numa.Web.Services;

public sealed partial class OpenRouterImages
{
    // The Images API has no request price cap. Use a single endpoint that publishes a flat price for one sheet.
    public const string UploadModel = "bytedance-seed/seedream-4.5";
    private const string UploadProvider = "seed";
    private decimal? uploadSheetPrice;

    public Task<CandidateImage> GenerateUploadImageAsync(string scope,string key,string brief,string aspectRatio,
        IReadOnlyList<byte[]> references,(int Width, int Height) minimumSize,CancellationToken token)
    {
        if (creditAccess?.Current is not { } authorization || creditStore is null || config is null || cache is not IPaidImageCache paidCache)
            throw new AiCreditsException("An approved AI spending limit is required to illustrate an upload.");
        var hash = RequestHash($"paid-upload/{authorization.Operation:N}/{scope}",UploadModel,brief,null,aspectRatio,references);
        int? charge = null;
        return StoreAsync();

        async Task<CandidateImage> StoreAsync()
        {
            // The cache commits payment and image together. A hit never invokes RenderAsync.
            var image = await paidCache.GetOrCreatePaidImageAsync(hash,RenderAsync,token);
            if (charge is int settled && !image.Reused) AiExecutionUsage.Record(null, null, settled);
            return image;
        }

        async Task<PaidImage> RenderAsync(CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("Set Numa:Ai:ApiKey or OPENROUTER_API_KEY before generating an image.");
            var rate = AiCreditAccess.LoadedEuroPerUsd(config);
            var quote = uploadSheetPrice ??= await UploadSheetPriceAsync(key,ct);
            int ceiling = Math.Max(1,AiCreditAccess.PriceCents(quote,rate));
            var reservation = await creditStore.ReserveAiCreditsAsync(authorization,ceiling,ct) ?? throw new AiCreditsException(
                    "There are not enough available credits or room in your spending limit for the next illustration sheet.");
            try
            {
                var (image,generationId) = await GenerateCoreAsync(UploadModel,key,brief,null,aspectRatio,references,UploadProvider,ct,minimumSize);
                if (image.CostUsd is not decimal actual || actual > quote)
                    throw new AiCreditsException("OpenRouter did not report an illustration cost within the quoted price. No AI credits were charged for this sheet.");
                var paid = new PaidImage(image,authorization.Owner,reservation,AiCreditAccess.PriceCents(actual,rate),generationId);
                charge = paid.ChargedCents;
                return paid;
            }
            catch
            {
                await creditStore.SettleAiCreditsAsync(reservation,0,null,null);
                AiExecutionUsage.Record(null, null, 0);
                throw;
            }
        }
    }

    private async Task<decimal> UploadSheetPriceAsync(string key,CancellationToken token)
    {
        const int priceResponseLimit = 64 * 1024;
        using var response = await gate.SendAsync(async (_,ct) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,$"https://openrouter.ai/api/v1/images/models/{UploadModel}/endpoints");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",key);
            return await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
        },0,priceResponseLimit,token,TimeSpan.FromSeconds(15));
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        var endpoints = json.RootElement.GetProperty("endpoints").EnumerateArray();
        foreach (var endpoint in endpoints)
        {
            if (endpoint.GetProperty("provider_tag").GetString() != UploadProvider) continue;
            var charges = endpoint.GetProperty("pricing").EnumerateArray()
                .Where(line => line.GetProperty("cost_usd").GetDecimal() != 0).ToArray();
            if (charges is [var charge] && charge.GetProperty("billable").GetString() == "output_image" &&
                charge.GetProperty("unit").GetString() == "image" && !charge.TryGetProperty("variant",out _) &&
                charge.GetProperty("cost_usd").GetDecimal() is >0 and <=100 and var price)
                return price;
        }
        throw new InvalidDataException("OpenRouter did not publish a flat illustration price for personal uploads. Retry after pricing is available.");
    }
}
