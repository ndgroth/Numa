using System.Net;
using System.Text.Json;

namespace Numa.Web.Services;

// Inspect only a small, structured error. Provider diagnostics can contain the
// submitted text. Never log them or pass them on to the alternate.
public static class MediaRefusal
{
    private const int Limit=8192;
    private static readonly JsonDocumentOptions Options=new(){AllowDuplicateProperties=false,MaxDepth=12};

    public static async Task<bool> IsModelRefusalAsync(HttpResponseMessage response,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var body=response.Content;
        if(response.IsSuccessStatusCode)
        {
            var mime=body.Headers.ContentType?.MediaType;
            if(mime!="application/json" && mime?.EndsWith("+json",StringComparison.OrdinalIgnoreCase)!=true)
                return false;
        }
        else if(response.StatusCode is not (HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity))
            return false;
        if(body.Headers.ContentLength>Limit)return false;
        try
        {
            await body.LoadIntoBufferAsync(Limit,token);
            using var json=JsonDocument.Parse(await body.ReadAsByteArrayAsync(token),Options);
            return IsModelRefusal(json.RootElement);
        }
        catch(Exception ex) when(ex is HttpRequestException or JsonException or IOException) { return false; }
    }

    private static string? Field(JsonElement element,string name) =>
        element.ValueKind==JsonValueKind.Object && element.TryGetProperty(name,out var field) &&
        field.ValueKind==JsonValueKind.String ? field.GetString() : null;

    private static bool Recognized(string? code) => code is "content_filter" or "content_policy_violation" or
        "image_generation_refused" or "speech_generation_refused" or "sound_generation_refused" or
        "model_refusal" or "nsfw" or "refusal";

    private static bool Restricted(JsonElement item)
    {
        if(item.ValueKind!=JsonValueKind.Object)return true;
        foreach(var name in new[]{"code","status","type","finish_reason"})
        {
            if(!item.TryGetProperty(name,out var value))continue;
            if(value.ValueKind==JsonValueKind.Number && value.TryGetInt32(out var status) && status is not (400 or 422))
                return true;
            if(value.ValueKind==JsonValueKind.String && value.GetString() is "safety" or "guardrail" or
                "moderation_blocked" or "forbidden" or "401" or "402" or "403" or "429" or
                "billing_error" or "quota_exceeded" or "insufficient_credits" or "authentication_error" or
                "invalid_api_key" or "permission_denied" or "rate_limit_exceeded")return true;
        }
        return false;
    }

    private static bool Declined(JsonElement item) => !Restricted(item) &&
        (Recognized(Field(item,"code")) || Recognized(Field(item,"type")) || Recognized(Field(item,"status")) ||
        Recognized(Field(item,"finish_reason")) || !string.IsNullOrWhiteSpace(Field(item,"refusal")) ||
        item.TryGetProperty("nsfw",out var flag) && flag.ValueKind==JsonValueKind.True);

    public static bool IsModelRefusal(JsonElement response)
    {
        if(Restricted(response))return false;
        if(response.TryGetProperty("error",out var error) && error.ValueKind==JsonValueKind.Object)
        {
            if(Restricted(error))return false;
            if(Declined(error))return true;
            if(!error.TryGetProperty("metadata",out var metadata) ||
                Field(metadata,"raw") is not {Length:>0 and <=Limit} raw)return false;
            try
            {
                using var upstream=JsonDocument.Parse(raw,Options);
                var value=upstream.RootElement;
                if(Restricted(value))return false;
                return Declined(value.TryGetProperty("error",out var inner) ? inner : value);
            }
            catch(JsonException) { return false; }
        }
        if(response.TryGetProperty("detail",out var detail))return Declined(detail);
        return Declined(response) || response.TryGetProperty("data",out var data) &&
            data.ValueKind==JsonValueKind.Array && data.GetArrayLength()==1 && Declined(data[0]);
    }
}
