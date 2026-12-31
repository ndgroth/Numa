using System.Collections.Concurrent;
using System.Text.Json;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

// Identical prompts and action IDs are intentional. The reading, rather than
// the title, account, model, or words of a prompt, owns its pending work.
internal static class ReadingIsolationChecks
{
    private const int Owners = 200, LocalReadings = 240, HostedReadings = 24;
    private const string Hosted = "fixture/reader";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(40);
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed record Visit(string Owner, ReaderLibrary Library, ReadingView Opening, string? Wording)
    {
        internal ConcurrentQueue<(ReadingJob Job, StoryTask Task, bool Background)> Calls { get; } = new();
        internal TaskCompletionSource Started { get; } = Signal();
        internal TaskCompletionSource Waiting { get; } = Signal();
        internal ConcurrentQueue<ReadingStage> Progress { get; } = new();
        internal Task Prepare() => Library.PrepareChoicesAsync(Opening,null,null,1,1);
        internal Task<ReadingView> Commit()
        {
            var choice = Wording == null ? "sail" : Opening.Choices.Single().Id;
            Library.SelectPreparedChoice(Opening,choice);
            return Library.WithProgress(stage =>
            {
                Progress.Enqueue(stage);
                if (stage==ReadingStage.FinishingPassage) Waiting.TrySetResult();
            }).WithSnapshot(Opening).ChooseAsync(Opening.Id,Opening.Revision,choice,Opening.SubmissionId);
        }
    }

