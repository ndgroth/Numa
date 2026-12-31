using System.Text.Json;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Scoped to StoryWriter. The general IStoryProvider remains the hosted provider for
// media, manuscript import, editorial budgets and separately authorised expansion.
internal sealed class LlamaWritingProvider(LlamaTextClient local, IStoryProvider hosted, bool studio,
    AiCreditAccess? access,InferenceGateway? gateway=null,bool explicitOnly=false) : IStoryProvider, IModelResidencyProbe, ILocalClassifier
{
    // Keep an interactive request and its review on one model. Studio can afford
    // the model change between a literary draft and its independent review.
    public bool Enabled => (access == null || access.Current is { UploadClaimToken: null }) &&
        (UsesLocalWriting ? local.Model(LocalTextTask.Reader) != null : hosted.Enabled);
    public bool UsesLocalWriting => studio || access?.Current==null ||
        access.Current.Model==ReadingModelOption.LocalId || !explicitOnly && access.Current.Model==null;
    public bool DefaultWritingIsLocal=>studio || !explicitOnly;
    public string? LocalWritingModel => local.Model(LocalTextTask.Reader);

    public string? ClassifierModel => !studio && Enabled &&
        access?.Current is { ReadingId:not null, Model:ReadingModelOption.LocalId, UploadClaimToken:null } &&
        local.Model(LocalTextTask.Predictive) is {} alias && alias!=LocalWritingModel ? alias : null;

    public Task<bool> PrepareClassifierAsync(string model,CancellationToken token) =>
        model!=ClassifierModel ? Task.FromResult(false) :
            gateway?.PrepareClassifierAsync(model,token) ?? local.PrepareClassifierAsync(model,token);

    public Task<JsonElement?> ClassifyAsync(string model,string instruction,JsonElement input,int maxTokens,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (model!=ClassifierModel || !WritingContract.Classification(instruction,input,maxTokens) ||
            WritingContract.Schema(StoryTask.Reasoning,input) is not {} schema)
            return Task.FromResult<JsonElement?>(null);
        return gateway?.AskAsync(model,instruction,input,maxTokens,schema,token) ??
            local.AskAsync(LocalTextTask.Predictive,instruction,input,maxTokens,token,schema,expectedModel:model);
    }

    public Task<ModelResidency?> ObserveAsync(CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        return studio || !UsesLocalWriting || access?.Current?.UploadClaimToken != null
            ? Task.FromResult<ModelResidency?>(null) : gateway?.ObserveAsync(LocalWritingModel,token) ?? local.ObserveAsync(token);
    }

    public async Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken cancellationToken = default)
    {
        if (studio || access == null) return [];
        var choices = await hosted.ReadingModelsAsync(cancellationToken);
        if (local.Model(LocalTextTask.Reader) is not { } model || (gateway==null ?
            !await local.ReaderAvailableAsync(cancellationToken) : await gateway.ObserveAsync(model,cancellationToken)==null))
            return choices;
        return [new(ReadingModelOption.LocalId, model, true), .. choices];
    }

    public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Enabled || task is not (StoryTask.Prose or StoryTask.Reasoning or StoryTask.ActionSelection))
            return Task.FromResult<JsonElement?>(null);
        if (!UsesLocalWriting)
            return hosted.AskStoryAsync(task, instruction, input, maxTokens, cancellationToken);
        var route = studio && task == StoryTask.Prose ? LocalTextTask.Draft : LocalTextTask.Reader;
        var data = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
        if (!studio && gateway!=null)
            return gateway.AskAsync(LocalWritingModel!,instruction,data,maxTokens,WritingContract.Schema(task,data),cancellationToken);
        return local.AskAsync(route, instruction, data, maxTokens, cancellationToken, WritingContract.Schema(task, data),
            studioWriting: studio && task is StoryTask.Prose or StoryTask.Reasoning);
    }

    public Task<bool> ExpansionReadyAsync(CancellationToken cancellationToken = default) =>
        hosted.ExpansionReadyAsync(cancellationToken);

    public Task<JsonElement?> AskExpansionAsync(StoryTask task, string instruction, object input, JsonElement schema,
        int maxTokens, CancellationToken cancellationToken = default) =>
        access?.Current?.Model == ReadingModelOption.LocalId ? Task.FromResult<JsonElement?>(null) :
            hosted.AskExpansionAsync(task, instruction, input, schema, maxTokens, cancellationToken);

    public Task<JsonElement?> AskTreatmentAsync(StoryTask task, string instruction, object input, JsonElement schema,
        int maxTokens, CancellationToken cancellationToken = default)
    {
        // Only a Studio editor requesting an alternative can use the slower
        // word-limited drafting route. Reader treatment permissions stay separate.
        if (!studio) return access?.Current?.Model == ReadingModelOption.LocalId ? Task.FromResult<JsonElement?>(null) :
            hosted.AskTreatmentAsync(task, instruction, input, schema, maxTokens, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Enabled || task is not (StoryTask.Prose or StoryTask.Reasoning))
            return Task.FromResult<JsonElement?>(null);
        var route = task == StoryTask.Prose ? LocalTextTask.ConstrainedDraft : LocalTextTask.Reader;
        var other = local.Model(task == StoryTask.Prose ? LocalTextTask.Reader : LocalTextTask.ConstrainedDraft);
        return other == null ? Task.FromResult<JsonElement?>(null) :
            local.AskAsync(route, instruction, input, maxTokens, cancellationToken, schema, distinctFrom: other,
                studioWriting: true);
    }
}
