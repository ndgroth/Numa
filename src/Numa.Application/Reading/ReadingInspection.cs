using Numa.Core;

namespace Numa.Web.Services;

public sealed record CharacterInspection(string Name,string Toward,CharacterConsciousness Mind)
{
    public RelationshipJourney? Journey { get; init; }
    public IReadOnlyList<InformationPath> Paths { get; init; }=[];
    public IReadOnlyList<ProfileBelief> Accounts { get; init; }=[];
}
public sealed record ChapterInspection(int Chapter,int Dependencies,int AdjustedOpenings,int SentenceHints);
public sealed record EditionRevision(int Chapter,int Cause,int Updated,int Adjustments,string Status);
public sealed record ReadingEconomics(int Decisions,int Chapters,int TotalChapters,long? Cents,
    decimal? PerDecision,decimal? PerChapter,decimal? ProjectedTotal,decimal? PerHour);
public sealed record ProseDifference(int Turn,int Chapter,string Before,string After);
public sealed record QualityFinding(string Name,string Observation,string Guidance,int Occurrences);
public sealed record OperationalAlert(string Severity,string Area,string Detail);
public sealed record HostRecoveryEvent(DateTimeOffset At,string Kind,int? RecoveryMs);
public sealed record WorkerHealth(string Host,string State,DateTimeOffset HeartbeatUtc,int Restarts,
    IReadOnlyList<HostRecoveryEvent> Events);
public interface IWorkerHealthSource
{
    Task<IReadOnlyList<WorkerHealth>> SnapshotAsync(CancellationToken token);
}
public sealed record DeliverySummary(Guid Id,Guid Conversation,Guid? Parent,string Sender,string Recipient,
    string Topic,int Revision,string Status,int Attempt,DateTimeOffset Started,DateTimeOffset? Completed);
public sealed record PersonalInfluence(string Task,long? ReaderSamples,long ReadingSamples,
    double ReaderWeight,double ReadingWeight)
{
    public int Comparisons { get; init; }
    public double? GeneralError { get; init; }
    public double? ReaderError { get; init; }
    public double? ReadingError { get; init; }
}

public sealed record ReadingInspection(Guid ReadingId,string Edition,int Revision,int Turns,bool Isolated,
    ResourceSample? Resources,ReadingStorage? Storage,IReadOnlyList<NarrativeThread> Threads,
    IReadOnlyList<CharacterInspection> Characters,IReadOnlyList<CausalLink> Causes,
    IReadOnlyList<ChapterInspection> Chapters,IReadOnlyList<ProseDifference> Edits,
    IReadOnlyList<QualityFinding> Quality)
{
    public IReadOnlyList<EvaluationCase> Evaluations { get; init; }=[];
    public LearningOverview? Learning { get; init; }
    public IReadOnlyList<DeliverySummary> Deliveries { get; init; }=[];
    public IReadOnlyList<WorkerHealth> Workers { get; init; }=[];
    public bool RecoveryUnavailable { get; init; }
    public ReadingInterests? Interests { get; init; }
    public PreparationOutlook? Outlook { get; init; }
    public IReadOnlyList<PersonalInfluence> PersonalPredictions { get; init; }=[];
    public PreparationPerformance? LearningPerformance { get; init; }
    public IReadOnlyList<ModelPerformance> ModelPerformance { get; init; }=[];
    public IReadOnlyList<VoiceExcerpt> Voices { get; init; }=[];
    public IReadOnlyList<CapabilityHealth> IntegrationHealth { get; init; }=[];
    public IReadOnlyList<AgentContact> Contacts { get; init; }=[];
    public IReadOnlyList<CoverageSignal> EditionSignals { get; init; }=[];
    public IReadOnlyList<OperationalAlert> Alerts { get; init; }=[];
    public IReadOnlyList<ReadingOmission> Omissions { get; init; }=[];
    public IReadOnlyList<DivergenceArea> Changes { get; init; }=[];
    public NarrativeAssessment? Assessment { get; init; }
    public ConsequenceAssessment? Impact { get; init; }
    public int Horizon { get; init; }
    public string Coverage { get; init; }="Unavailable";
    public IReadOnlyList<AgentCheckpoint> Checkpoints { get; init; }=[];
    public ReadingEconomics? Economics { get; init; }
    public HostedReconciliation? Reconciliation { get; init; }
    public ModelResidency? Residency { get; init; }
    public IReadOnlyList<EditionRevision> EditionWork { get; init; }=[];
    public int? PlanRevision { get; init; }
    public int? PlanBytes { get; init; }
    public int ActiveWorkers { get; init; }
    public int PendingReadings { get; init; }
}

