namespace Numa.BookStudio;

internal static class EditionDirectory
{
    internal static void Commit(string stage, string destination)
    {
        foreach (var delay in AtomicRename.Move(stage, destination, CancellationToken.None))
            Thread.Sleep(delay);
    }

    internal static async Task CommitAsync(string stage, string destination, CancellationToken token)
    {
        foreach (var delay in AtomicRename.Move(stage, destination, token))
            await Task.Delay(delay, token);
    }
}

// A Windows watcher can briefly hold either side of a rename. Retry
// only the atomic operation, never the build or the model request.
internal static class AtomicRename
{
    internal static void ReplaceFile(string stage,string destination)
    {
        foreach (var delay in Move(stage,destination,CancellationToken.None,replaceFile:true))
            Thread.Sleep(delay);
    }

    internal static async Task MoveFileAsync(string stage,string destination,bool overwrite,CancellationToken token)
    {
        foreach (var delay in Move(stage,destination,token,replaceFile:true,overwrite:overwrite))
            await Task.Delay(delay,token);
    }

    internal static IEnumerable<int> Move(string stage,string destination,CancellationToken token,bool replaceFile=false,
        bool overwrite=true)
    {
        for (var delay = 25; ; delay *= 2)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (replaceFile) File.Move(stage,destination,overwrite);
                else Directory.Move(stage, destination);
                yield break;
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && delay <= 400 &&
                ex is IOException or UnauthorizedAccessException && (ex.HResult & 0xffff) is 5 or 32 or 33 &&
                (replaceFile ? File.Exists(stage) && !Directory.Exists(destination) && (overwrite || !File.Exists(destination)) :
                    Directory.Exists(stage) && !Path.Exists(destination)))
            {
                // A competing publication, a missing source or a persistent
                // failure must propagate to the caller's normal cleanup.
            }
            yield return delay;
        }
    }
}
