using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class StoryWriter
{
    internal async Task PrepareClassifierAsync(DraftPriority selection,CancellationToken token)
    {
        if (selection.Selected || provider is not ILocalClassifier {ClassifierModel:{} model} classifier) return;
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        using var watch=selection.Observe(()=>
        {
            try { limit.Cancel(); }
            catch (ObjectDisposedException) { } // Completed concurrently with selection.
        });
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        try { await classifier.PrepareClassifierAsync(model,limit.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException or
            InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
    }

    internal async Task<ModelResidency?> ObserveLocalAsync(CancellationToken token)
    {
        if (provider is not IModelResidencyProbe probe) return null;
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMilliseconds(350));
        try { return await probe.ObserveAsync(limit.Token).WaitAsync(limit.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException or System.Text.Json.JsonException)
        { return null; }
    }
}

public sealed partial class ReaderLibrary
{
    private sealed record PreparationOrder : IAgentQuestion<PrefetchPlan>;
    private static string[] VisibleDecisions(ReadingView view,ChoicePage? page,int visible) =>
        view.Choices.Take(StoryEngine.MaximumSuggestions)
            .Where((option,i)=>(visible & (1 << i))!=0 &&
                (page==null || view.ChoiceWindows?.GetValueOrDefault(option.Id) is not { } window ||
                    window.Overlaps(page.Start,page.End)))
            .Select(c=>c.Id).ToArray();
    public void CancelPreparation(ReadingView? view)
    {
        if (view!=null && Preparations.TryGetValue(view,out var queue)) queue.Cancel();
    }

    public void SelectPreparedChoice(ReadingView view, string actionId)
    {
        if (Preparations.TryGetValue(view,out var queue)) queue.Select(view.Id,view.Revision,actionId);
    }

    public async Task PrepareChoicesAsync(ReadingView view, int? part, ChoicePage? page, int visible, int limit,
        CancellationToken cancellationToken = default,int? availableMs=null,bool onBattery=false,PreparationWindow? screen=null)
    {
        var pageStarted=System.Diagnostics.Stopwatch.GetTimestamp();
        cancellationToken.ThrowIfCancellationRequested();
        if (creditAccess == null || view.Snapshot is not { } snapshot || view.Ended ||
            snapshot.Save.Generation is not { PrepareChoices:true, Model:ReadingModelOption.LocalId } settings ||
            !settings.Valid() || view.Personas.Count > 0 || view.ChoiceWindows != null && page == null ||
            snapshot.Save.Moments[^1].Detour != null || view.Generation != settings) return;

        var queue = Preparations.GetOrCreateValue(view);
        (int Start, int End)? bounds = page == null ? null : (page.Start, page.End);
        if (queue.BeginPage(part, bounds) is not long request) return;
        using var registration = cancellationToken.Register(() => queue.CancelPage(request));
        var owner = await OwnerAsync();
        await RequireGenerationAccountAsync(owner);
        cancellationToken.ThrowIfCancellationRequested();
        var saved = snapshot.Save;
        if (view.ReadingEdition is not { } book) return;
        if (saved.State.Preference!=ReaderPreference.Adaptive || screen is not {Valid:true}) screen=null;
        var actions=VisibleDecisions(view,page,visible);
        var key = new ReadingPreparation.Position(owner, saved.State.Id, snapshot.Revision, book.Digest,
            settings, writer.LocalWritingModel, part, bounds);
        var executor=creditAccess.Executor;
        var predictions=creditAccess.Learning is {} learning
            ? await learning.ForReadingAsync(owner,saved.State,cancellationToken) : executor.Predictions;
        var recent=availableMs.HasValue ||
            saved.State.Preference==ReaderPreference.Adaptive && predictions.Enabled(PredictionTask.DraftReuse)
            ? executor.RecentUse(owner,saved.State.Id,book.Digest,key.Model) : default;
        PreparationEstimate? draftEstimate=null;
        PreparationResources? Resources()=>creditAccess.Resources?.Current is {} s ?
            new(s.MeasuredAt,s.CpuPercent,s.RamAvailableBytes,s.VramFreeMiB) : null;
        if (availableMs is int budget)
        {
            var residency=limit>0 && budget>700 ? await writer.ObserveLocalAsync(cancellationToken) : null;
            cancellationToken.ThrowIfCancellationRequested();
            var sample=Resources();
            if (sample!=null && DateTimeOffset.UtcNow-sample.MeasuredAt>TimeSpan.FromSeconds(30)) sample=null;
            int depth=executor.PreparationDepth;
            var execution=executor.PrefetchForecast(key.Model,depth,residency,sample?.VramFreeMiB);
            var next=executor.Scheduler.PlannedNext(owner,saved.State.Id,book.Digest,saved.State.Revision,
                saved.State.SceneId,actions);
            var elapsed=(int)System.Diagnostics.Stopwatch.GetElapsedTime(pageStarted).TotalMilliseconds;
            budget=Math.Max(0,Math.Clamp(budget,0,120000)-elapsed);
            draftEstimate=executor.Scheduler.Forecast(owner,saved.State.Id,key.Model,budget,limit,onBattery,
                depth,sample?.CpuPercent,sample?.RamAvailableBytes,sample?.VramFreeMiB,
                next?.ChapterChange??view.Choices.Any(c=>c.Destination?.Chapter>view.Chapter),recent,residency,predictions:predictions,
                resourceTime:sample?.MeasuredAt,execution:execution,screen:screen,continuation:next);
            limit=draftEstimate.Choices;
        }

        using var planner=new AgentBus(new(owner,saved.State.Id,snapshot.Revision,book.Digest,Guid.NewGuid()),
            executor.Activity,cancellationToken);
        planner.Handle<PreparationOrder,PrefetchPlan>(AgentDirectory.PreparationOrder,
            (_,_,_)=>ValueTask.FromResult(PerformanceOptimizer.Prioritize(book.Book,saved.State,actions,
                predictions,recent,availableMs,limit,draftEstimate,PredictionDomain.For(book))));
        var plan=await ReadingWork.OptionalAsync<PrefetchPlan?>("preparation",
            async ()=>await planner.AskAsync(AgentRole.Orchestrator,new PreparationOrder(),cancellationToken,view.Chapter),
            null,cancellationToken);
        if (plan==null) return;
        await queue.StartAsync(key, plan.Actions, async (id,draft,token) =>
        {
            var submission = new TurnSubmission(Guid.Empty,snapshot.Revision,id,false,null,null) { SourcePart=part };
            if (!settings.Allows(saved.State,submission,null) || ReaderTurn.OffersViewpoint(book,saved,id)) return;
            var current = await store.GetAsync(owner,saved.State.Id,snapshot,token);
            if (current.Revision != snapshot.Revision || current.Save.State.Id!=saved.State.Id ||
                current.Save.EditionDigest!=book.Digest || current.Save.Generation != settings) return;
            var operation=Guid.NewGuid();
            var job = new ReadingJob(owner,saved.State.Id,snapshot.Revision,book.Digest,operation);
            var chapters=chapterPlanning==null ? null : await chapterPlanning.ForTurnAsync(job,book.Book,saved,token);
            using var workScope = new ReadingWork(job,chapters,
                creditAccess.Executor,settings.Model,predictions);
            using var approval = creditAccess.AuthorizeReading(owner,operation,settings.TurnLimitCents,
                saved.State.Id,settings.ReadingLimitCents,ReadingModelOption.LocalId);
            if (!writer.UsesLocalWriting || !writer.Enabled || key.Model != writer.LocalWritingModel) return;
            var local = writer.ForReading(book,saved).ForPreparation(draft,token);
            Reading? projected=null;
            var turn = new ReaderTurn(()=>local, (_,_,_)=>Task.FromResult(new List<ChoiceCard>()), (_,_,_)=>null)
                { PrepareNarrationOnly=true,PreviewNext=next=>projected=next };
            var started=System.Diagnostics.Stopwatch.GetTimestamp();
            await turn.AdvanceAsync(book,saved,submission,null,settings.Mode,page,token:token);
            if (draft.Requested && !token.IsCancellationRequested)
            {
                var elapsed=System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                draft.LeadMs=(long)Math.Clamp(elapsed,0,180000);
                executor.Scheduler.Measured(key.Model,elapsed,draftEstimate,predictions);
                if (plan.Candidates?.FirstOrDefault(c=>c.Id==id) is {} option && !draft.Priority.Selected)
                {
                    predictions.Observe(PredictionTask.ChoiceDuration,option.Work,PredictionTime.Normalize(elapsed),option.Work[0]);
                    if (draft.Verdict is {} approved)
                        predictions.Observe(PredictionTask.ChoiceApproval,option.Work,approved?1:0,draftEstimate?.Execution?.Quality??.9);
                }
                if (projected!=null && id==plan.Actions[0] && draft.HasApproval && !draft.Priority.Selected &&
                    draftEstimate is { OnBattery:false,QueueDepth:0,UnderPressure:false,Outlook.Anomaly:false } estimate &&
                    estimate.Outlook.StopProbability is not >=.5 && estimate.UsefulWindowMs>elapsed+1000 &&
                    executor.PreparationDepth<=1 && Resources()?.Limit(estimate.RecentlyUsed)!=true)
                {
                    draft.Next=PlanNext(book,saved.State,projected,predictions,token);
                    if (draft.Next!=null)
                        executor.Scheduler.NextChoices(owner,key.Reading,estimate,draft.Next.Visible.Length);
                    // A likely choice can produce one review after the turn.
                    // Reserve only spare dwell time and never send a projection.
                    if ((settings.ReviewProfiles || settings.ReviewMemories) && draft.Next!=null &&
                        estimate.UsefulWindowMs>elapsed+3000 && estimate.Execution?.FailureRisk is not >=.5 &&
                        Resources() is { CpuPercent:<85, RamAvailableBytes:>=4_000_000_000 } sample &&
                        sample.Fresh(DateTimeOffset.UtcNow))
                        await writer.PrepareClassifierAsync(draft.Priority,token);
                }
            }
        }, Math.Clamp(limit,0,StoryEngine.MaximumSuggestions),request,executor,Resources,plan.Candidates,screen,pageStarted);
    }

    // At most one extra deterministic transition for a whole page. Never
    // send a projected passage to a provider, save it or reuse it as a turn.
    internal static NextDecision? PlanNext(PublishedBook book,Reading origin,Reading projected,
        PredictionEngine predictions,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (projected.Id!=origin.Id || projected.Revision!=origin.Revision+1 ||
            projected.Revision!=projected.Turns.Count || projected.Branch!=null ||
            projected.Turns.LastOrDefault() is not {} step || ActionTiming.WasInterrupted(step) ||
            book.Book.FindScene(projected.SceneId) is not { Ending:false,Interventions.Count:0 } scene ||
            !NarrativePredictions.SameScope(book.Book,scene,origin.SceneId) ||
            PovChoices.IsPicker(book.Book,scene) || !AuthorialIntegrity.CanRewrite(book.Book,scene)) return null;
        try
        {
            var visible=MenuComposer.Local(book,projected).Select(c=>c.Id).ToArray();
            if (visible.Length is <2 or >StoryEngine.MaximumSuggestions) return null;
            token.ThrowIfCancellationRequested();
            var order=PerformanceOptimizer.Prioritize(book.Book,projected,visible,predictions,default,null,1,
                context:PredictionDomain.For(book));
            if (order.Candidates==null || order.Actions.FirstOrDefault() is not {} preferred) return null;
            var second=StoryEngine.Apply(book.Book,projected,preferred);
            if (second.Branch!=null || ActionTiming.WasInterrupted(second.Turns[^1]) ||
                !NarrativePredictions.SameScope(book.Book,scene,second.SceneId)) return null;
            return new(book.Digest,projected.Revision,scene.Id,visible,preferred,scene.Chapter!=book.Scene(second.SceneId).Chapter);
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    // Called after the guarded save. A click alone, an old receipt, a page
    // switch or a failed write cannot label a menu or any of its drafts.
    private void ConfirmChoice(string owner,PublishedBook book,SavedRun saved,TurnSubmission submission,bool reused,
        PrefetchCandidate[]? observed,long elapsed,ReadingPredictions.PersonalTurn? personal)
    {
        if (Preparation==null || creditAccess==null || submission.ActionId is not {} id) return;
        var settings=saved.Generation??GenerationSettings.Authored;
        if (observed==null && settings is not { PrepareChoices:true, Model:ReadingModelOption.LocalId }) return;
        var position=new ReadingPreparation.Position(owner,saved.State.Id,submission.Revision,book.Digest,settings,
            observed==null ? writer.LocalWritingModel : null,submission.SourcePart,DisplayPage==null ? null : (DisplayPage.Start,DisplayPage.End));
        var selection=observed==null ? Preparation.TakeSelection(position,id) :
            new ReadingPreparation.Selection(position,id,observed,[]);
        if (selection==null ||
            RecordedTurn.At(book.Book,saved,saved.Moments.Count-1) is not { SameViewpoint:true, Typed:false } step ||
            !step.HasVerifiedOrigin(book.Book,saved) || step.Origin.HistoryScope!=step.Destination.HistoryScope ||
            step.Destination.Interventions.Count!=0 || PovChoices.IsPicker(book.Book,step.Destination) ||
            book.Book.ProfileIdentities.At(step.Origin.ViewpointId,null,step.Origin.Chapter)!=
                book.Book.ProfileIdentities.At(step.Destination.ViewpointId,null,step.Destination.Chapter) ||
            step.Turn.Audit is {} audit && audit.Actor!=step.Origin.ViewpointId ||
            ActionTiming.WasInterrupted(step.Turn) || step.Turn.ActionId!=id ||
            step.Turn.Offered is not {Count:>1} menu || selection.Candidates.Any(c=>!menu.Contains(c.Id))) return;
        if (ReadingWork.Current is {} work && work.Identity.Owner==owner && work.Identity.ReadingId==saved.State.Id)
        {
            if (observed==null) creditAccess.Executor.RecordDecision(selection,reused,elapsed);
            if (selection.DecisionMs is int ms && saved.State.Preference==ReaderPreference.Adaptive)
                creditAccess.Executor.Scheduler.Decided(owner,saved.State.Id,ms);
            if (reused && selection.Next is {} next && next.Scene==saved.State.SceneId &&
                next.Revision==saved.State.Revision && next.Digest==book.Digest &&
                saved.Moments[^1].Menu is {} actual && next.Visible.SequenceEqual(actual.Select(c=>c.Id)))
                creditAccess.Executor.Scheduler.RememberNext(owner,saved.State.Id,next);
            selection.Observe(work.Predictions,reused);
            if (personal!=null) personal.Signal=ReadingInterests.Choice(book,step,selection);
        }
    }
}
