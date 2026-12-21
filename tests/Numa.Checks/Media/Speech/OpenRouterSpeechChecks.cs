using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class OpenRouterSpeechChecks
{
    internal static async Task RunAsync()
    {
        const string model = "google/gemini-2.5-flash-tts";
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Numa:Ai:Enabled"] = "false",
            ["Numa:Ai:ApiKey"] = "test-value",
            ["Numa:Ai:Tasks:TextToSpeech:Enabled"] = "true"
        }).Build();
        using var remote = new SpeechServer();
        var tasks = new Dictionary<StoryTask, ModelTaskSettings>
        {
            [StoryTask.TextToSpeech] = new(model, null, null),
            [StoryTask.VoiceAnalysis] = new("test/analysis", "high", null)
        };
        var settings = new TestTaskSettings(tasks);
        using var speech = new OpenRouterSpeech(remote, config, settings, new(), NullLogger<OpenRouterSpeech>.Instance);
        const string text = "Strong winds by evening.";
        var narrator = new ReadingSpeechRequest(text, "en");
        var child = new ReadingSpeechRequest("Will you wait?", "en-GB", "f8ab3142", "feminine", "child", "brisk");
        Check.That(await speech.SpeakAsync(narrator, default) is { MediaType: "audio/wav", Directed: true } &&
            remote.Field("voice") == "Schedar" && remote.Field("instructions").Contains("calm, gender-neutral") &&
            remote.Field("input") == text && remote.Field("model") == model &&
            remote.Field("response_format") == "wav" && remote.Last.EnumerateObject().Count() == 5,
            "speech can run alone, supplying the current text and performance settings to the speech endpoint");
        await speech.SpeakAsync(child, default);
        Check.That(remote.Field("voice") == "Leda" && remote.Field("instructions").Contains("child") &&
            remote.Field("instructions").Contains("en-GB") && remote.Field("instructions").Contains("brisk") &&
            !remote.Last.ToString().Contains(child.Key!), "speech directions omit cast keys and preserve explicit delivery");
        await speech.SpeakAsync(child with { Text = "Another line." }, default);
        Check.That(remote.Field("voice") == "Leda" && remote.Lookups == 1, "same role, same voice across lines");
        tasks[StoryTask.TextToSpeech] = new("different/provider", null, null);
        Check.That(await speech.SpeakAsync(child, default) is { MediaType: "audio/mpeg", Directed: false } &&
            remote.Lookups == 2 && remote.Field("model") == "different/provider" && remote.Field("voice") == "second" &&
            remote.Field("response_format") == "mp3" && !remote.Last.TryGetProperty("instructions", out _),
            "model refresh replaces the voice list, format and optional controls");
        await CheckAlternateAsync(config);
        remote.Invalid = true;
        Check.That(await speech.SpeakAsync(child, default) is null, "HTML or an error payload cannot be played as speech");
        await Check.ThrowsAsync<OperationCanceledException>(() => speech.SpeakAsync(child, new(true)), "speech cancellation propagates");
        var prior = remote.Calls;
        config["Numa:Ai:Enabled"] = "true";
        config["Numa:Ai:Tasks:TextToSpeech:Enabled"] = "false";
        Check.That(!speech.Enabled && await speech.SpeakAsync(child, default) is null && remote.Calls == prior,
            "disabling just speech prevents further metered calls");
        using var client = remote.CreateClient("");
        var chat = new OpenRouterClient(client, config, settings, NullLogger<OpenRouterClient>.Instance);
        Check.That(await chat.AskAsync(StoryTask.TextToSpeech, "test", new {}, 10) is null && remote.Calls == prior,
            "speech never uses chat completions");
    }

    private static async Task CheckAlternateAsync(IConfiguration config)
    {
        const string primary="google/gemini-2.5-flash-tts", backup="hexgrad/kokoro-82m";
        var rows=new Dictionary<StoryTask,ModelTaskSettings>
        {
            [StoryTask.TextToSpeech]=new(primary,null,null){AdultModel=backup}
        };
        using var remote=new SpeechServer();
        using var speech=new OpenRouterSpeech(remote,config,new TestTaskSettings(rows),new(),NullLogger<OpenRouterSpeech>.Instance);
        var play=Guid.NewGuid();
        var voice=new ReadingSpeechRequest("Le train entre en gare.","fr-FR","af010a0b","feminine","adult","calm");
        static HttpResponseMessage Refusal(HttpStatusCode code=HttpStatusCode.BadRequest) =>
            new(code){Content=JsonContent.Create(new{error=new{code="content_filter"}})};
        remote.Response=id=>id==primary ? Refusal() : null;
        var switched=await speech.SpeakAsync(voice,default,play);
        Check.That(switched is {MediaType:"audio/mpeg",Directed:false} && remote.Posts.SequenceEqual([primary,backup]) &&
            remote.Field("voice")=="ff_siwis" && remote.Field("input")==voice.Text &&
            !remote.Last.TryGetProperty("instructions",out _) && !remote.Last.ToString().Contains(voice.Key!) &&
            !remote.Last.ToString().Contains(play.ToString()),"a declined line switches to the configured French voice with verbatim text");
        var next=await speech.SpeakAsync(voice with{Text="Le quai est vide."},default,play);
        Check.That(next!=null && remote.Posts.SequenceEqual([primary,backup,backup]) && remote.Lookups==2,
            "the speaker keeps their alternate without retries or repeated catalogue requests during playback");
        remote.Response=null;
        await speech.SpeakAsync(voice with{Key="bbbb"},default,play);
        await speech.SpeakAsync(voice,default,Guid.NewGuid());
        Check.That(remote.Posts.TakeLast(2).All(id=>id==primary) && remote.Lookups==2,
            "other speakers and new playback start with the regular voice");
        rows[StoryTask.TextToSpeech]=new(primary,null,null);
        await speech.SpeakAsync(voice,default,play);
        Check.That(remote.Posts[^1]==primary,"removing the alternate immediately overrides a previous voice switch");
        rows[StoryTask.TextToSpeech]=new(primary,null,null){AdultModel=backup};
        remote.Response=_=>Refusal(HttpStatusCode.OK);
        remote.Posts.Clear();
        Check.That(await speech.SpeakAsync(voice,default)==null && remote.Posts.SequenceEqual([primary,backup]),
            "a second refusal falls back to the device with no further cloud calls");
        foreach(var status in new[]{HttpStatusCode.Forbidden,HttpStatusCode.PaymentRequired,HttpStatusCode.Unauthorized,
            HttpStatusCode.TooManyRequests,HttpStatusCode.ServiceUnavailable})
        {
            remote.Response=_=>Refusal(status);
            remote.Posts.Clear();
            Check.That(await speech.SpeakAsync(voice,default)==null && remote.Posts.SequenceEqual([primary]),
                "a service error never requests an alternate voice");
        }
        remote.Response=_=>Refusal();
        foreach(var age in new[]{"child","teen"})
        {
            remote.Posts.Clear();
            Check.That(await speech.SpeakAsync(voice with{Age=age},default,play)==null && remote.Posts.SequenceEqual([primary]),
                "younger voice profiles do not use the adult alternate");
        }
        remote.Posts.Clear();
        using var cancelled=new CancellationTokenSource();
        remote.Response=_=>{cancelled.Cancel();return Refusal();};
        await Check.ThrowsAsync<OperationCanceledException>(()=>speech.SpeakAsync(voice,cancelled.Token),
            "cancelled speech never queues the alternate");
        Check.That(remote.Posts.Count==1,"only the cancelled request was sent");
        Console.WriteLine("Passed alternate speech, French voice selection, per-playback casting and service failure limits.");
    }

    private sealed class SpeechServer : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler:false);
        public List<string> Posts { get; }=[];
        public Func<string,HttpResponseMessage?>? Response { get; set; }
        public int Lookups { get; private set; }
        public int Calls { get; private set; }
        public bool Invalid { get; set; }
        public JsonElement Last { get; private set; }
        public string Field(string name) => Last.GetProperty(name).GetString()!;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            const string endpoint = "https://openrouter.ai/api/v1/audio/speech";
            if (request.Method == HttpMethod.Get)
            {
                Lookups++;
                Check.That(request.RequestUri!.AbsoluteUri.StartsWith(endpoint+"/models/", StringComparison.Ordinal) &&
                    request.Headers.Authorization == null, "catalogue lookup contains no credentials");
                var id = request.RequestUri!.AbsoluteUri[(endpoint+"/models/").Length..];
                var google = id.StartsWith("google/", StringComparison.Ordinal);
                var parameters = new Dictionary<string, object>
                {
                    ["voice"] = new { values = google ? new[]{"Schedar","Leda","Puck"} : id=="hexgrad/kokoro-82m" ? new[]{"ff_siwis","af_heart"} : new[]{"first","second"} },
                    ["response_format"] = new { values = new[]{google ? "wav" : "mp3"} }
                };
                if (google) parameters["instructions"] = new {};
                var json = JsonSerializer.Serialize(new { id, output_modalities = new[]{new {type="speech",supported_parameters=parameters}} });
                return new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            }
            Check.That(request.RequestUri!.AbsoluteUri == endpoint && request.Method == HttpMethod.Post &&
                request.Headers.Authorization?.ToString() == "Bearer test-value", "dedicated endpoint with server-side credentials");
            Last = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(token));
            Check.That(!request.Headers.Contains("X-Numa-Playback"),"the playback marker stays on the reader");
            Posts.Add(Field("model"));
            if(Response?.Invoke(Posts[^1]) is {} response)return response;
            if (Invalid) return new(HttpStatusCode.OK) { Content = new StringContent("<html>error</html>") };
            var wave = Field("response_format") == "wav";
            var bytes = new byte[128];
            (wave ? "RIFF....WAVE"u8 : "ID3"u8).CopyTo(bytes);
            var audio = new ByteArrayContent(bytes);
            audio.Headers.ContentType = new MediaTypeHeaderValue(wave ? "audio/wav" : "audio/mpeg");
            return new(HttpStatusCode.OK) { Content = audio };
        }
    }
}
