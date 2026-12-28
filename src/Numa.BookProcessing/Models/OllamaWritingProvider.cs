using System.Text.Json;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Scoped to StoryWriter. The general IStoryProvider remains the hosted provider for
// media, manuscript import, editorial budgets and separately authorised expansion.
internal sealed class OllamaWritingProvider(OllamaTextClient local, IStoryProvider hosted, bool studio,
    AiCreditAccess? access) : IStoryProvider
{
    // Keep an interactive request and its review on one model. Studio can afford
    // the model change between a literary draft and its independent review.
    public bool Enabled => (access == null || access.Current is { UploadClaimToken: null }) &&
        local.Model(LocalTextTask.Reader) != null;
    public bool UsesLocalWriting => true;

    public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Enabled || task is not (StoryTask.Prose or StoryTask.Reasoning or StoryTask.ActionSelection))
            return Task.FromResult<JsonElement?>(null);
        var route = studio && task == StoryTask.Prose ? LocalTextTask.Draft : LocalTextTask.Reader;
        var data = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
        return local.AskAsync(route, instruction, data, maxTokens, cancellationToken, WritingContract.Schema(task, data));
    }

    public Task<bool> ExpansionReadyAsync(CancellationToken cancellationToken = default) =>
        hosted.ExpansionReadyAsync(cancellationToken);

    public Task<JsonElement?> AskExpansionAsync(StoryTask task, string instruction, object input, JsonElement schema,
        int maxTokens, CancellationToken cancellationToken = default) =>
        hosted.AskExpansionAsync(task, instruction, input, schema, maxTokens, cancellationToken);

    public Task<JsonElement?> AskTreatmentAsync(StoryTask task, string instruction, object input, JsonElement schema,
        int maxTokens, CancellationToken cancellationToken = default)
    {
        // Only a Studio editor requesting an alternative can use the slower
        // word-limited drafting route. Reader treatment permissions stay separate.
        if (!studio) return hosted.AskTreatmentAsync(task, instruction, input, schema, maxTokens, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Enabled || task is not (StoryTask.Prose or StoryTask.Reasoning))
            return Task.FromResult<JsonElement?>(null);
        var route = task == StoryTask.Prose ? LocalTextTask.ConstrainedDraft : LocalTextTask.Reader;
        var other = local.Model(task == StoryTask.Prose ? LocalTextTask.Reader : LocalTextTask.ConstrainedDraft);
        return other == null ? Task.FromResult<JsonElement?>(null) :
            local.AskAsync(route, instruction, input, maxTokens, cancellationToken, schema, distinctFrom: other);
    }
}
