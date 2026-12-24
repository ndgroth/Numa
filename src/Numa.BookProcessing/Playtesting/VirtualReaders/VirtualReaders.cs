using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Play through Studio's actual navigation and receipts. No database, credentials,
// network or authoring provider are involved in an import smoke test or replay.
public static partial class VirtualReaders
{
    private const int SourceLimit = 384;
    private const int ProbeLimit = 24;
    private const int PairLimit = 8;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static string StoryDigest(StoryPackage package) =>
        Convert.ToHexStringLower(package.BookDigest.Span) + Convert.ToHexStringLower(package.WorldDigest.Span);

    internal static PublishedBook Edition(StoryPackage package)
    {
        return new(package.Book,package.Guide,StoryDigest(package),new Dictionary<string,string>());
    }

    public static async Task<VirtualReaderReport> RunAsync(StoryPackage package, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var edition = Edition(package);
        var plan = new Planner(edition);
        var paths = new List<VirtualPath>();
        var pairs = new List<VirtualPair>();
        foreach (var strategy in Strategies)
        {
            token.ThrowIfCancellationRequested();
            var scenario = plan.Start(strategy);
            var run = new Run(edition,plan,scenario,strategy);
            run.Open(package);
            if (strategy==Source) run.StartEvaluation();
            var limit = strategy == Source ? SourceLimit : ProbeLimit;
            while (!run.Finished && run.Steps.Count < limit)
            {
                token.ThrowIfCancellationRequested();
                var step = plan.Next(run);
                if (step == null)
                {
                    if (strategy == Source) run.CannotFollowSource();
                    break;
                }
                await run.ExecuteAsync(step,token);
            }
            var report=run.Report(limit);
            paths.Add(report);
            if (report.Status=="skipped" && strategy is Objects or Events or Markers &&
                await ProbeAbsenceAsync(package,edition,plan,strategy,token) is { } alternative)
                paths.Add(alternative);
        }

        // Exercise both an ordinary branch and a mutation from the exact same
        // saved moment. Each branch crosses a serialization boundary.
        foreach (var strategy in new[] { Objects, Weather, Events })
        {
            token.ThrowIfCancellationRequested();
            var scenario = plan.Start(strategy);
            var fork = new Run(edition,plan,scenario,strategy);
            fork.Open(package);
            VirtualStep? change = null;
            while (!fork.Finished && fork.Steps.Count < ProbeLimit)
            {
                token.ThrowIfCancellationRequested();
                change = plan.Probe(fork);
                if (change != null) break;
                if (plan.Onward(fork) is not { } forward) break;
                await fork.ExecuteAsync(forward,token);
            }
            if (change == null || fork.Finished) continue;
            var left = fork.Fork(strategy+"-control");
            var right = fork.Fork(strategy+"-changed");
            var original = left.Snapshot();
            var unchanged = left.Save.State;
            await right.ExecuteAsync(change,token);
            var comparison = Compare(unchanged,left,right,original);
            // Record the immediate outcome and count subsequent shared turns from here.
            left.TrackBranch(includeStart: true);
            right.TrackBranch(includeStart: true);
            var commonSteps = 0;
            var differences = new HashSet<string>();
            CompareOutcomes(left,right,differences);
            // Follow the same continuation when it remains legal. Diverging
            // opportunities are expected and must not be forced into either branch.
            for (var n=0; n<PairLimit && !left.Finished && !right.Finished; n++)
            {
                token.ThrowIfCancellationRequested();
                var step = plan.CommonOnward(left,right);
                if (step == null) break;
                await left.ExecuteAsync(step,token);
                await right.ExecuteAsync(step,token);
                commonSteps++;
                CompareOutcomes(left,right,differences);
                if (strategy == Weather && left.Failure==null && right.Failure==null &&
                    (left.Save.State.Environment != unchanged.Environment || right.Save.State.Environment?.Kind != "storm"))
                    comparison ??= right.Fail("forgotten-event","Environmental state crossed branches or vanished after a shared choice.");
            }
            paths.Add(left.Report(ProbeLimit+PairLimit+1));
            paths.Add(right.Report(ProbeLimit+PairLimit+1));
            var contrast = strategy switch
            {
                Objects => "Leave the object or interact with it",
                Events => "Compare the original timeline with an event or delay",
                _ => "Keep the original conditions or start a storm"
            };
            var observed = differences.Count==0 ? "No recorded difference" : "Differences in "+string.Join(", ",differences.Order(StringComparer.Ordinal));
            var checkpoints=left.Timeline!.Compare(right.Timeline!);
            var failure = comparison ?? left.Failure ?? right.Failure;
            pairs.Add(new(left.Id,right.Id,$"{contrast} · {commonSteps} shared follow-up choices · {observed}",
                failure) { Checkpoints=checkpoints, Progress = PairProgress(left, right, commonSteps, failure),
                    Impact=ChoiceImpact.Compare(checkpoints,left.Scene.Ending && right.Scene.Ending && left.Scene.Id!=right.Scene.Id) });
        }
        var adversary=new Run(edition,plan,plan.Start(Challenge),"adversary") { Probed=true };
        adversary.Open(package);
        await ChallengeAsync(edition,plan,adversary,ProbeLimit,token);
        paths.Add(adversary.Report(ProbeLimit) with { Strategy="Challenge changes and replay invalid requests" });
        if (edition.Book.FormatVersion >= 18 && paths.Count < 19)
            paths.Add(await SearchInteractionsAsync(package, edition, plan, 96, token));
        paths.Add(new("live","Live model sampling",null,edition.Book.StartScene,"skipped","live",
            "Automatic playtesting runs offline and spends no model credits.",[],null));
        return new(edition.Book.Id,edition.Book.Edition,edition.Digest,paths,pairs);
    }

