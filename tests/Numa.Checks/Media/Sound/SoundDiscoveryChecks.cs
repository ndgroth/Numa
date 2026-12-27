using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SoundDiscoveryChecks
{
    internal static async Task RunAsync(SoundFrame scene)
    {
        using var director=new SoundDirector();
        var clock=scene with{Passage="A clock was ticking above the desk.",Outcome=null,Recent=[],Baseline=null,AtRest=false};
        var requested=await director.ChooseAsync(clock,()=>new CueProvider("clock ticking","a clock was ticking"),default);
        Check.That(requested.Library==new LibraryCue("clock ticking","ambient"),"a grounded unusual sound can request a physical library search");
        var hidden=await director.ChooseAsync(clock with{Passage="A clerk worked at the desk."},()=>new CueProvider("clock ticking","a clock was ticking"),default);
        Check.That(hidden.Library is null,"invented audio has no current evidence");
        var privateTerm=await director.ChooseAsync(clock with{Location="Elsewhere"},()=>new CueProvider("pierre private clock ticking","a clock was ticking"),default);
        Check.That(privateTerm.Library is null && LibraryCue.Parse("https://freesound.org","ambient") is null,"source names and untrusted text cannot enter library queries");

        using var handler=new LibraryHttp();
        using var library=new OpenSoundLibrary(new LibraryFactory(handler),commons:false);
        var ids=await library.FindAsync(requested.Library!,default);
        Check.That(ids.SequenceEqual([130388L]) && handler.Downloads==1 && handler.Searches==1,
            "only a CC0, short, non-mature non-vocal recording with verified source and preview hosts is fetched");
        var clip=library.Get(ids[0])!;
        Check.That(clip.Audio.Length==256 && clip.Credit.Creator=="olver" && clip.Credit.SourcePage.Contains("/sounds/130388") &&
            clip.Credit.LicensePage=="https://creativecommons.org/publicdomain/zero/1.0/","audio retains title, creator, source and license");
        var wire=JsonSerializer.SerializeToElement(await SoundPlayback.PlanAsync(requested,library,default),JsonSerializerOptions.Web);
        Check.That(wire.GetProperty("ambient")[0].GetString()=="/sound-library/freesound-130388.mp3" && handler.Searches==1 && handler.Downloads==1,
            "the mixer receives same-origin cached audio; repeating the scene reuses it");
        var miss=await SoundPlayback.PlanAsync(new ReadingSound("rain","silence",new("rope creaking","effect")),library,default);
        var fallback=JsonSerializer.SerializeToElement(miss,JsonSerializerOptions.Web);
        Check.That(fallback.GetProperty("ambient").GetArrayLength()>0 && fallback.GetProperty("effect").GetArrayLength()==0,
            "an unavailable library leaves existing room audio intact and the requested layer quiet");
        var described = clock with { Anchors=[new("custom:8","custom",4,"clock was ticking",
            new("small irregular ticking behind glass","continuous","clock ticking",8))] };
        var resolved = await SoundPlayback.BaselineAsync(described,director,library,default,resolveRecordings:true);
        Check.That(resolved.Layers.Any(l=>l.Key=="custom:8" && l.Word==4 && l.Repeat=="loop" &&
            l.Files.SequenceEqual(["/sound-library/freesound-130388.mp3"])),
            "a description without a bundled cue can resolve licensed audio without calling a text or sound model");
        const string filename = "chapter-39-footsteps.wav";
        Check.That(StoryRecording.Parse(filename) == new StoryRecording("footsteps",39) &&
            StoryRecording.Parse("chapter-039-footsteps.wav") is null && StoryRecording.Parse("../footsteps.mp3") is null,
            "recording filenames identify one chapter cue without accepting ambiguous names or paths");
        var authored = SoundDirector.Local(scene with { Passage="Footsteps echoed across the floor.", Outcome=null, Recent=[],
            Baseline="room", AtRest=false, Chapter=39, PassageSounds=[new(0,16,"footsteps")] });
        var replaced = await SoundPlayback.PlanAsync(authored,library,default,cue=>cue=="footsteps" ? filename : null);
        Check.That(replaced.Layers.Any(l=>l.Key=="footsteps:0" && l.Repeat=="once" && l.Files.SequenceEqual([filename])) &&
            replaced.Layers.Any(l=>l.Kind=="background" && l.Files.All(f=>f.StartsWith("/sound-library/"))),
            "a supplied effect keeps authored timing and the other layers keep their recordings");
        await CheckGeneratedSoundsAsync(director,library);
        await CheckPlanContinuityAsync(director, library);
        Console.WriteLine("Passed grounded sound discovery, license/URL filtering, local audio cache and library fallback.");
    }

    private static async Task CheckPlanContinuityAsync(SoundDirector director, OpenSoundLibrary library)
    {
        var weather = new SoundFrame("Quay", "Dock", "The wind stopped. Birds chirped. Rain stopped.", null,
            [], [], [], "rain", false) { EnvironmentKind = "rain", EnvironmentAmbient = "rain" };
        var provider = new TextureProvider();
        var enriched = await SoundPlayback.ForPageAsync(weather, false, director, () => provider, library, default);
        Check.That(enriched.Layers is [{ Key: "rain", Repeat: "loop" }] && enriched.Ambient.Length > 0 &&
            enriched.StoppedCues.SequenceEqual(["wind"]),
            "a texture proposal cannot replace the weather, start birds in the rain or stop the wrong source");
        var local = await SoundPlayback.ForPageAsync(weather, true, director,
            () => throw new InvalidOperationException("Unexpected provider"), library, default);
        Check.That(local.StoppedCues.Length == 0 && local.Layers is [{ Key: "rain" }],
            "local playback after enrichment keeps its own direction");

        var wind = new SoundPlaylist(["wind.mp3"], [])
        {
            Layers = [new("wind", ["wind.mp3"], "background", "loop", 1, true),
                new("wind-texture", ["gust.mp3"], "background", "loop", .4, false) { Texture = true }]
        };
        var generated = new SoundPlaylist([], [])
        {
            Layers = [wind.Layers[0] with { Files = ["/sound-library/generated-a.mp3"] }]
        };
        var combined = SoundPlayback.AddEnrichment(wind, generated);
        var repeated = SoundPlayback.AddEnrichment(combined, generated);
        var stopped = SoundPlayback.AddEnrichment(repeated, new(["wind.mp3"], []) { StoppedCues = ["wind"] });
        Check.That(repeated.Layers.Count == 3 && repeated.Layers.Select(l => l.Key).Distinct().Count() == 3 &&
            stopped.Layers.Count == 0 && stopped.Ambient.Length == 0,
            "merging the same enrichment twice is stable and stopping a background includes its derived textures");

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Numa:Ai:Tasks:SoundEffects:Enabled"] = "true", ["Numa:Ai:Tasks:SoundEffects:ApiKey"] = "test"
        }).Build();
        using var remote = new SoundEffectsHttp();
        using var generator = new ContextSoundEffects(new LibraryFactory(remote), config,
            new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>
                { [StoryTask.SoundEffects] = new(ContextSoundEffects.DefaultModel, null, null) }), new SoundCache(), new TestSoundBudget());
        var cache = new PlanCache();
        var service = new SoundEnrichment(director, library, generator, cache, cache);
        var between = new SoundFrame("Cloister", "Arrival", "She waited for a reply.", null, [], [], [], null, false);
        Task<SoundPlaylist> Background(SoundFrame frame, bool continuous = true) =>
            service.PlanAsync("baseline", frame, "1.0", true, () => throw new InvalidOperationException("Unexpected provider"),
                _ => null, file => file, default, continuousAmbience: continuous);
        var air = await Background(between);
        Check.That(air.Layers is [{ Key: "room:continuous", Atmosphere: true, Repeat: "loop" }] &&
            air.Ambient.Length > 0 && (await Background(between, false)).Layers.Count == 0 &&
            (await Background(between with { Baseline = "rain" })).Layers is [{ Key: "rain" }],
            "a continuous background fills gaps without replacing weather or changing the ordinary reading");
        foreach (var silent in new[]
        {
            between with { Baseline = "silence" }, between with { AtRest = true },
            between with { KeepExpositionQuiet = true }, between with { EnvironmentKind = "quiet" },
            between with { Changes = [new(0, Hush: true)] }, between with { Passage = "Silence fell." }
        })
            Check.That((await Background(silent)).Layers.Count == 0,
                "an explicit silence or unavailable hearing cannot be filled with continuous ambience");
        var mixed = new SoundFrame("Office", "Arrival", "Footsteps echoed. A clock was ticking.", null,
            [], [], [], null, false)
        {
            PassageSounds = [new(0, 16, "footsteps")],
            Anchors = [new("custom:18", "custom", 5, "clock was ticking", new("quiet ticking behind glass", "continuous", "clock ticking", 8))]
        };
        Task<SoundPlaylist> Play(CancellationToken token = default) =>
            service.PlanAsync("enrich", mixed, "1.0", false, () => new PerformanceProvider(), _ => null, file => file, token);
        bool Preview(SoundPlaylist plan) => plan.Layers.SelectMany(l => l.Files).Any(f => f.Contains("freesound-"));
        var first = await Play();
        Check.That(Preview(first) && cache.Stored is { } stored && !Preview(stored) &&
            stored.Layers.SelectMany(l => l.Files).Any(f => f.Contains("generated-")),
            "return the verified library preview alongside durable audio without persisting a transient URL");
        var requests = remote.Prompts.Count;
        var replay = await Play();
        Check.That(!Preview(replay) && remote.Prompts.Count == requests, "cached playback uses only durable recordings");
        using var cancel = new CancellationTokenSource();
        cache.OnRead = cancel.Cancel;
        await Check.ThrowsAsync<OperationCanceledException>(() => Play(cancel.Token),
            "abandoning the page cancels an in-flight sound plan read");
        Console.WriteLine("Passed weather precedence, local mix isolation, stop evidence, enrichment replay and cancellation.");
    }

    private sealed class PlanCache : IReadingSoundPlanCache, IHostApplicationLifetime
    {
        internal SoundPlaylist? Stored { get; private set; }
        internal Action? OnRead { get; set; }
        public CancellationToken ApplicationStarted => default;
        public CancellationToken ApplicationStopping => default;
        public CancellationToken ApplicationStopped => default;
        public void StopApplication() => throw new NotSupportedException();

        public Task<SoundPlaylist?> FindSoundPlanAsync(byte[] key, CancellationToken token)
        {
            OnRead?.Invoke();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Stored);
        }

        public Task<SoundPlaylist> SaveSoundPlanAsync(byte[] key, SoundPlaylist plan, CancellationToken token) =>
            Task.FromResult(Stored = plan);
    }

    private sealed class TextureProvider : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            object Treatment(string cue, string evidence, string mode) => new
            {
                cue, evidence, mode, description = "distant sound", envelope = "natural", level = "even",
                spacing = "short", variation = "subtle"
            };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
            {
                ambient = "rain", effect = "silence", sounds = new[]
                {
                    Treatment("rain", "Rain stopped", "stop"), Treatment("birds", "Birds chirped", "continuous"),
                    Treatment("clock", "The wind stopped", "stop"), Treatment("wind", "The wind stopped", "stop")
                }
            }));
        }
    }

    private static async Task CheckGeneratedSoundsAsync(SoundDirector director,OpenSoundLibrary library)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Numa:Ai:Tasks:SoundEffects:Enabled"]="true", ["Numa:Ai:Tasks:SoundEffects:ApiKey"]="test"
        }).Build();
        var settings = new ModelSettingsTestRepository();
        settings.Settings[StoryTask.SoundEffects]=new(ContextSoundEffects.DefaultModel,null,null);
        using var remote = new SoundEffectsHttp();
        var provider = new PerformanceProvider();
        using var generator = new ContextSoundEffects(new LibraryFactory(remote),config,
            new ModelSettingsCatalog(settings,new ModelSettingsTestClock()),new SoundCache(),new TestSoundBudget());
        async Task<SoundPlaylist> Scene(string words,bool local=false,string? authored=null,Func<string,string?>? recording=null,
            bool generate=true) =>
            await SoundPlayback.ForPageAsync(new SoundFrame("Hall","Passage",words,null,[],[],[],null,false)
                {
                    PassageSounds=authored is null ? [] : [new(0,words.Length,authored)]
                },local,director,() => provider,library,default,recording,generate ? generator : null);

        const string marble = "Karla's heels clicked on the marble floor in a brisk and even rhythm.";
        const string wood = "Max's heels clicked on the hardwood floor in a light and hesitant rhythm.";
        var prepared = (await Scene(marble,local:true,authored:"footsteps")).Layers.Single(l=>l.Kind=="effect");
        Check.That(prepared.Files[0].StartsWith("/sound-library/footsteps-") && remote.Prompts.Count==0,
            "local preparation does not request fresh generation");
        var confident = (await Scene(marble,authored:"footsteps")).Layers.Single(l=>l.Kind=="effect");
        var hesitant = (await Scene(wood,authored:"footsteps")).Layers.Single(l=>l.Kind=="effect");
        Check.That(confident.Files[0].StartsWith("/sound-library/generated-") &&
            confident.Files[0]!=hesitant.Files[0] && hesitant.Gain<confident.Gain &&
            remote.Prompts[0].Contains("firm stiletto clicks on marble") &&
            remote.Prompts[1].Contains("light hesitant steps on hardwood") &&
            remote.Prompts.All(p=>!p.Contains("Karla") && !p.Contains("Max")),
            "the model draws cadence, contact strength and surface from each scene without putting character names in the sound prompt");
        var replay = (await Scene(marble,local:true,authored:"footsteps")).Layers.Single(l=>l.Kind=="effect");
        var supplied = (await Scene(marble,authored:"footsteps",recording:_=> "chapter-39-footsteps.mp3")).Layers.Single(l=>l.Kind=="effect");
        Check.That(replay.Files.SequenceEqual(confident.Files) && supplied.Files[0]=="chapter-39-footsteps.mp3" &&
            remote.Prompts.Count==2,"replays reuse generated audio and an uploaded effect takes priority");

        var custom = (await Scene("The car cranked and the motor fired abruptly.")).Layers.Single(l=>l.Key.StartsWith("custom-"));
        Check.That(custom.Repeat=="once" && custom.Crisp && remote.Prompts[^1].Contains("short motor ignition"),
            "an audible start can be rendered as a distinct sound outside the bundled vocabulary");
        var stopped = await Scene("The engine started, then the motor cut out.",local:true,generate:false);
        var quiet = await Scene("Karla lounged on the sofa with her shoes still.",generate:false);
        Check.That(stopped.Layers.All(l=>l.Key!="machine") && quiet.Layers.Count==0,
            "stopped machinery and a stationary person do not create an ongoing sound");

        var mixed = await Scene("Wind whistled. Thunder rumbled at intervals. Hoofbeats echoed.",local:true,generate:false);
        Check.That(mixed.Layers.Any(l=>l.Key=="wind" && l.Steady && !l.Texture && l.Repeat=="loop") &&
            mixed.Layers.Any(l=>l.Key=="wind-texture" && l.Steady && l.Texture && l.Repeat=="loop") &&
            mixed.Layers.Any(l=>l.Key=="hoofbeats") &&
            mixed.Layers.Any(l=>l.Key=="thunderroll" && l.Repeat=="random" && l.Variation is { MinIntensity: < .5, MaxIntensity: > 1 }),
            "steady and shifting wind textures coexist with hoofbeats and recurring thunder");
        var brief = await Scene("The whip cracked at intervals and her shoes scuffed.",local:true,generate:false);
        Check.That(brief.Layers.Where(l=>l.Kind=="effect").Count(l=>l.Crisp && l.Repeat=="random" &&
            l.Variation is {MinRate: < 1, MaxRate: > 1})==2,
            "distinct short impulses share the same intermittent playback behavior");
        await CheckAlternateSoundsAsync(config,director,library,marble,wood);
        await CheckOpenRouterEffectsAsync(director,library,marble,wood);
        await CheckEffectSettingsAsync(director,library);
    }

    private static async Task CheckEffectSettingsAsync(SoundDirector director, OpenSoundLibrary library)
    {
        using var config = new ConfigurationManager();
        using var remote = new SoundEffectsHttp();
        var models = new TestTaskSettings(new Dictionary<StoryTask, ModelTaskSettings>
            { [StoryTask.SoundEffects] = new(ContextSoundEffects.DefaultModel, null, null) });
        var budget = new TestSoundBudget();
        using var generator = new ContextSoundEffects(new LibraryFactory(remote), config, models, new SoundCache(),budget);
        const string words = "Footsteps clicked on the marble floor in a brisk and even rhythm.";
        var scene = new SoundFrame("Hall","Passage",words,null,[],[],[],null,false)
            { PassageSounds = [new(0, words.Length, "footsteps")] };
        Task<SoundPlaylist> Play() => SoundPlayback.ForPageAsync(scene, false, director,
            () => new PerformanceProvider(), library, default, generated:generator);
        config["Numa:Ai:Tasks:SoundEffects:ApiKey"] = "test";
        await Play();
        config["Numa:Ai:Tasks:SoundEffects:Enabled"] = "false";
        await Play();
        config["Numa:Ai:Tasks:SoundEffects:ApiKey"] = "";
        config["Numa:Ai:Tasks:SoundEffects:Enabled"] = "true";
        await Play();
        Check.That(remote.Models.Count == 0, "effects require both an explicit opt-in and a usable provider key");
        config["Numa:Ai:Tasks:SoundEffects:ApiKey"] = "test";
        await budget.SetBudgetAsync(0,default);
        await Play();
        Check.That(remote.Models.Count==0 && budget.Spent==0,"a zero Numa budget suppresses live effects");
        await budget.SetBudgetAsync(null,default);
        await Play();
        await budget.SetBudgetAsync(0,default);
        await Play();
        Check.That(remote.Models.SequenceEqual([ContextSoundEffects.DefaultModel]) &&
            budget.Spent == SoundBudget.Estimate(remote.Parameters.Single().Seconds),
            "updated effect settings enable a single ElevenLabs request and cached replay");
        Console.WriteLine("Passed sound settings reload, explicit activation and credential isolation.");
    }

    private static async Task CheckAlternateSoundsAsync(IConfiguration config,SoundDirector director,
        OpenSoundLibrary library,string first,string second)
    {
        const string primary = ContextSoundEffects.DefaultModel, alternate = "eleven_text_to_sound_v2";
        const string refusal = """{"detail":{"status":"content_filter"}}""";
        static HttpResponseMessage Reply(HttpStatusCode status,string json = refusal) =>
            new(status) { Content = new StringContent(json,Encoding.UTF8,"application/json") };
        ContextSoundEffects Generator(SoundEffectsHttp remote,SoundCache cache,string? fallback = alternate) =>
            new(new LibraryFactory(remote),config,new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>
            {
                [StoryTask.SoundEffects]=new(primary,null,null) { AdultModel=fallback }
            }),cache,new TestSoundBudget());
        async Task<string> Play(ContextSoundEffects effects,string words,bool local=false,CancellationToken token=default)
        {
            var frame = new SoundFrame("Hall","Passage",words,null,[],[],[],null,false)
                { PassageSounds=[new(0,words.Length,"footsteps")] };
            var plan = await SoundPlayback.ForPageAsync(frame,local,director,() => new PerformanceProvider(),
                library,token,generated:effects);
            return plan.Layers.Single(l=>l.Kind=="effect").Files[0];
        }

        var cache = new SoundCache();
        using (var remote = new SoundEffectsHttp(i=>i==1 ? Reply(HttpStatusCode.UnprocessableEntity) : null))
        using (var effects = Generator(remote,cache))
        {
            var clip = await Play(effects,first);
            Check.That(clip.StartsWith("/sound-library/generated-") && cache.Last?.Model==alternate &&
                await Play(effects,first,local:true)==clip && await Play(effects,first)==clip &&
                remote.Models.SequenceEqual([primary,alternate]) && remote.Prompts.Distinct().Count()==1 &&
                remote.Parameters.Distinct().Count()==1,
                "one sound refusal preserves the physical prompt, timing and loop, and caches the actual model for replay");
        }

        using (var remote = new SoundEffectsHttp(i => i switch
        {
            1 => Reply(HttpStatusCode.OK,"""{"error":{"code":"content_policy_violation"}}"""),
            2 => Reply(HttpStatusCode.BadRequest),
            _ => null
        }))
        using (var effects = Generator(remote,new()))
        {
            Check.That((await Play(effects,first)).StartsWith("/sound-library/footsteps-") &&
                (await Play(effects,second)).StartsWith("/sound-library/generated-") &&
                remote.Models.SequenceEqual([primary,alternate,primary]),
                "a second refusal preserves the bundled clip without disabling the next scene");
        }

        foreach (var fallback in new string?[] { null,primary,"unsupported" })
        {
            using var remote = new SoundEffectsHttp(_=>Reply(HttpStatusCode.BadRequest));
            using var effects = Generator(remote,new(),fallback);
            Check.That((await Play(effects,first)).StartsWith("/sound-library/footsteps-") &&
                remote.Models.SequenceEqual([primary]),"the alternate must be configured, distinct and supported");
        }
        foreach (var status in new[] { HttpStatusCode.BadRequest,HttpStatusCode.Unauthorized,HttpStatusCode.PaymentRequired,
                     HttpStatusCode.Forbidden,HttpStatusCode.TooManyRequests,HttpStatusCode.ServiceUnavailable })
        {
            using var remote = new SoundEffectsHttp(_=>status==HttpStatusCode.BadRequest
                ? Reply(status,"""{"error":{"code":"content_filter","type":"guardrail"}}""") : Reply(status));
            using var effects = Generator(remote,new());
            Check.That((await Play(effects,first)).StartsWith("/sound-library/footsteps-") &&
                remote.Models.SequenceEqual([primary]),$"sound service failure or safety stop ({status}) never switches models");
        }
        using var cancel = new CancellationTokenSource();
        using var interrupted = new SoundEffectsHttp(_=> { cancel.Cancel(); return Reply(HttpStatusCode.BadRequest); });
        using var cancelled = Generator(interrupted,new());
        await Check.ThrowsAsync<OperationCanceledException>(()=>Play(cancelled,first,token:cancel.Token),
            "cancelling the sound request cancels both attempts");
        Check.That(interrupted.Models.SequenceEqual([primary]),"cancellation prevents an alternate provider call");
    }

    private static async Task CheckOpenRouterEffectsAsync(SoundDirector director,OpenSoundLibrary library,string first,string second)
    {
        const string model=IOpenRouterSoundEffects.Model;
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Numa:Ai:Enabled"]="true", ["Numa:Ai:ApiKey"]="router-only",
            ["Numa:Ai:Tasks:SoundEffects:ApiKey"]="",["Numa:Ai:Tasks:SoundEffects:Enabled"]="true"
        }).Build();
        using var remote=new SeedHttp();
        var factory=new LibraryFactory(remote);
        var router=new OpenRouterSoundEffects(factory,config);
        var cache=new SoundCache();
        var rows=new Dictionary<StoryTask,ModelTaskSettings>
        {
            [StoryTask.SoundEffects]=new(ContextSoundEffects.DefaultModel,null,null){AdultModel=model}
        };
        using var effects=new ContextSoundEffects(factory,config,new TestTaskSettings(rows),cache,new TestSoundBudget(),router);
        async Task<string> Play(string text,bool local=false)
        {
            var frame=new SoundFrame("Hall","Passage",text,null,[],[],[],null,false)
                {PassageSounds=[new(0,text.Length,"footsteps")]};
            var plan=await SoundPlayback.ForPageAsync(frame,local,director,()=>new PerformanceProvider(),library,default,generated:effects);
            return plan.Layers.Single(l=>l.Kind=="effect").Files.First();
        }

        Check.That((await Play(first,true)).StartsWith("/sound-library/footsteps-") && remote.Sent.Count==0,
            "no paid sound preparation");
        var generated=await Play(first);
        Check.That(generated.StartsWith("/sound-library/generated-") && cache.Last?.Model==model &&
            await Play(first)==generated && await Play(first,true)==generated && remote.Sent.SequenceEqual([model]),
            "one OpenRouter sound request works without an ElevenLabs key and survives replay");
        config["Numa:Ai:Tasks:SoundEffects:ApiKey"]="effects-only";
        await Play(second);
        Check.That(remote.Sent.SequenceEqual([model,ContextSoundEffects.DefaultModel,model]),
            "a primary refusal switches sound services once without mixing credentials");
        config["Numa:Ai:Tasks:SoundEffects:Enabled"]="false";
        Check.That(!router.Enabled && (await Play(first)).StartsWith("/sound-library/footsteps-") && remote.Sent.Count==3,
            "saved model settings do not turn on sound generation");
        Console.WriteLine("Passed OpenRouter-only effects, provider isolation, model refusal and cached replay.");
    }

    private sealed class SeedHttp : HttpMessageHandler
    {
        public List<string> Sent {get;}=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var json=JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(token));
            if(request.RequestUri!.Host=="api.elevenlabs.io")
            {
                Check.That(request.Headers.Authorization==null && request.Headers.GetValues("xi-api-key").Single()=="effects-only",
                    "the primary sound service never receives an OpenRouter key");
                Sent.Add(json.GetProperty("model_id").GetString()!);
                return new(HttpStatusCode.BadRequest){Content=new StringContent("""{"detail":{"status":"content_filter"}}""",Encoding.UTF8,"application/json")};
            }
            var input=json.GetProperty("input").GetString()!;
            Check.That(request.RequestUri.AbsoluteUri=="https://openrouter.ai/api/v1/audio/speech" &&
                request.Headers.Authorization?.ToString()=="Bearer router-only" && !request.Headers.Contains("xi-api-key") &&
                json.GetProperty("response_format").GetString()=="mp3" && !json.TryGetProperty("voice",out _) &&
                input.Contains("isolated sound effect") && input.Contains("seconds") && input.Contains("No dialogue") &&
                !input.Contains("Karla") && !input.Contains("Max") && !input.Contains("Hall"),
                "only a bounded physical cue and timing go to Seed Audio without a voice, excerpt, location or names");
            Sent.Add(json.GetProperty("model").GetString()!);
            var audio=new StreamContent(SoundPlayback.OpenBundled("footsteps-1.mp3")!);
            audio.Headers.ContentType=new MediaTypeHeaderValue("audio/mpeg");
            return new(HttpStatusCode.OK){Content=audio};
        }
    }

    private sealed class SoundCache : IGeneratedSoundCache
    {
        private readonly Dictionary<string,byte[]> locations = [];
        public GeneratedSound? Last { get; private set; }
        public async Task<byte[]?> ResolveSoundAsync(byte[] context,string prompt,
            Func<string,CancellationToken,Task<GeneratedSound?>>? create,CancellationToken token,SoundFormat? format = null)
        {
            var key = Convert.ToHexString(context);
            if (locations.TryGetValue(key,out var hit)) return hit;
            if (create is null || await create(prompt,token) is not { } recording) return null;
            Last = recording;
            return locations[key] = context;
        }
        public Task<byte[]?> SoundAsync(byte[] hash,CancellationToken token) => throw new NotSupportedException();
    }

    private sealed class SoundEffectsHttp(Func<int,HttpResponseMessage?>? respond = null) : HttpMessageHandler
    {
        public List<string> Prompts { get; } = [];
        public List<string> Models { get; } = [];
        public List<(int Seconds,bool Loop)> Parameters { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var model = json.RootElement.GetProperty("model_id").GetString()!;
            Check.That(request.RequestUri?.Host=="api.elevenlabs.io" && request.Headers.GetValues("xi-api-key").Single()=="test" &&
                (respond is not null || model==ContextSoundEffects.DefaultModel),
                "sound generation uses the independent ElevenLabs model");
            Models.Add(model);
            Prompts.Add(json.RootElement.GetProperty("text").GetString()!);
            Parameters.Add((json.RootElement.GetProperty("duration_seconds").GetInt32(),json.RootElement.GetProperty("loop").GetBoolean()));
            if (respond?.Invoke(Models.Count) is { } result) return result;
            var audio = new StreamContent(SoundPlayback.OpenBundled("footsteps-1.mp3")!);
            audio.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");
            return new(HttpStatusCode.OK) { Content=audio };
        }
    }

    private sealed class PerformanceProvider : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            if (!instruction.StartsWith("Design the sound texture",StringComparison.Ordinal))
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { ambient="silence", effect="silence" }));
            var excerpt = JsonSerializer.SerializeToElement(input).GetProperty("excerpt").GetString()!;
            var (cue,description,level) = excerpt switch
            {
                _ when excerpt.Contains("brisk and even") => ("footsteps","firm stiletto clicks on marble in a brisk even cadence","strong"),
                _ when excerpt.Contains("light and hesitant") => ("footsteps","light hesitant steps on hardwood with a pause","light"),
                _ when excerpt.Contains("car cranked") => ("custom","short motor ignition with a rising mechanical rattle","even"),
                _ => ("","","")
            };
            object[] layers = cue.Length==0 ? [] : [new
            {
                cue, description, level, evidence=excerpt, mode="once", envelope="crisp", spacing="varied", variation="subtle"
            }];
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { sounds=layers }));
        }
    }

    private sealed class CueProvider(string query,string evidence):IStoryProvider
    {
        public bool Enabled=>true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)=>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new{ambient="silence",effect="silence",search=query,layer="ambient",evidence}));
    }
    private sealed class LibraryFactory(HttpMessageHandler handler):IHttpClientFactory
    {
        public HttpClient CreateClient(string name)=>new(handler,disposeHandler:false);
    }
    private sealed class LibraryHttp:HttpMessageHandler
    {
        public int Searches{get;private set;}
        public int Downloads{get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            var uri=request.RequestUri!;
            if(uri.Host=="api.openverse.org")
            {
                Searches++;
                if(!Uri.UnescapeDataString(uri.Query).Contains("clock ticking",StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                object Result(long id,string host="cdn.freesound.org",string license="cc0",bool mature=false,int ms=5900,string title="Clock ticking") => new {
                    title,creator="olver",source="freesound",provider="freesound",license,license_version="1.0",license_url="https://creativecommons.org/publicdomain/zero/1.0/",
                    filetype="mp3",duration=ms,filesize=256,mature,foreign_landing_url=$"https://freesound.org/people/olver/sounds/{id}",
                    url=$"https://{host}/previews/130/{id}_2037384-hq.mp3",tags=new[]{new{name="clock"},new{name="ticking"}}};
                var json=JsonSerializer.Serialize(new{results=new[]{Result(1,"example.org"),Result(2,license:"by"),Result(3,mature:true),Result(4,ms:60000),
                    Result(5,title:"Clock ticking with speech"),Result(130388)}});
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")});
            }
            Check.That(uri.Host=="cdn.freesound.org" && uri.AbsolutePath=="/previews/130/130388_2037384-hq.mp3","reject foreign downloads before connecting");
            Downloads++;
            var bytes=new byte[256];"ID3"u8.CopyTo(bytes);
            var audio=new ByteArrayContent(bytes);
            audio.Headers.ContentType=new MediaTypeHeaderValue("audio/mpeg");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=audio});
        }
    }
}
