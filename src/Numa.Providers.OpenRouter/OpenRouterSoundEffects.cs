using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

// Seed Audio uses the speech endpoint in prompt-driven audio mode. Only
// a physical sound description crosses the boundary, never the source excerpt.
public sealed class OpenRouterSoundEffects(IHttpClientFactory clients,IConfiguration config,
    AiCreditAccess? creditAccess=null) : IOpenRouterSoundEffects
{
    private string? ApiKey => string.IsNullOrWhiteSpace(config["Numa:Ai:ApiKey"])
        ? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY") : config["Numa:Ai:ApiKey"];

    // Automatic generation must not borrow a reader's live-text authorization.
    public bool Enabled => creditAccess==null && !string.IsNullOrWhiteSpace(ApiKey) &&
        bool.TryParse(config["Numa:Ai:Tasks:SoundEffects:Enabled"],out var enabled) && enabled &&
        !string.Equals(config["Numa:Ai:Enabled"],"false",StringComparison.OrdinalIgnoreCase);

    public async Task<HttpResponseMessage> SendAsync(string description,int seconds,bool loop,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!Enabled || string.IsNullOrWhiteSpace(description) || description.Length>1000 || seconds is <1 or >12)
            throw new InvalidOperationException("This sound effect is unavailable.");
        var ending=loop ? "Keep the background steady with a seamless loop." : "One event. End with a natural decay.";
        var input=$"Generate only an isolated sound effect lasting {seconds} seconds. {ending} " +
            $"Sound: {description} No dialogue, narration, singing or music. Do not speak the description.";
        using var client=clients.CreateClient(nameof(ContextSoundEffects));
        using var request=new HttpRequestMessage(HttpMethod.Post,OpenRouterSpeech.Endpoint);
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",ApiKey!.Trim());
        request.Content=JsonContent.Create(new {model=IOpenRouterSoundEffects.Model,input,response_format="mp3"});
        return await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
    }
}
