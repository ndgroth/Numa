using Microsoft.JSInterop;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

public partial class Read
{
    private sealed record PlaceSample(int Word,bool Listening);
    private CancellationTokenSource placeLifetime=new();
    private SavedPlace? savedPlace;
    private ReadingReminder? placeReminder;
    private string? placeMessage;
    private bool placeLoaded,placeBusy,placeConflict;
    private ReaderPoint? pendingPlace;
    private int placeTurn=-1;

    private bool CanSharePlace=>signedIn && Library.CanSyncPlace && view!=null && view.Personas.Count==0 &&
        !AlternateText && !NeedsConfirmation && !WaitingForNotice;

    private void ResetPlace(bool dispose=false)
    {
        placeLifetime.Cancel();
        placeLifetime.Dispose();
        if (!dispose) placeLifetime=new();
        savedPlace=null;
        placeReminder=null;
        placeTurn=-1;
        pendingPlace=null;
        placeMessage=null;
        placeLoaded=placeBusy=placeConflict=false;
    }

    private static bool PlaceFailure(Exception ex)=>ex is JSException or OperationCanceledException or
        InvalidOperationException or ArgumentException or IOException or TimeoutException or System.Data.Common.DbException
        or System.Text.Json.JsonException;

    private async Task TrackPlaceAsync()
    {
        try
        {
            await JS.InvokeVoidAsync("numaPages.syncPlace",PageKey,CanSharePlace && !placeConflict && savedPlace!=null
                ? savedPlace.Version.ToString("N") : null);
        }
        catch (JSException) { }
    }

    private async Task BindPlaceAsync(ReadingView active,string? key)
    {
        if (!ReferenceEquals(view,active) || key!=PageKey || key==null) return;
        if (!CanSharePlace) { await TrackPlaceAsync(); return; }
        if (!placeLoaded)
        {
            await RefreshPlaceAsync();
            if (!ReferenceEquals(view,active) || key!=PageKey) return;
            StateHasChanged();
        }
        if (placeTurn!=active.History.Count)
        {
            placeTurn=active.History.Count;
            placeReminder=null;
            pendingPlace=null;
        }
        await TrackPlaceAsync();
        if (pendingPlace is { } point && point.Segment==sourceSegment)
        {
            pendingPlace=null;
            await RestorePointAsync(point);
        }
    }

    private async Task RefreshPlaceAsync()
    {
        if (placeBusy || !CanSharePlace || view is not {} active) return;
        var token=placeLifetime.Token;
        placeBusy=true;
        try
        {
            var latest=await Library.PlaceAsync(active,token);
            if (token.IsCancellationRequested || !ReferenceEquals(view,active)) return;
            savedPlace=latest;
            placeTurn=active.History.Count;
            placeReminder=ReaderLibrary.Reminder(active,latest);
            placeLoaded=true;
            placeConflict=false;
            placeMessage=placeReminder!=null ? "Open Previously… to return to your shared position." :
                latest==null ? null : "No shared position for this passage yet.";
        }
        catch (Exception ex) when (PlaceFailure(ex))
        {
            if (!token.IsCancellationRequested) Conflict();
        }
        finally { if (!token.IsCancellationRequested) placeBusy=false; }
        if (!token.IsCancellationRequested) await TrackPlaceAsync();
    }

    private void Conflict()
    {
        placeConflict=true;
        placeMessage="The shared position could not be updated. Check other devices before saving this screen.";
    }

    private async Task TogglePlaceAsync(bool enabled)
    {
        if (busy || placeBusy || !CanSharePlace || view is not {} active) return;
        var token=placeLifetime.Token;
        var key=PageKey;
        placeBusy=true;
        try
        {
            if (enabled)
            {
                if (await JS.InvokeAsync<PlaceSample?>("numaPages.currentPlace",token,key) is not {} point ||
                    key!=PageKey || !ReferenceEquals(active,view)) throw new InvalidOperationException();
                var latest=await Library.SavePlaceAsync(active,sourceSegment,point.Word,point.Listening,
                    savedPlace?.Version ?? Guid.Empty,savedPlace==null,token);
                if (token.IsCancellationRequested || !ReferenceEquals(view,active)) return;
                savedPlace=latest;
                placeMessage="Saved this screen. Other signed-in devices can resume here.";
            }
            else if (savedPlace!=null)
            {
                await Library.ClearPlaceAsync(active,savedPlace.Version,token);
                if (token.IsCancellationRequested) return;
                savedPlace=null;
                placeMessage="Shared position removed.";
            }
            placeLoaded=true;
            placeConflict=false;
            placeReminder=null;
        }
        catch (Exception ex) when (PlaceFailure(ex))
        {
            if (!token.IsCancellationRequested) Conflict();
        }
        finally { if (!token.IsCancellationRequested) placeBusy=false; }
        if (!token.IsCancellationRequested) await TrackPlaceAsync();
    }

    [JSInvokable]
    public async Task<string?> ReaderEngaged(string key,string version,int word,bool listening)
    {
        if (!CanSharePlace || placeConflict || savedPlace==null || key!=PageKey || key!=boundPage ||
            savedPlace.Version.ToString("N")!=version || view is not {} active) return null;
        if (busy || placeBusy || panel!=ReaderTab.Read || review!=null || checkingReview) return version;
        var token=placeLifetime.Token;
        placeBusy=true;
        try
        {
            var latest=await Library.SavePlaceAsync(active,sourceSegment,word,listening,savedPlace.Version,token:token);
            if (token.IsCancellationRequested || key!=PageKey) return null;
            savedPlace=latest;
            placeReminder=null;
            return latest.Version.ToString("N");
        }
        catch (Exception ex) when (PlaceFailure(ex))
        {
            if (!token.IsCancellationRequested)
            {
                Conflict();
                await InvokeAsync(StateHasChanged);
            }
            return null;
        }
        finally { if (!token.IsCancellationRequested) placeBusy=false; }
    }

    private async Task ResumePlaceAsync()
    {
        if (busy || !CanSharePlace || view is not {} active || savedPlace?.Point is not {} point ||
            ReaderLibrary.Reminder(active,savedPlace)==null) return;
        if (sourceSegment!=point.Segment)
        {
            pendingPlace=point;
            await ShowSegment(point.Segment);
        }
        else await RestorePointAsync(point);
    }

    private async Task RestorePointAsync(ReaderPoint point)
    {
        if (savedPlace?.Point!=point || view==null || !CanSharePlace) return;
        try
        {
            if (!await JS.InvokeAsync<bool>("numaPages.resumePlace",PageKey,point.Word,point.Listening))
                throw new InvalidOperationException();
            placeReminder=null;
            placeMessage=point.Listening ? "Press Play to continue from this sentence." : "Your shared position is open.";
        }
        catch (Exception ex) when (PlaceFailure(ex)) { Conflict(); }
    }
}
