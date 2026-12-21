using Numa.Web.Services;

namespace Numa.Checks;

internal sealed class ModelSettingsTestClock : TimeProvider
{
    private long timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => timestamp;
    internal void Advance(TimeSpan duration) => timestamp += duration.Ticks;
}

internal sealed class ModelSettingsTestRepository : IModelSettingsRepository
{
    internal int Reads { get; private set; }
    internal Dictionary<StoryTask, ModelTaskSettings> Settings { get; } =
        Enum.GetValues<StoryTask>().ToDictionary(task => task, task => task switch
        {
            StoryTask.Image => new ModelTaskSettings("initial/Image", null, "high"),
            StoryTask.SoundEffects or StoryTask.TextToSpeech => new ModelTaskSettings("initial/" + task, null, null),
            _ => new ModelTaskSettings("initial/" + task, "low", null)
        });

    public Task<IReadOnlyDictionary<StoryTask, ModelTaskSettings>> GetAllModelSettingsAsync(CancellationToken cancellationToken = default)
    {
        Reads++;
        return Task.FromResult<IReadOnlyDictionary<StoryTask, ModelTaskSettings>>(new Dictionary<StoryTask, ModelTaskSettings>(Settings));
    }
}

internal static class ModelSettingsChecks
{
    internal static async Task RunAsync()
    {
        var clock = new ModelSettingsTestClock();
        var repository = new ModelSettingsTestRepository();
        var catalog = new ModelSettingsCatalog(repository, clock);
        await catalog.InitializeAsync();
        Check.That(repository.Reads == 1, "all task settings load at startup");
        repository.Settings[StoryTask.TextToSpeech] = new("provider/speech", null, null);
        clock.Advance(TimeSpan.FromSeconds(31));
        Check.That((await catalog.GetAsync(StoryTask.TextToSpeech)) == new ModelTaskSettings("provider/speech", null, null) &&
            Enum.GetValues<StoryTask>().Where(t => t != StoryTask.TextToSpeech)
                .All(t => repository.Settings[t].Model == "initial/" + t),
            "speech has its own model selection without reasoning or image defaults");
        Check.That((await catalog.GetAsync(StoryTask.VoiceAnalysis)).Model == "initial/VoiceAnalysis" && repository.Reads == 2,
            "voice analysis is routed from the startup snapshot");
        repository.Settings[StoryTask.VoiceAnalysis] = new("updated/voice", "high", null);
        repository.Settings[StoryTask.Prose] = new("updated/prose", "high", null);
        Check.That((await catalog.GetAsync(StoryTask.Prose)).Model == "initial/Prose" && repository.Reads == 2,
            "task settings use the startup snapshot");
        clock.Advance(TimeSpan.FromSeconds(31));
        var refreshed = await catalog.GetAsync(StoryTask.Prose);
        Check.That(refreshed.Model == "updated/prose" && refreshed.ReasoningEffort == "high" && repository.Reads == 3,
            "changed task settings refresh without an application restart");
        var voice = await catalog.GetAsync(StoryTask.VoiceAnalysis);
        Check.That(voice.Model == "updated/voice" && voice.ReasoningEffort == "high" && repository.Reads == 3 &&
            (await catalog.GetAsync(StoryTask.TextToSpeech)).Model == "provider/speech",
            "the shared refresh picks up an independently selected voice model and effort");
        Check.That(repository.Settings.Values.All(s => s.AdultModel == null && s.AdultReasoningEffort == null && s.AdultImageQuality == null),
            "existing settings do not implicitly enable an adult alternate");
        foreach (var task in new[]{StoryTask.ActionSelection,StoryTask.Reasoning,StoryTask.Prose})
            repository.Settings[task]=repository.Settings[task] with
            {
                AdultModel="alternate/"+task, AdultReasoningEffort=task==StoryTask.Reasoning ? "medium" : null
            };
        Check.That((await catalog.GetAsync(StoryTask.Prose)).AdultModel==null,
            "an in-flight settings snapshot is stable until the next refresh");
        clock.Advance(TimeSpan.FromSeconds(31));
        Check.That(await catalog.GetAsync(StoryTask.Prose) is
                { Model:"updated/prose", ReasoningEffort:"high", AdultModel:"alternate/Prose", AdultReasoningEffort:null } &&
            await catalog.GetAsync(StoryTask.Reasoning) is
                { Model:"initial/Reasoning", ReasoningEffort:"low", AdultModel:"alternate/Reasoning", AdultReasoningEffort:"medium" } &&
            (await catalog.GetAsync(StoryTask.ActionSelection)).AdultModel=="alternate/ActionSelection" &&
            (await catalog.GetAsync(StoryTask.VoiceAnalysis))==voice && repository.Reads==4,
            "each alternate has its own effort and leaves ordinary and unrelated settings intact");
        repository.Settings[StoryTask.Prose]=repository.Settings[StoryTask.Prose] with { Model="new/prose" };
        repository.Settings[StoryTask.Reasoning]=repository.Settings[StoryTask.Reasoning] with
            { AdultModel=null, AdultReasoningEffort=null };
        clock.Advance(TimeSpan.FromSeconds(31));
        Check.That(await catalog.GetAsync(StoryTask.Prose) is { Model:"new/prose", AdultModel:"alternate/Prose" } &&
            await catalog.GetAsync(StoryTask.Reasoning) is
                { ReasoningEffort:"low", AdultModel:null, AdultReasoningEffort:null } && repository.Reads==5,
            "changing an ordinary model or clearing both alternate fields leaves the other choices alone");
        var image = await catalog.GetAsync(StoryTask.Image);
        repository.Settings[StoryTask.Image] = image with { AdultModel = "alternate/image", AdultImageQuality = "medium" };
        clock.Advance(TimeSpan.FromSeconds(31));
        var updated = await catalog.GetAsync(StoryTask.Image);
        Check.That(updated is { Model: "initial/Image", ImageQuality: "high", ReasoningEffort: null,
                AdultModel: "alternate/image", AdultImageQuality: "medium", AdultReasoningEffort: null } &&
            await catalog.GetAsync(StoryTask.Prose) is { AdultModel: "alternate/Prose", AdultImageQuality: null } &&
            repository.Reads == 6, "image alternates have independent quality and leave text settings intact");
        repository.Settings[StoryTask.Image] = updated with { ImageQuality = "max", AdultImageQuality = null };
        clock.Advance(TimeSpan.FromSeconds(31));
        var reset = await catalog.GetAsync(StoryTask.Image);
        Check.That(reset is { ImageQuality: "max", AdultModel: "alternate/image", AdultImageQuality: null },
            "an unset alternate image quality stays at the provider default when primary quality changes");
        repository.Settings[StoryTask.Image] = reset with { AdultModel = null };
        clock.Advance(TimeSpan.FromSeconds(31));
        Check.That(await catalog.GetAsync(StoryTask.Image) == (image with { ImageQuality = "max" }),
            "clearing an image alternate preserves the primary model and its current quality");
        var speech = await catalog.GetAsync(StoryTask.TextToSpeech);
        var effects = await catalog.GetAsync(StoryTask.SoundEffects);
        repository.Settings[StoryTask.TextToSpeech] = speech with { AdultModel = "alternate/speech" };
        repository.Settings[StoryTask.SoundEffects] = effects with { AdultModel = "eleven_text_to_sound_v2" };
        clock.Advance(TimeSpan.FromSeconds(31));
        Check.That(await catalog.GetAsync(StoryTask.TextToSpeech) ==
                new ModelTaskSettings("provider/speech", null, null) { AdultModel = "alternate/speech" } &&
            await catalog.GetAsync(StoryTask.SoundEffects) ==
                new ModelTaskSettings("initial/SoundEffects", null, null) { AdultModel = "eleven_text_to_sound_v2" } &&
            await catalog.GetAsync(StoryTask.VoiceAnalysis) == voice,
            "speech and effects refresh independently of voice analysis with no effort or image quality");
        repository.Settings[StoryTask.SoundEffects] = effects;
        clock.Advance(TimeSpan.FromSeconds(31));
        Check.That(await catalog.GetAsync(StoryTask.SoundEffects) == effects &&
            (await catalog.GetAsync(StoryTask.TextToSpeech)).AdultModel == "alternate/speech" &&
            (await catalog.GetAsync(StoryTask.Prose)).AdultModel == "alternate/Prose",
            "clearing the effects alternate preserves speech and prose alternates");
    }
}