    private sealed class Model(AiCreditAccess credit) : IStoryProvider
    {
        internal readonly Dictionary<Guid,Visit> Visits = [];
        internal readonly TaskCompletionSource ReleaseLocal = Signal(), ReleaseHosted = Signal();
        public bool Enabled => credit.Current != null;
        public bool UsesLocalWriting => credit.Current?.Model==ReadingModelOption.LocalId;
        public string LocalWritingModel => "device";
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken token=default) =>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new(ReadingModelOption.LocalId,"Device",true),
                new(Hosted,"Hosted fixture",false)]);

        public async Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            var charge=credit.Current ?? throw new InvalidOperationException("Request without a spending scope.");
            var job=ReadingWork.Current?.Identity ?? throw new InvalidOperationException("Request without a reading.");
            var visit=Visits[job.ReadingId];
            var view=visit.Opening;
            var local=visit.Wording!=null;
            var preparing=local && cancellationToken.CanBeCanceled;
            Check.That(job.Owner==visit.Owner && job.Revision==view.Revision+(local ? 0 : 1) &&
                job.EditionDigest==view.ReadingEdition!.Digest && job.Operation!=Guid.Empty &&
                (job.Operation==view.SubmissionId)!=preparing && charge.Operation==job.Operation &&
                charge.Owner==job.Owner && charge.ReadingId==job.ReadingId && charge.Model==view.Generation.Model &&
                charge.MaximumCents==view.Generation.TurnLimitCents && charge.ReadingLimitCents==view.Generation.ReadingLimitCents,
                "A provider received the wrong reading, edition, revision, owner, operation or spending limits.");
            visit.Calls.Enqueue((job,task,cancellationToken.CanBeCanceled));
            visit.Started.TrySetResult();
            await (local ? ReleaseLocal : ReleaseHosted).Task.WaitAsync(Limit,cancellationToken);
            await Task.Yield();
            Check.That(credit.Current==charge && ReadingWork.Current?.Identity==job,
                "A suspended request resumed under another reading.");
            if (local)
                return task==StoryTask.Prose ? JsonSerializer.SerializeToElement(new { passage=visit.Wording }) :
                    WritingQualityChecks.Approval;

            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(task==StoryTask.Reasoning && cancellationToken.CanBeCanceled &&
                data.GetProperty("passage").GetString()==view.ReadingEdition!.Scene("east").Passage,
                "A hosted model received an uncommitted passage or a speculative choice.");
            return data.TryGetProperty("candidates",out var candidates)
                ? JsonSerializer.SerializeToElement(new { relation="promise-kept",
                    candidate=candidates[0].GetProperty("number").GetInt32(),quote=data.GetProperty("passage").GetString() })
                : JsonSerializer.SerializeToElement(new { approved=true });
        }
    }

    internal static async Task RunAsync()
    {
        var catalog=ProviderAccountingChecks.CreateCatalog();
        var other=UnmarkedMemoryChecks.Catalog();
        var store=new MemoryStore();
        var access=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var model=new Model(access);
        var writer=new StoryWriter(model);
        var menus=new MenuComposer(model,access);
        var local=new List<Visit>();
        var hosted=new List<Visit>();
        async Task<Visit> Open(ReaderLibrary reader,string owner,string title,int number,string? wording)
        {
            var start=await reader.StartAsync(title);
            var settings=new GenerationSettings(GenerationMode.FullyDynamic,20+number%10,100+number)
            {
                Model=wording==null ? Hosted : ReadingModelOption.LocalId,
                PrepareChoices=wording!=null, ReviewMemories=wording==null
            };
            var view=await reader.SetGenerationAsync(start.Id,start.Revision,settings);
            var visit=new Visit(owner,reader,view,wording);
            model.Visits.Add(view.Id,visit);
            return visit;
        }
        for (int i=0;i<Owners;i++)
        {
            var owner=$"isolation-{i}";
            var book=catalog.Latest.Single().Book.Id;
            var account=await store.BookOwnerAsync(owner,book);
            var reader=new ReaderLibrary(catalog,store,account,writer,menus,access);
            local.Add(await Open(reader,owner,book,i,"The hatch shut with a soft click."));
            if (i<LocalReadings-Owners)
                local.Add(await Open(reader,owner,book,Owners+i,"The hatch shut with a sharp click."));
            if (i<HostedReadings)
            {
                var second=other.Latest.Single().Book.Id;
                await store.GrantBookAsync(owner,second,default);
                hosted.Add(await Open(new(other,store,account,writer,menus,access),owner,second,i,null));
            }
        }
        Check.That(model.Visits.Count==LocalReadings+HostedReadings && model.Visits.Values
            .Select(s=>s.Opening.SubmissionId).Distinct().Count()==model.Visits.Count,
            "Concurrent personal readings need unique reading and submission IDs.");

        var held=local[0];
        var sibling=local[1];
        var stranger=local[2];
        await Check.ThrowsAsync<KeyNotFoundException>(()=>stranger.Library.GetAsync(held.Opening.Id),
            "Another owner read the opening with just its ID.");
        await Check.ThrowsAsync<KeyNotFoundException>(()=>stranger.Library.WithSnapshot(held.Opening)
            .ChooseAsync(held.Opening.Id,held.Opening.Revision,held.Opening.Choices.Single().Id,held.Opening.SubmissionId),
            "An unrelated account committed a turn from another reading's snapshot.");

        var first=held.Prepare();
        await held.Started.Task.WaitAsync(Limit);
        var preparing=local.Skip(1).Select(v=>v.Prepare()).Append(first).ToArray();
        // The second view belongs to exactly the same ReaderLibrary instance.
        sibling.Library.CancelPreparation(sibling.Opening);
        stranger.Library.SelectPreparedChoice(held.Opening,"not-offered");
        stranger.Library.CancelPreparation(held.Opening);
        var submitting=held.Commit();
        try
        {
            await held.Waiting.Task.WaitAsync(Limit);
            Check.That(!submitting.IsCompleted && local.Skip(1).All(v=>v.Progress.IsEmpty),
                "Another selection cancelled the running action or inherited its progress.");
            await CheckHostedAsync(hosted,model);
        }
        finally { model.ReleaseLocal.TrySetResult(); }
        await Task.WhenAll(preparing).WaitAsync(Limit);
        var selected=await submitting.WaitAsync(Limit);
        Check.That(selected.Ended && held.Progress.Count(s=>s==ReadingStage.FinishingPassage)==1 &&
            sibling.Calls.IsEmpty && local.Skip(2).All(v=>v.Calls.Count==2) &&
            local.SelectMany(v=>v.Calls.Select(c=>c.Job.Operation)).Distinct().Count()==LocalReadings-1,
            "A cancellation, operation token or draft crossed a reading boundary.");
        foreach (var visit in local.Skip(1))
        {
            var unchanged=await visit.Library.GetAsync(visit.Opening.Id);
            Check.That(unchanged.Revision==visit.Opening.Revision && unchanged.History.Count==1 &&
                unchanged.Minute==visit.Opening.Minute && unchanged.Generation==visit.Opening.Generation &&
                await visit.Library.ReadingSpendAsync(unchanged.Id)==0,
                "Preparing or committing a neighbouring reading changed progress, preferences or spend.");
        }
        await Task.WhenAll(local.Select(async visit =>
        {
            await Task.Yield();
            var result=visit==held ? selected : await visit.Commit();
            var replay=await visit.Commit();
            var loaded=await visit.Library.GetAsync(visit.Opening.Id);
            var calls=visit.Calls.ToArray();
            Check.That(result.Id==visit.Opening.Id && result.Revision==visit.Opening.Revision+1 &&
                result.Ended && result.History.Count==2 && result.Paragraphs.First()==visit.Wording &&
                replay.Revision==result.Revision && loaded.Paragraphs.SequenceEqual(result.Paragraphs) &&
                loaded.Generation==visit.Opening.Generation && await visit.Library.ReadingSpendAsync(result.Id)==0 &&
                calls.Length==2 && calls[0].Job==calls[1].Job && calls[0].Task==StoryTask.Prose &&
                calls[1].Task==StoryTask.Reasoning && calls.All(c=>c.Background==(visit!=sibling)) &&
                (visit==held || !visit.Progress.Contains(ReadingStage.FinishingPassage)),
                "A reading reused another draft, repeated a charge or lost its own selection.");
        })).WaitAsync(Limit);
        Check.That(access.Current==null && ReadingWork.Current==null,"The caller retained a reader's work or credit scope.");
        Console.WriteLine($"Passed {LocalReadings} local readings for {Owners} owners and {HostedReadings} independent mock reviews.");
    }

    private static async Task CheckHostedAsync(IReadOnlyList<Visit> visits, Model model)
    {
        var arrivals=await Task.WhenAll(visits.Select(async visit =>
        {
            await visit.Prepare();
            return await visit.Commit();
        })).WaitAsync(Limit);
        Check.That(arrivals.All(v=>v.CanReviewArrival) && visits.All(v=>v.Calls.IsEmpty),
            "A hosted review ran before the selected arrival was saved.");
        using var cancel=new CancellationTokenSource();
        var reviews=visits.Select((v,i)=>v.Library.ReviewArrivalAsync(arrivals[i],i==0 ? cancel.Token : default)).ToArray();
        try
        {
            await Task.WhenAll(visits.Select(v=>v.Started.Task)).WaitAsync(Limit);
            cancel.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(()=>reviews[0].WaitAsync(Limit),
                "Cancelling one hosted reading did not release its own review.");
            Check.That(reviews.Skip(1).All(t=>!t.IsCompleted),"One cancellation stopped another owner's review.");
        }
        finally { model.ReleaseHosted.TrySetResult(); }
        await Task.WhenAll(reviews.Skip(1)).WaitAsync(Limit);
        for (int i=0;i<visits.Count;i++)
        {
            var visit=visits[i];
            await visit.Library.ReviewArrivalAsync(arrivals[i],default);
            var saved=await visit.Library.GetAsync(arrivals[i].Id);
            Check.That(saved.History.Count==arrivals[i].History.Count &&
                saved.Revision==arrivals[i].Revision+(i==0 ? 0 : 1) && saved.Connections.Count==(i==0 ? 0 : 1) &&
                visit.Calls.Count==(i==0 ? 1 : 2) && visit.Calls.All(c=>c.Job.Operation==visit.Opening.SubmissionId),
                "An arrival was billed twice, annotated the wrong reading or survived cancellation.");
        }
    }
}
