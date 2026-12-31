using Microsoft.JSInterop;

namespace Numa.Checks;

// Static HTML rendering injects JS services but must never invoke browser code.
internal sealed class StaticRenderJs : IJSRuntime
{
    public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new NotSupportedException();
    public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new NotSupportedException();
}
