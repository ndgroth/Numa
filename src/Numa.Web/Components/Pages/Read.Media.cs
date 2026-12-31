using Microsoft.JSInterop;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

public partial class Read
{
    private CancellationTokenSource? mediaStop;

    private void StopMediaEstimate()
    {
        mediaStop?.Cancel();
        mediaStop?.Dispose();
        mediaStop=null;
    }

    [JSInvokable]
    public async Task EstimateReadingMedia(string key,int start,int end)
    {
        if (view is not { Personas.Count:0 } current || key!=PageKey || key!=boundPage || busy ||
            !signedIn || AlternateText || NeedsConfirmation || WaitingForNotice || review!=null ||
            checkingReview || panel!=ReaderTab.Read || advancing || start<0 || end<=start || end-start>8192) return;
        StopMediaEstimate();
        var stop=mediaStop=new(TimeSpan.FromSeconds(8));
        try { await Library.EstimateMediaAsync(current,new(sourceSegment,start,end),stop.Token); }
        catch (Exception ex) when (OptionalFailure(ex) || ex is UnauthorizedAccessException) { }
        finally
        {
            if (ReferenceEquals(mediaStop,stop)) { mediaStop=null; stop.Dispose(); }
        }
    }

    private async Task<ReadingAiActivity> LoadMediaActivityAsync(ReadingView current,CancellationToken token)
    {
        var key=PageKey;
        MediaWindow? page=null;
        if (!AlternateText && key!=null && await ChoicePageAsync(key) is { } visible && key==PageKey &&
            current.Id==view?.Id && current.Revision==view.Revision)
            page=new(sourceSegment,visible.Start,visible.End);
        token.ThrowIfCancellationRequested();
        return await Library.AiActivityAsync(current,token,page);
    }
}
