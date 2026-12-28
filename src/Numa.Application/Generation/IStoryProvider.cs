using System.Text.Json;

namespace Numa.Web.Services;

public enum StoryTask { ActionSelection, Reasoning, Prose, Image, VoiceAnalysis, TextToSpeech, SoundEffects }

public sealed record ModelTaskSettings(string Model, string? ReasoningEffort, string? ImageQuality)
{
    public string? AdultModel { get; init; }
    public string? AdultReasoningEffort { get; init; }
    public string? AdultImageQuality { get; init; }
}

public interface IModelTaskSettings
{
    Task<ModelTaskSettings> GetAsync(StoryTask task, CancellationToken cancellationToken = default);
}

public interface IModelSettingsRepository
{
    Task<IReadOnlyDictionary<StoryTask, ModelTaskSettings>> GetAllModelSettingsAsync(CancellationToken cancellationToken = default);
}

public interface IStoryProvider
{
    bool Enabled { get; }
    bool UsesLocalWriting => false;
    Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
        CancellationToken cancellationToken = default);

    // The authoring service supplies the contract. Providers without schema
    // support still pass through the same deserialization and evidence checks.
    Task<JsonElement?> AskStructuredAsync(StoryTask task,string instruction,object input,JsonElement schema,int maxTokens,
        CancellationToken cancellationToken=default) =>
        AskAsync(task,instruction,input,maxTokens,cancellationToken);

    // Explicitly separate interactive writing from imports, diagnostics and
    // media planning, even when they use the same task and model.
    Task<JsonElement?> AskStoryAsync(StoryTask task, string instruction, object input, int maxTokens,
        CancellationToken cancellationToken = default) =>
        AskAsync(task,instruction,input,maxTokens,cancellationToken);

    // Providers must opt in explicitly. Even an ordinary structured writer
    // cannot inherit access to this separate kind of reader request.
    Task<bool> ExpansionReadyAsync(CancellationToken cancellationToken=default) => Task.FromResult(false);

    Task<JsonElement?> AskExpansionAsync(StoryTask task,string instruction,object input,JsonElement schema,
        int maxTokens,CancellationToken cancellationToken=default) => Task.FromResult<JsonElement?>(null);

    // Non-explicit alternatives use their own opt-in. Never inherit access
    // to adult expansion or generic fallback routes.
    Task<JsonElement?> AskTreatmentAsync(StoryTask task,string instruction,object input,JsonElement schema,
        int maxTokens,CancellationToken cancellationToken=default) => Task.FromResult<JsonElement?>(null);
}

internal static class OptionalProviderRequest
{
    // Some adapters throw on timeout instead of returning no result. A
    // cancellation requested by the caller must still unwind the operation.
    internal static async Task<JsonElement?> RunAsync(Func<Task<JsonElement?>> send)
    {
        try { return await send(); }
        catch (TimeoutException) { return null; }
        catch (OperationCanceledException ex) when (!ex.CancellationToken.IsCancellationRequested ||
            ex.InnerException is TimeoutException) { return null; }
    }
}

public interface ILocalActionInterpreter
{
    bool Enabled { get; }
    Task<int?> SuggestAsync(string request, string passage, IReadOnlyList<string> choices);
}
