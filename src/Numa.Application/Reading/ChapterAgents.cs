using Numa.Core;

namespace Numa.Web.Services;

// Each pass has its own routes and bounded reading window. No agent can
// request a different reading, contact a provider or advance a future turn.
internal static class ChapterAgents
{
    private sealed record ConfirmedHead : IAgentNotice;
    private sealed record Coverage(Scene Origin) : IAgentQuestion<Selection>;
    private sealed record Consequences(IReadOnlyList<ChapterDependency> Links) : IAgentQuestion<IReadOnlyList<ChapterDependency>>;
    private sealed record Selection(Scene[] Targets,IReadOnlyList<ChapterDependency> Dependencies,bool More,bool Capped,
        ChapterCause[]? Sources);
    private sealed record SelectRange(IReadOnlyList<ChapterDependency> Links) : IAgentQuestion<ChapterPlan.Range>;
    private sealed record Recall(Scene[] Targets,IReadOnlyList<ChapterDependency> Dependencies) : IAgentQuestion<ChapterFocus[]>;
    private sealed record Openings(Scene[] Targets) : IAgentQuestion<IReadOnlyList<WovenScene>>;
    private sealed record Change(Scene Target, bool OpeningChanged, WovenScene? Opening, ChapterFocus? Focus);
    private sealed record Review(Change[] Changes) : IAgentQuestion<bool>;

    internal static async Task<ChapterPlan> PrepareAsync(AgentBus bus,BookEdition book,SavedRun save,
        ChapterPlan? previous,CancellationToken token,bool extend=false,SavedRun? history=null)
    {
        var state = save.State;
        if (state.Id != bus.Identity.ReadingId || save.EditionDigest != bus.Identity.EditionDigest ||
            book.FindScene(state.SceneId) is not { } origin)
            throw new AgentDeclinedException("The saved head does not match the chapter request.");
        if (previous?.Compatible(book,state,bus.Identity)!=true) previous=null;
        var evidence=history!=null && history.State.Id==state.Id && history.EditionDigest==save.EditionDigest &&
            history.State.Revision==state.Revision && history.State.SceneId==state.SceneId &&
            history.State.Minute==state.Minute && history.State.Turns.Count==state.Revision &&
            history.Moments.Count==state.Revision+1 ? history : save;

        // A newly claimed lease can resume the last saved handoff only
        // when both the storage head and the story head still match.
        extend |= previous is { Expandable:true,Scanned.Count:>0 } && previous.Revision==bus.Identity.Revision &&
            previous.StoryRevision==state.Revision && previous.OriginId==origin.Id &&
            previous.Compatible(book,state,bus.Identity);
        ChapterPlan? result = null;
        bus.Handle<SelectRange,ChapterPlan.Range>(extend ? AgentDirectory.ExtendRange : AgentDirectory.KeepRange,
            (_,request,ct)=>ValueTask.FromResult(ChapterPlan.Select(book,origin,previous,request.Links,extend,ct)));
        bus.Handle<Consequences,IReadOnlyList<ChapterDependency>>(AgentDirectory.Consequences, (_,request,ct)=>
            {
                ct.ThrowIfCancellationRequested();
                return ValueTask.FromResult(DivergenceManager.Prioritize(request.Links,
                    DivergenceManager.Assess(book,state,origin)));
            });
        bus.Handle<Coverage,Selection>(AgentDirectory.Coverage,
            async (director,request,ct) =>
            {
                var projection=BookDependencies.Project(book,evidence.State,request.Origin,previous,ct,4096);
                var dependencies=DistantPassages.Include(book,evidence,request.Origin,projection.Targets,previous,ct);
                if (dependencies.Count>1)
                    dependencies=await director.AskAsync(new Consequences(dependencies),ct);
                if (save.Moments.LastOrDefault()?.Impact is {Version:1,AffectedChapters.Count:>0 and <=48} impact &&
                    impact.Revision==state.Revision)
                    dependencies=dependencies.OrderByDescending(d=>impact.AffectedChapters.Contains(d.Chapter)).ToArray();
                var range=await director.AskAsync(new SelectRange(dependencies),ct);
                return new Selection(range.Scenes,dependencies,range.More,range.Capped,projection.Sources);
            });
        bus.Handle<Recall,ChapterFocus[]>(AgentDirectory.RecallChapters,
            (_,request,ct) => ValueTask.FromResult(ChapterEvidence.Build(book,save,request.Targets,
                previous?.Focus ?? [],ct,request.Dependencies)));
        bus.Handle<Openings,IReadOnlyList<WovenScene>>(AgentDirectory.Openings,
            (_,request,ct) => ValueTask.FromResult(ChapterPlan.Openings(state,request.Targets,previous,ct)));
        bus.Handle<Review,bool>(AgentDirectory.Review,
            (context,request,ct) => ValueTask.FromResult(Verify(context.Chapter,request.Changes,book,save,ct)));
        bus.Subscribe<ConfirmedHead>(AgentDirectory.ConfirmedHead,
            async (context,_,ct) =>
            {
                var (targets,dependencies,more,capped,sources) = await context.AskAsync(new Coverage(origin),ct);
                // A sweep of this exact confirmed head can reuse all previously
                // checked sites, including sites where no adjustment was needed.
                // A new decision always revalidates the retained patches.
                var inspected=extend && previous?.Revision==context.Identity.Revision &&
                    previous.StoryRevision==state.Revision && previous.OriginId==origin.Id ? previous.Scanned : null;
                var fresh=inspected==null ? targets : targets.Where(t=>!inspected.Contains(t.Id)).ToArray();
                ChapterFocus[] focus = fresh.Length != 0 && state.Revision > 0 && save.Moments.Count > 1
                    ? await context.AskAsync(new Recall(fresh,dependencies),ct) : [];
                var physical = fresh.Where(s => s.Arrivals.Count != 0 || s.Claims.Count != 0).ToArray();
                IReadOnlyList<WovenScene> openings = physical.Length != 0
                    ? await context.AskAsync(new Openings(physical),ct) : [];
                var sites=targets.Select(s=>s.Id).ToHashSet(StringComparer.Ordinal);
                if (inspected!=null && previous!=null)
                {
                    openings=[..previous.Scenes.Where(s=>sites.Contains(s.SceneId)),..openings];
                    focus=[..previous.Focus.Where(f=>sites.Contains(f.SceneId)),..focus];
                }
                var next = ChapterPlan.Compose(context.Identity,state,openings,focus,targets.Length,
                    targets.Length>0 && (extend || previous!=null && previous.Format!=ChapterPlan.Version)) with
                    { Dependencies=dependencies,Expandable=more,Scanned=more ? sites : null,Capped=capped,CauseMap=sources };
                // Keep the consultation count bounded when many chapters
                // change at once. A reversal also needs a fresh review.
                var changes=Changes(fresh,previous,next).GroupBy(c=>c.Target.Chapter).ToArray();
                var batches=changes.Length<=ChapterPlan.MaximumScenes
                    ? changes.Select(g=>g.ToArray())
                    : changes.SelectMany(g=>g).Chunk(8);
                foreach (var batch in batches)
                    if (!await context.AskAsync(new Review(batch),ct,
                        batch.All(c=>c.Target.Chapter==batch[0].Target.Chapter) ? batch[0].Target.Chapter : null))
                        throw new AgentDeclinedException("A chapter change could not be verified.");
                result = next;
            });
        await bus.PublishAsync(AgentRole.Orchestrator,new ConfirmedHead(),token);
        return result ?? throw new AgentDeclinedException("The chapter request was not handled.");
    }

