namespace Numa.BookStudio;

// A Windows watcher can still hold a newly written file when a verified
// directory is renamed. Retry only the atomic rename, never the build.
internal static class EditionDirectory
{
    internal static void Commit(string stage, string destination)
    {
        foreach (var delay in Rename(stage, destination, CancellationToken.None))
            Thread.Sleep(delay);
    }

    internal static async Task CommitAsync(string stage, string destination, CancellationToken token)
    {
        foreach (var delay in Rename(stage, destination, token))
            await Task.Delay(delay, token);
    }

    private static IEnumerable<int> Rename(string stage, string destination, CancellationToken token)
    {
        for (var delay = 25; ; delay *= 2)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                Directory.Move(stage, destination);
                yield break;
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && delay <= 400 &&
                ex is IOException or UnauthorizedAccessException && (ex.HResult & 0xffff) is 5 or 32 or 33 &&
                Directory.Exists(stage) && !Path.Exists(destination))
            {
                // A competing publication, a missing source or a persistent
                // failure must propagate to the caller's normal cleanup.
            }
            yield return delay;
        }
    }
}
