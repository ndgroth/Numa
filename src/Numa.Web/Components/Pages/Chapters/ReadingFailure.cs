using System.Data.Common;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

internal static class ReadingFailure
{
    internal static bool IsInterruption(Exception error) => error is DbException or IOException or TimeoutException;
}

// Keep a failed save separate from ordinary validation feedback. Changing
// panels must not dismiss a pending check or enable another submission.
internal sealed class ReadingRecovery
{
    public bool Interrupted { get; private set; }
    public bool Checking { get; private set; }
    public bool Blocked => Interrupted || Checking;
    public string? Status => Checking ? "Checking…" : Interrupted ? "Unconfirmed" : null;

    public void Interrupt() => Interrupted = true;

    public async Task<ReadingView?> LoadAsync(ReaderLibrary library, Guid id, ReadingView? previous)
    {
        if (Checking) return null;
        Checking = true;
        try
        {
            var result = previous is null ? await library.OpenAsync(id) : await library.WithSnapshot(previous).GetAsync(id);
            Interrupted = false;
            return result;
        }
        catch (Exception ex) when (ReadingFailure.IsInterruption(ex))
        {
            Interrupted = true;
            return null;
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
        {
            Interrupted = false;
            throw;
        }
        finally { Checking = false; }
    }

    public static bool Changed(ReadingView previous, ReadingView current) =>
        Read.DraftScope(previous, 0) != Read.DraftScope(current, 0) ||
        previous.Ended != current.Ended || (previous.Personas.Count == 0) != (current.Personas.Count == 0);
}