    private static VirtualPairProgress PairProgress(Run left, Run right, int shared, VirtualFailure? failure)
    {
        var stop = (failure != null, left.Scene.Ending, right.Scene.Ending) switch
        {
            (true, _, _) => "failed",
            (_, true, true) => "both-ended",
            (_, true, false) => "first-ended",
            (_, false, true) => "second-ended",
            _ when shared == PairLimit => "budget",
            _ when left.Scene.Id != right.Scene.Id => "different-scenes",
            _ => "no-common-action"
        };
        return new(shared, stop, left.Scene.Id, right.Scene.Id);
    }

    private static void CompareOutcomes(Run left,Run right,HashSet<string> differences)
    {
        // A newly encountered possession is allocated separately on each
        // branch. Compare its story identity and custody, never the run's GUID.
        static IEnumerable<string> Inventory(Reading state) => state.PersonalItems.Select(i =>
            JsonSerializer.Serialize(new { i.SourceId, i.Name, i.OriginSceneId, i.HolderId, i.Container, i.Placement,
                i.OriginalOwnerId, i.LentBy, i.Consumed, i.AcquiredMinute },Json)).Order(StringComparer.Ordinal);
        var a = left.Save.State;
        var b = right.Save.State;
        if (!BranchTimeline.SituationsAt(a).SequenceEqual(BranchTimeline.SituationsAt(b))) differences.Add("situations and balances");
        if (!BranchTimeline.ConceptsAt(a).SequenceEqual(BranchTimeline.ConceptsAt(b))) differences.Add("new rules");
        if (a.Environment!=b.Environment) differences.Add("surroundings");
        if (a.Minute!=b.Minute) differences.Add("elapsed time");
        if (a.SceneId!=b.SceneId) differences.Add("scene");
        if (!a.Facts.SequenceEqual(b.Facts)) differences.Add("facts");
        if (!a.DevelopmentHistory.SequenceEqual(b.DevelopmentHistory)) differences.Add("character development");
        if (!a.Additions.SequenceEqual(b.Additions)) differences.Add("discoveries");
        if (a.Branch!=b.Branch) differences.Add("story branch");
        if (!a.Events.SelectMany(e=>e.Decisions ?? []).SequenceEqual(b.Events.SelectMany(e=>e.Decisions ?? [])))
            differences.Add("plans");
        if (!Inventory(a).SequenceEqual(Inventory(b))) differences.Add("objects");
        if (!a.CharacterMemories.Select(m=>m with { ItemId=null }).SequenceEqual(
                b.CharacterMemories.Select(m=>m with { ItemId=null }))) differences.Add("memories");
        if (!a.CharacterBeliefs.SequenceEqual(b.CharacterBeliefs) || !a.CharacterTraits.SequenceEqual(b.CharacterTraits))
            differences.Add("beliefs and traits");
        if (!a.SocialHistory.Select(s=>(s.ActorId,s.SubjectId,s.Kind,s.Attitude,s.Detail))
                .SequenceEqual(b.SocialHistory.Select(s=>(s.ActorId,s.SubjectId,s.Kind,s.Attitude,s.Detail))))
            differences.Add("social history");
        if (!a.ExperienceHistory.Select(e=>(e.ActorId,e.Key,e.Kind,e.State,e.Level,e.Expires))
                .SequenceEqual(b.ExperienceHistory.Select(e=>(e.ActorId,e.Key,e.Kind,e.State,e.Level,e.Expires))))
            differences.Add("perspectives");
        if (!a.Events.Select(e=>(e.RuleId,e.Outcome)).SequenceEqual(b.Events.Select(e=>(e.RuleId,e.Outcome))))
            differences.Add("events");
        if (!(a.ItemConditions ?? new Dictionary<string,string>()).OrderBy(x=>x.Key,StringComparer.Ordinal)
            .SequenceEqual((b.ItemConditions ?? new Dictionary<string,string>()).OrderBy(x=>x.Key,StringComparer.Ordinal)))
            differences.Add("object condition");
        if (!left.Options.Select(x=>x.Label).SequenceEqual(right.Options.Select(x=>x.Label))) differences.Add("available choices");
        if (!WorldRules.Observations(left.Scene,a).SequenceEqual(WorldRules.Observations(right.Scene,b)))
            differences.Add("perception");
    }

