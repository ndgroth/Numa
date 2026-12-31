using Numa.Web.Services;

namespace Numa.BookStudio;

internal sealed partial class LlamaTextClient
{
    private readonly ModelStarts starts = new();
    private int preparing;

    // Coalesce overlapping guesses. A prewarm never submits a generation or
    // holds a writer slot. Real work still verifies the model on dispatch.
    internal async Task<bool> PrepareClassifierAsync(string model,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (model!=Model(LocalTextTask.Predictive) || model==Model(LocalTextTask.Reader) ||
            Interlocked.CompareExchange(ref preparing,1,0)!=0) return false;
        try
        {
            using var client=factory.CreateClient(LlamaProfileReader.ClientName);
            return await LlamaServer.WarmAsync(client,model,token);
        }
        finally { Volatile.Write(ref preparing,0); }
    }

    // Called explicitly by the local reader scheduler or a requested local
    // trial. Neither discovery nor construction issues a residency check.
    internal async Task<ModelResidency?> ObserveAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Model(LocalTextTask.Reader) is not { } model) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        ModelResidency? sample = null;
        try
        {
            sample = await ObserveRouterAsync(model,limit.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        catch (Exception ex) when (Unavailable(ex)) { }
        token.ThrowIfCancellationRequested();
        if (model != Model(LocalTextTask.Reader)) return null;
        return sample ?? LocalResidency.Unknown("llama.cpp",model);
    }

    private async Task<ModelResidency?> ObserveRouterAsync(string model,CancellationToken token)
    {
        using var client=factory.CreateClient(LlamaProfileReader.ClientName);
        if (client.BaseAddress is not { IsLoopback:true, UserInfo.Length:0 }) return null;
        var sample=await LlamaServer.ResidencyAsync(client,model,token);
        return sample?.Model==model ? starts.Observe(model,sample) : null;
    }
}