    // Restrict review to the active horizon. Leaving a chapter behind is
    // neither a reversal nor a reason to report its number as a change.
    private static IEnumerable<Change> Changes(Scene[] targets,ChapterPlan? previous,ChapterPlan next)
    {
        foreach (var scene in targets)
        {
            var before = previous?.Scenes.FirstOrDefault(s => s.SceneId == scene.Id);
            var after = next.Scenes.FirstOrDefault(s => s.SceneId == scene.Id);
            var prior = previous?.Focus.FirstOrDefault(f => f.SceneId == scene.Id);
            var focus = next.Focus.FirstOrDefault(f => f.SceneId == scene.Id);
            var openingChanged = before?.ResultHash != after?.ResultHash || before?.ArrivalIndex != after?.ArrivalIndex;
            if (openingChanged || prior?.EvidenceHash != focus?.EvidenceHash)
                yield return new(scene,openingChanged,after,focus);
        }
    }

    private static bool Verify(int? chapter,Change[] changes,BookEdition book,SavedRun save,CancellationToken token)
    {
        foreach (var change in changes)
        {
            token.ThrowIfCancellationRequested();
            var scene = change.Target;
            if (chapter!=null && scene.Chapter != chapter ||
                change.Focus is { } focus && !ChapterEvidence.Matches(book,focus,save,scene)) return false;
            if (!change.OpeningChanged) continue;
            if (change.Opening is { } opening)
            {
                if (ChapterWeaving.Read(scene,save.State,opening) == null) return false;
            }
            else if (SceneContinuity.ArrivalIndex(scene,save.State) != null ||
                SceneContinuity.ChangedClaims(scene,save.State) != null) return false;
        }
        return true;
    }
}