    private static VirtualFailure? Compare(Reading before,Run left,Run right,byte[] original)
    {
        if (right.Failure != null) return right.Failure;
        if (!original.AsSpan().SequenceEqual(left.Snapshot()))
            return right.Fail("contradiction","An action changed the untouched branch.");
        var state = right.Save.State;
        if (right.Strategy == Weather && (state.Environment?.Kind != "storm" || before.Environment != null))
            return right.Fail("forgotten-event","The new environment was not isolated to its branch.");
        if (right.Strategy == Objects && before.PersonalItems.SequenceEqual(state.PersonalItems) &&
            before.CharacterMemories.SequenceEqual(state.CharacterMemories) && state.Turns[^1].ActionId=="take-incidental-item")
            return right.Fail("contradiction","Picking up the object had no recorded result.");
        return null;
    }

    public static async Task<VirtualPath> ReplayAsync(StoryPackage package, VirtualReaderReport report, string pathId,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var edition = Edition(package);
        if (report.Version != 1 || report.BookId != edition.Book.Id || report.Edition != edition.Book.Edition ||
            report.Digest != edition.Digest) throw new InvalidDataException("This report belongs to a different edition or revision.");
        var path = ReplayPath(report, pathId);
        return await ReplayStepsAsync(package,edition,new Planner(edition),path,token);
    }