public sealed partial class ReaderLibrary
{
    private sealed record CompareWording : IAgentQuestion<IReadOnlyList<EvaluationCase>>;
    public const string LocalDeveloperClaim="numa.local-developer";

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage","BL0013",Justification="Verify the live local developer connection for every inspection.")]
    public async Task<ReadingInspection> InspectAiAsync(ReadingView view,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var user=(await identity.GetAuthenticationStateAsync()).User;
        if (!user.HasClaim(LocalDeveloperClaim,"true") || !user.HasClaim("numa.account","true") ||
            await ActivityScopeAsync(view,token) is not { } scope)
            throw new UnauthorizedAccessException("This inspection requires a local developer session.");
        var row=await store.GetAsync(scope.Owner,view.Id,view.Snapshot,token);
        CheckRevision(row,view.Revision);
        var save=row.Save;
        var state=save.State;
        if (state.Id!=view.Id || save.EditionDigest!=scope.Digest || state.Revision!=state.Turns.Count ||
            save.Moments.Count!=state.Revision+1) throw new InvalidDataException("Stale inspection.");
        var edition=await ForReadingAsync(catalog.For(save),token);
        var scene=edition.Scene(state.SceneId);
        var storage=store is IReadingStorageMetrics metrics
            ? await metrics.MeasureAsync(scope.Owner,view.Id,scope.Digest,row.Revision,token) : null;
        var job=new ReadingJob(scope.Owner,view.Id,row.Revision,edition.Digest,Guid.NewGuid());
        var activity=await AiActivityAsync(view,token);
        var measured=activity.Jobs.Where(j=>!j.Distributed && j.FinishedAt!=null).ToArray();
        decimal? hourly=null;
        if (measured.Length>=2 && measured.All(j=>j.CostCents!=null) &&
            (measured.Max(j=>j.FinishedAt!.Value)-measured.Min(j=>j.QueuedAt)).TotalSeconds is >=60 and var elapsed)
            hourly=measured.Sum(j=>(decimal)j.CostCents!.Value)*3600m/(decimal)elapsed;
        int decisions=0;
        for (int i=1;i<save.Moments.Count;i++)
        {
            token.ThrowIfCancellationRequested();
            if (RecordedTurn.At(edition.Book,save,i) is {} turn &&
                ReadingContext.IsDecision(edition.Book,turn.Origin,turn.Before,turn.After,turn.Turn)) decisions++;
        }
        int reached=save.Moments.Select(m=>m.Chapter).Where(n=>n>0).Distinct().Count();
        long? spent=activity.ReadingSpendCents;
        decimal? perChapter=reached==0 || spent==null ? null : (decimal)spent.Value/reached;
        var plan=chapterPlanning==null ? null : await chapterPlanning.ForTurnAsync(job,edition.Book,save,token);
        var chapters=(plan?.Dependencies.Select(d=>d.Chapter) ?? [])
            .Concat(plan?.Scenes.Select(s=>s.Chapter) ?? []).Concat(plan?.Focus.Select(f=>f.Chapter) ?? [])
            .Distinct().Order().Take(96).Select(c=>new ChapterInspection(c,
                plan!.Dependencies.Count(d=>d.Chapter==c),plan.Scenes.Count(s=>s.Chapter==c),
                plan.Focus.Where(f=>f.Chapter==c).Sum(f=>f.Sentences.Count))).ToArray();
        var edits=new List<ProseDifference>();
        var owner=edition.Book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter);
        static string Limit(string text)=>text.Length<=480 ? text :
            text[..(char.IsHighSurrogate(text[476]) ? 476 : 477)]+"…";
        for (int i=state.Revision;i>=Math.Max(1,state.Revision-127) && edits.Count<12;i--)
        {
            token.ThrowIfCancellationRequested();
            if (RecordedTurn.At(edition.Book,save,i) is not { SameViewpoint:true } step ||
                step.Origin.ViewpointId!=scene.ViewpointId || step.Origin.HistoryScope!=scene.HistoryScope ||
                step.Destination.HistoryScope!=scene.HistoryScope || step.After is { Expansion:not null } or { Wording:not null } ||
                step.Origin.Interventions.Count!=0 || step.Destination.Interventions.Count!=0 ||
                step.After.ReadThrough!=null || step.Before.ViewpointId!=scene.ViewpointId ||
                edition.Book.ProfileIdentities.At(scene.ViewpointId,null,step.Origin.Chapter)!=owner ||
                edition.Book.ProfileIdentities.At(scene.ViewpointId,null,step.Destination.Chapter)!=owner ||
                !AuthorialIntegrity.CanRewrite(edition.Book,step.Origin) ||
                !AuthorialIntegrity.CanRewrite(edition.Book,step.Destination)) continue;
            if (step.After.Repair is { } repair && repair.Revision==i &&
                PassageRepairs.RolePassage(step.Destination,step.After)!=null)
                foreach (var edit in repair.Edits.Take(12-edits.Count))
                    edits.Add(new(i,step.Destination.Chapter,step.Destination.Passage.Substring(edit.Start,edit.Length),
                        edit.Replacement));
            if (edits.Count<12 && step.After.Source=="ai" && !step.Typed &&
                ContinuityHistory.DeliveredOutcome(edition.Book,save,step,i) is { } after && after!=step.Turn.Passage)
                edits.Add(new(i,step.Origin.Chapter,step.Turn.Passage,after));
        }
        var minds=CharacterSimulation.Inspect(edition.Book,state,token)
            .Select(c=>new CharacterInspection(c.Name,c.Toward,c.Mind)
            {
                Journey=c.Mind.TargetId is {} other ? ProfileTimeline.Journey(edition.Book,state,c.Mind.ActorId,other) : null,
                Paths=ProfileTimeline.InformationPaths(edition.Book,state,c.Mind.ActorId),
                Accounts=ProfileTimeline.Knowledge(edition.Book,state,c.Mind.ActorId)
                    .Where(b=>!b.Confidential).Take(12).ToArray()
            }).ToArray();
        var load=chapterPlanning?.Load() ?? (0,0);
        using var lab=new AgentBus(job,creditAccess?.Executor.Activity,token);
        lab.Handle<CompareWording,IReadOnlyList<EvaluationCase>>(AgentDirectory.CompareWording, (_,_,_)=>ValueTask.FromResult<IReadOnlyList<EvaluationCase>>(
                edits.Select(e=>EvaluationAgent.Compare(e.Chapter,e.Turn,e.Before,e.After))
                    .OfType<EvaluationCase>().ToArray()));
        var comparisons=await lab.AskAsync(AgentRole.Orchestrator,new CompareWording(),token,scene.Chapter);
        var residency=view.Generation.Model==ReadingModelOption.LocalId ?
            await writer.ObserveLocalAsync(token) ?? activity.Forecast?.Residency : null;
        var health=IntegrationAudit.Inspect(edition,save,activity,creditAccess!=null,
            chapterPlanning!=null,arrivals?.Durable==true,writer.LocalWritingModel,residency);
        var ledger=creditAccess==null ? null : await creditAccess.HostedTotalsAsync(scope.Owner,view.Id,token);
        var coverage=chapterPlanning?.Coverage(scope.Owner,state.Id,edition.Digest,row.Revision,plan) ?? "Unavailable";
        var resources=creditAccess?.Resources?.Current;
        creditAccess?.Learning?.Monitor.Device(resources);
        var personal=creditAccess?.Learning is {} learning
            ? await learning.DescribePersonalAsync(scope.Owner,edition,save,activity.Forecast?.Outlook,token) : default;
        var hosts=workers==null ? [] : await workers.SnapshotAsync(token);
        DeliverySummary[] messages=[];
        bool unavailable=false;
        if (store is IAgentDeliveryStore deliveryStore)
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                var receipts=await deliveryStore.DeliveriesAsync(scope.Owner,view.Id,scope.Digest,timeout.Token);
                messages=receipts.Take(96).Select(r=>new DeliverySummary(r.Message.Id,r.Message.ConversationId,
                    r.Message.ParentId,r.Message.Sender,r.Message.Recipient,r.Message.Topic,r.Revision,r.Status,
                    r.Attempt,r.Started,r.Completed)).ToArray();
            }
            catch (Exception ex) when (!token.IsCancellationRequested && ex is
                System.Data.Common.DbException or IOException or TimeoutException or OperationCanceledException)
            { unavailable=true; }
        }
        return new(state.Id,state.Edition,row.Revision,state.Revision,
            state.Id==view.Id && scope.Digest==edition.Digest && (plan==null || plan.Compatible(edition.Book,state,job)),
            resources,storage,NarrativeThreads.Snapshot(edition.Book,scene,state),
            minds,ReadingKnowledge.Causes(edition,save).Recent,chapters,
            edits.Select(e=>e with {Before=Limit(e.Before),After=Limit(e.After)}).ToArray(),
            ReadingQuality.Evaluate(edition,save).Select(f=>new QualityFinding(f.Name,f.Observation,f.Guidance,f.Occurrences)).ToArray())
        {
            Evaluations=comparisons,Omissions=ReadingOmissions.Find(edition,save),
            Workers=hosts,Deliveries=messages,RecoveryUnavailable=unavailable,
            Learning=creditAccess?.Learning?.Overview,LearningPerformance=activity.Efficiency,ModelPerformance=activity.Models,
            PersonalPredictions=personal.Weights??[],Interests=personal.Interests,Outlook=activity.Forecast?.Outlook,
            Voices=BlindVoiceReview.From(edition,save),
            Changes=DivergenceManager.Assess(edition.Book,state,scene),
            Assessment=NarrativeAssessment.Assess(edition,save,ReadingQuality.Evaluate(edition,save)),
            Impact=save.Moments[^1].Impact,
            Horizon=plan?.Horizon ?? 0,
            Coverage=coverage,
            Checkpoints=AgentContinuity.From(edition,save),
            Residency=residency,
            Reconciliation=ledger,IntegrationHealth=health,
            Contacts=AgentDirectory.Describe(activity.Exchanges),
            EditionSignals=EditionCoverage.Analyze(edition.Book,token),
            Alerts=OperationalHealth.Alerts(health,coverage,activity,ledger,storage,DateTimeOffset.UtcNow),
            Economics=new(decisions,reached,view.TotalChapters,spent,
                decisions==0 || spent==null ? null : (decimal)spent.Value/decisions,perChapter,
                view.Ended ? spent : reached>=2 && view.TotalChapters>=reached ? perChapter*view.TotalChapters : null,hourly),
            EditionWork=plan==null ? [] : plan.Scenes.Select(s=>new EditionRevision(s.Chapter,
                s.Patches.Select(p=>p.AppliedRevision).DefaultIfEmpty().Max(),s.Revision,s.Patches.Count,"Opening"))
                .Concat(plan.Focus.Select(f=>new EditionRevision(f.Chapter,
                    f.Sentences.SelectMany(s=>s.Revisions).DefaultIfEmpty().Max(),
                    f.Sentences.Select(s=>s.PreparedAt).DefaultIfEmpty().Max(),f.Sentences.Count,"Sentence evidence")))
                .OrderByDescending(e=>e.Updated).ThenBy(e=>e.Chapter).Take(64).ToArray(),
            PlanRevision=plan?.Revision,
            PlanBytes=plan==null ? null : System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(plan,
                System.Text.Json.JsonSerializerOptions.Web).Length,
            ActiveWorkers=load.Item1,PendingReadings=load.Item2
        };
    }
}
