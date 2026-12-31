using Microsoft.JSInterop;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

public partial class Read
{
    private CancellationTokenSource? arrivalStop, pageStop;
    private Task arrivalWork = Task.CompletedTask;
    private Task pageWork = Task.CompletedTask;
    private (string Key,int Start,int End,int Mask)? preparedPage;
    private int pageLimit, pageBudget;

    private object? PreparationOptions(ReadingView current)
    {
        if (AlternateText || CurrentSegment?.AfterParagraph != null || current.Ended ||
            current.Generation is not { Mode:GenerationMode.FullyDynamic, PrepareChoices:true, Model:ReadingModelOption.LocalId })
            return null;
        return current.Choices.Take(4).Select(c=>new
        {
            adaptive=current.Preference==ReaderPreference.Adaptive,
            terms = CurrentSegment == null ? ReaderSubjects.Terms(c.Label).ToArray() : [],
            window = current.ChoiceWindows?.GetValueOrDefault(c.Id)
        }).ToArray();
    }

    private void StopPage()
    {
        pageStop?.Cancel();
        pageStop?.Dispose();
        pageStop = null;
        preparedPage = null;
        pageWork = Task.CompletedTask;
    }

    private void StopPreparing()
    {
        StopMediaEstimate();
        StopPage();
        arrivalStop?.Cancel();
        arrivalStop?.Dispose();
        arrivalStop = null;
        Library.CancelPreparation(view);
    }

    private void StartArrivalReview(ReadingView active)
    {
        if (!active.CanReviewArrival || AlternateText || CurrentSegment?.AfterParagraph != null ||
            arrivalStop != null || busy || checkingReview || review != null) return;
        arrivalStop = new(TimeSpan.FromMinutes(2));
        arrivalWork = ReviewAsync(arrivalStop.Token);
        async Task ReviewAsync(CancellationToken token)
        {
            try
            {
                var reviewed = await Library.ReviewArrivalAsync(active,token);
                if (!ReferenceEquals(active,view) || ReferenceEquals(reviewed,active)) return;
                if (await SetViewAsync(reviewed)) StateHasChanged();
            }
            catch (Exception ex) when (OptionalFailure(ex)) { }
        }
    }

    private static bool OptionalFailure(Exception error) => ReadingFailure.IsInterruption(error) ||
        error is OperationCanceledException or TimeoutException or KeyNotFoundException or AiCreditsException or
            InvalidOperationException or HttpRequestException or InvalidDataException or System.Text.Json.JsonException;

    [JSInvokable]
    public Task PrepareReadingPage(string key, int start, int end, int mask, int limit, int availableMs, bool onBattery)
        => PrepareReadingWindow(key,start,end,mask,limit,availableMs,onBattery,null);

    [JSInvokable]
    public Task PrepareReadingWindow(string key,int start,int end,int mask,int limit,int availableMs,bool onBattery,
        PreparationWindow? screen)
    {
        if (key != PageKey || key != boundPage || view is not { } current || busy || advancing || checkingReview ||
            review != null || AlternateText || NeedsConfirmation || WaitingForNotice || CurrentSegment?.AfterParagraph != null)
            return Task.CompletedTask;
        if (limit > 0) StartArrivalReview(current);
        if (!current.Generation.PrepareChoices) return Task.CompletedTask;
        mask &= (1 << Math.Min(current.Choices.Count,4))-1;
        limit = Math.Clamp(limit,0,onBattery ? 1 : 4);
        availableMs = Math.Clamp(availableMs,0,120000);
        if (limit == 0 || mask == 0 || start < 0 || end <= start || panel == ReaderTab.Explore)
        {
            StopPage();
            Library.CancelPreparation(current);
            return Task.CompletedTask;
        }
        var page = (key,start,end,mask);
        // A visible journal or map can extend the time for an existing page.
        // Never start from a hidden menu or interrupt a useful draft to do so.
        var same = preparedPage == page && pageStop is { IsCancellationRequested:false };
        if (!same && panel != ReaderTab.Read) return Task.CompletedTask;
        if (same && limit == pageLimit && availableMs <= pageBudget) return Task.CompletedTask;
        if (!same || limit < pageLimit) StopPage();
        pageStop ??= new();
        preparedPage = page;
        pageLimit = limit;
        pageBudget = availableMs;
        return pageWork = PrepareAsync(current, key, start, end, mask, limit, availableMs, onBattery, pageWork, pageStop.Token,screen);
    }

    private async Task PrepareAsync(ReadingView current,string key,int start,int end,int mask,int limit,
        int availableMs,bool onBattery,Task previous,CancellationToken token,PreparationWindow? screen)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            await previous.WaitAsync(token);
            await arrivalWork.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (busy || advancing || checkingReview || review != null || panel == ReaderTab.Explore ||
                key != PageKey || key != boundPage || !ReferenceEquals(view,current)) return;
            var elapsed = (int)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var remaining = availableMs - elapsed;
            if (remaining <= 0) return;
            if (screen is { ElapsedMs:>=0 and <=120000 })
                screen=screen with {ElapsedMs=Math.Min(120000,screen.ElapsedMs+elapsed)};
            await Library.PrepareChoicesAsync(current, InputPart, current.ChoiceWindows == null ? null : new(start,end),
                mask, limit, token, availableMs:remaining, onBattery:onBattery,screen:screen);
        }
        catch (Exception ex) when (OptionalFailure(ex)) { }
    }
}
