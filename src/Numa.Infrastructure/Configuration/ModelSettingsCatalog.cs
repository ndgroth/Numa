using System.Collections.Frozen;

namespace Numa.Web.Services;

public sealed class ModelSettingsCatalog(IModelSettingsRepository store, TimeProvider clock) : IModelTaskSettings
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim refreshLock = new(1, 1);
    private FrozenDictionary<StoryTask, ModelTaskSettings> snapshot = FrozenDictionary<StoryTask, ModelTaskSettings>.Empty;
    private long refreshedAt;

    public async Task InitializeAsync(CancellationToken cancellationToken = default) =>
        await RefreshAsync(force: true, cancellationToken);

    public async Task<ModelTaskSettings> GetAsync(StoryTask task, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(task)) throw new ArgumentOutOfRangeException(nameof(task));
        if (NeedsRefresh()) await RefreshAsync(force: false, cancellationToken);
        return Volatile.Read(ref snapshot)[task];
    }

    private bool NeedsRefresh()
    {
        var stamp = Interlocked.Read(ref refreshedAt);
        return Volatile.Read(ref snapshot).Count == 0 || clock.GetElapsedTime(stamp) >= RefreshInterval;
    }

    private async Task RefreshAsync(bool force, CancellationToken token)
    {
        await refreshLock.WaitAsync(token);
        try
        {
            if (!force && !NeedsRefresh()) return;
            var settings = await store.GetAllModelSettingsAsync(token);
            Volatile.Write(ref snapshot, settings.ToFrozenDictionary());
            Interlocked.Exchange(ref refreshedAt, clock.GetTimestamp());
        }
        finally { refreshLock.Release(); }
    }
}