    private static async Task<VirtualPath> ReplayStepsAsync(StoryPackage package, PublishedBook edition, Planner plan,
        VirtualPath path, CancellationToken token)
    {
        var budget = path.Completion?.Budget ?? ReplayLimit(path);
        var run = new Run(edition,plan,path.Scenario,path.Id) { Probed=true };
        run.Open(package);
        if (path.Evaluation!=null) run.StartEvaluation();
        if (run.StartScene != path.StartScene) throw new InvalidDataException("The starting scene no longer matches the report.");
        foreach (var step in path.Steps)
        {
            if (run.Failure != null) break;
            await run.ExecuteAsync(step,token);
        }
        if (path.Id == Source && !run.Finished && path.Steps.Count < budget && plan.Onward(run) == null)
            run.CannotFollowSource();
        if (run.Failure==null && path.Evaluation!=null && !JsonSerializer.SerializeToUtf8Bytes(path.Evaluation,Json)
            .AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(run.Evaluation?.Report(),Json)))
            run.Fail("contradiction","The recorded long-run evaluation changed on replay.");
        if(run.Failure==null && path.Alternatives!=null && AlternativeTotals.From(run.Save.State)!=path.Alternatives)
            run.Fail("contradiction","The bounded alternative comparison changed on replay.");
        var result = run.Report(budget);
        return result with { Strategy=path.Strategy, Note=result.Failure == null ? path.Note : null };
    }

    private sealed partial class Run(PublishedBook edition, Planner plan, string? scenario, string strategy)
    {
        public string Id { get; private init; } = strategy;
        public string Strategy { get; } = strategy;
        public string StartScene { get; private set; } = "";
        public SavedRun Save { get; private set; } = null!;
        public Scene Scene => plan.Scenes[Save.State.SceneId].At(Save.State);
        public List<VirtualStep> Steps { get; } = [];
        public VirtualFailure? Failure { get; private set; }
        public bool Probed { get; set; }
        public bool Finished => Failure != null || Scene.Ending;
        public IReadOnlyList<StoryAction> Options { get; private set; } = [];
        private IReadOnlyDictionary<string,int>? markers;
        public IReadOnlyDictionary<string,int> Markers => markers ??= SourceReading.VisibleInterventions(edition,Save);
        public LongRunEvaluation? Evaluation { get; private set; }
        private readonly Dictionary<string,int> visits = new(StringComparer.Ordinal);

        public BranchTimeline? Timeline { get; private set; }
        public void TrackBranch(bool includeStart = false)
        {
            Timeline = new BranchTimeline(edition.Book);
            if (includeStart && Failure == null) Timeline.ObserveStart(Save, Options);
        }

        public void StartEvaluation()
        {
            if (Failure!=null) return;
            Evaluation=new(edition.Book);
            Evaluation.Observe(Save);
        }

        public VirtualFailure Fail(string code,string message) =>
            Failure ??= new(code,message,Save?.State.SceneId ?? StartScene,Steps.Count);

        public void CannotFollowSource() => Fail("dead-end","The source playtest could not find a supported way forward.");

        public void Open(StoryPackage package)
        {
            var state = package.StartReading(scenario);
            StartScene = state.SceneId;
            try
            {
                Save = PreviewNavigation.Open(edition,state);
                Inspect(null);
            }
            catch (Exception ex) when (ex is BookValidationException or InvalidOperationException)
            {
                Fail("dead-end","Opening the route did not yield a playable scene.");
            }
        }

        public byte[] Snapshot() => JsonSerializer.SerializeToUtf8Bytes(Save,Json);

        public Run Fork(string id)
        {
            var clone = new Run(edition,plan,scenario,Strategy)
            {
                Save=JsonSerializer.Deserialize<SavedRun>(Snapshot(),Json)!, StartScene=StartScene, Id=id, Probed=true
            };
            clone.Steps.AddRange(Steps);
            clone.Options = StoryEngine.Available(edition.Book,clone.Save.State);
            foreach (var visit in visits) clone.visits.Add(visit.Key,visit.Value);
            return clone;
        }

        public async Task ExecuteAsync(VirtualStep step,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var prior = Save;
            Steps.Add(step);
            var rejected=step.Kind is "reject" or "reject-dialogue" or "reject-choice" or "reject-intervention" or "reject-gate";
            var snapshot = rejected ? Snapshot() : null;
            if (step.SceneId != prior.State.SceneId || Scene.Ending)
            {
                Fail("contradiction","The recorded command no longer starts at its saved scene.");
                return;
            }
            try
            {
                if (step.Kind == "verify" && (Id == InteractionSearch || Id.StartsWith("check-",StringComparison.Ordinal)))
                {
                    await VerifyAsync(step,token);
                    return;
                }
                var next = step.Kind switch
                {
                    "choice" or "reject-choice" => await PreviewNavigation.AdvanceAsync(edition,prior,step.Input,null,()=>null),
                    "intervention" or "reject-intervention" => await PreviewNavigation.AdvanceAsync(edition,prior,step.Input,null,()=>null,intervention:step.Offset),
                    "reject-gate" when step.Offset is int index && index>=0 && index<Scene.Actions.Count =>
                        await PreviewNavigation.AdvanceAsync(edition,prior,null,Scene.Actions[index].Label,()=>null),
                    "custom" or "reject" or "idle-clock" => await PreviewNavigation.AdvanceAsync(edition,prior,null,step.Input,()=>null,
                        sourcePart:SourceReading.FinalPart(edition,prior)),
                    "dialogue" or "reject-dialogue" => await PreviewNavigation.AdvanceAsync(edition,prior,null,step.Input,()=>null,step.Target,mode:step.Mode),
                    "environment" => await PreviewNavigation.AdvanceAsync(edition,prior,null,step.Input,()=>null,environment:true),
                    _ => throw new InvalidDataException("Unknown virtual reader command.")
                };
                if (rejected)
                {
                    Fail("impossible-action","An action that should be unavailable was accepted.");
                    return;
                }
                Save = next;
                markers = null;
                Inspect(prior);
                if (Failure==null) Timeline?.Observe(next,Options);
                if (step.Kind=="idle-clock" && (next.State.Minute!=prior.State.Minute+1 ||
                    next.State.Events.Count!=0 || next.State.SceneId!=prior.State.SceneId))
                    Fail("contradiction","An uneventful minute changed the scene, timeline or scheduled events unexpectedly.");
                if (Failure==null && Evaluation!=null)
                {
                    Evaluation.Observe(next);
                    if (Evaluation.Conflict!=null)
                        Fail("contradiction","The current state disagrees with earlier character or fact records.");
                }
                var receipt = ResultHash();
                if (step.Receipt != null && step.Receipt != receipt)
                    Fail("contradiction","Saved prose, options or consequences changed on replay.");
                Steps[^1] = step with { Receipt=receipt };
            }
            catch (InvalidOperationException) when (rejected)
            {
                if (!snapshot.AsSpan().SequenceEqual(Snapshot()))
                    Fail("contradiction","An unavailable request changed state before rejection.");
                // The next command after a failed attempt must also work on a fresh load.
                Save=JsonSerializer.Deserialize<SavedRun>(snapshot!,Json)!;
                Options=StoryEngine.Available(edition.Book,Save.State);
            }
            catch (BookValidationException)
            {
                Fail("dead-end","The engine could not produce a valid continuation.");
            }
            catch (InvalidOperationException)
            {
                Fail("impossible-action","An offered or previously supported command could not be completed.");
            }
        }

        public VirtualPath Report(int limit)
        {
            var skipped = Failure == null && !Probed && Strategy != Source;
            var status = Failure != null ? "failed" : skipped ? "skipped" : "passed";
            var note = Failure != null ? null : skipped ? "No suitable opportunity was available within the search budget." :
                Scene.Ending ? "Reached an ending." : Steps.Count>=limit ? "Reached the turn budget." : "Completed the probe.";
            var reason = Failure != null ? "failed" : skipped ? "no-opportunity" : Scene.Ending ? "ending" :
                Steps.Count >= limit ? "budget" : "probe-complete";
            return new(Id,Labels.GetValueOrDefault(Strategy,Strategy),scenario,StartScene,status,"offline",note,Steps.ToArray(),Failure)
            {
                Evaluation=Evaluation?.Report(), Alternatives=AlternativeTotals.From(Save?.State),
                Completion = Save == null ? null : new(Save.State.SceneId, Save.State.Revision, reason, limit)
            };
        }
    }
}
