using Numa.Core;

namespace Numa.BookStudio;

public sealed record HistoryPlaytestReport(int Version, int Proposed, int Reached, int Verified, int DistinctEndings)
{
    public int Continued { get; init; }
    public int Encounters { get; init; }
    public int Preserved { get; init; }
    public int Replaced { get; init; }
    public int EarnedRecalls { get; init; }
    public int PlannedSections { get; init; }
    public int UnresolvedSections { get; init; }
    public int TestedLinks { get; init; }
    public int UnverifiedBatches { get; init; }
}

internal sealed class HistoryPlaytest
{
    private readonly Dictionary<string,AlternativeHistory> paths;
    private readonly int unusedSections,unusedBatches;
    private readonly Dictionary<string,Reading> offered = new(StringComparer.Ordinal);

    internal HistoryPlaytest(StudioDraft draft)
    {
        unusedSections=draft.Histories?.UnusedSections ?? 0;
        unusedBatches=draft.Histories?.UnusedBatches ?? 0;
        paths = (draft.Histories?.Paths ?? []).ToDictionary(EditionCompiler.HistoryKey,StringComparer.Ordinal);
    }

    internal void Observe(Reading state,IReadOnlyList<StoryAction> allowed)
    {
        if (paths.Count == offered.Count) return;
        foreach (var action in allowed)
            if (action.Topic is { } topic && paths.ContainsKey(topic) &&
                action.ArcChanges.Any(c => c.ArcId == topic))
                offered.TryAdd(topic,state);
    }

    internal HistoryPlaytestReport? Run(BookEdition book,CancellationToken token)
    {
        if (paths.Count == 0) return null;
        int verified=0,continued=0,preserved=0,replaced=0,recalls=0,tested=0;
        var plans=paths.Values.Select(p=>p.Continuation).Where(c=>c?.Reconstruction!=null).OfType<HistoryContinuation>().ToList();
        var endings = new HashSet<string>();
        foreach (var (topic,before) in offered)
        {
            token.ThrowIfCancellationRequested();
            var path=paths[topic];
            if (!Check(book,before,topic,path,endings,token)) continue;
            verified++;
            if (path.Continuation is not {} trail) continue;
            continued++;
            preserved+=trail.Encounters.Count(e=>e.Treatment=="preserve");
            replaced+=trail.Encounters.Count(e=>e.Treatment=="replace");
            if (trail.Recall!=null) recalls++;
            tested+=trail.Encounters.Count(e=>e.Choice!=null);
        }
        return new(1,paths.Count,offered.Count,verified,endings.Count)
        {
            Continued=continued,Encounters=preserved+replaced,Preserved=preserved,Replaced=replaced,EarnedRecalls=recalls,
            PlannedSections=unusedSections+plans.Sum(t=>t.Reconstruction!.Chapters.Count),
            UnresolvedSections=unusedSections+plans.Sum(t=>t.Reconstruction!.Chapters.Count-t.Encounters.Count),
            UnverifiedBatches=unusedBatches+plans.Sum(t=>t.Reconstruction!.UnverifiedBatches),TestedLinks=tested
        };
    }

    // Only normal choices advance these probes. No facts, scene jumps or
    // unobserved evidence are injected by the test. Each fork starts from
    // the same principal reading as the no-intervention control.
    private static bool Check(BookEdition book,Reading before,string topic,AlternativeHistory path,HashSet<string> endings,
        CancellationToken token)
    {
        var initial = StoryEngine.Available(book,before);
        var prepare = initial.FirstOrDefault(a => a.Topic == topic && a.To == null);
        var commit = initial.FirstOrDefault(a => a.Topic == topic && a.To != null);
        var onward = initial.FirstOrDefault(a => a.Topic != topic && a.To != null &&
            book.FindScene(a.To)?.ViewpointId == book.FindScene(before.SceneId)?.ViewpointId);
        if (prepare == null || commit == null || onward == null) return false;
        var planned = Step(before,prepare);
        var withdrawal = StoryEngine.Available(book,planned).FirstOrDefault(a =>
            a.To == null && a.Remove.Any(prepare.Add.Contains) && a.Requires.Any(prepare.Add.Contains));
        if (withdrawal == null) return false;
        var restored = Step(planned,withdrawal);
        var available = StoryEngine.Available(book,restored);
        if (available.Any(a => a.Topic == topic) || !available.Any(a => a.Id == onward.Id) ||
            Step(restored,onward).SceneId != Step(before,onward).SceneId) return false;
        var finalScenes = new HashSet<string>();
        var trail=path.Continuation;
        var early = trail?.Encounters.Where(e=>e.Chapter<path.LaterChapter).ToArray() ?? [];
        var late = trail?.Encounters.Where(e=>e.Chapter>path.LaterChapter).ToArray() ?? [];
        var inspect = trail?.Recall!=null;
        var replies=(trail?.Encounters ?? []).Select(e=>e.Choice).OfType<HistoryChoice>()
            .ToDictionary(choice=>choice.ConsequenceChapter);
        foreach (var prepared in new[] { false,true })
        {
            var start = prepared ? planned : before;
            if (!StoryEngine.Available(book,start).Any(a => a.Id == commit.Id)) return false;
            var alternate = Step(start,commit);
            if (alternate.SceneId == onward.To || StoryEngine.Available(book,alternate).Any(a => a.Id == onward.Id))
                return false;
            var options = StoryEngine.Available(book,alternate).Where(a => a.Topic == topic).ToArray();
            if (options.Length != 2) return false;
            foreach (var option in options)
            foreach (var investigate in inspect ? new[] {false,true} : new[] {false})
            {
                var pursued = option.ArcChanges.Any(c => c.Status == "progress");
                var later = Walk(Step(alternate,option),early,investigate,prepared);
                if (later==null || book.FindScene(later.SceneId)?.Passage!=path.Story.Reckoning ||
                    later.Minute-alternate.Minute!=(pursued ? path.Story.PursueMinutes : path.Story.RelentMinutes)) return false;
                var exits = StoryEngine.Available(book,later).Where(a => a.Topic == topic).ToArray();
                if (exits.Length != (pursued ? prepared ? 3 : 2 : 1)+(late.Length==0 ? 0 : 1) ||
                    exits.Any(a => a.Pursuit != null) != (prepared && pursued)) return false;
                foreach (var exit in exits)
                {
                    var state=Step(later,exit);
                    if (book.FindScene(state.SceneId)?.Ending==true)
                    {
                        if (!End(state)) return false;
                        continue;
                    }
                    var closing = Walk(state,late,investigate,prepared);
                    if (closing==null || trail?.CarryOn==null || book.FindScene(closing.SceneId)?.Passage!=trail.Closing ||
                        closing.Minute-later.Minute!=late.Sum(e=>e.Minutes)) return false;
                    var final = StoryEngine.Available(book,closing).Where(a=>a.Topic==topic).ToArray();
                    if (final.Length!=(investigate ? 2 : 1) || final.Any(a=>a.Label==trail.Recall?.Label)!=investigate ||
                        final.All(a=>a.Label!=trail.Settle?.Label)) return false;
                    foreach (var answer in final)
                        if (!End(Step(closing,answer))) return false;
                }
            }
        }
        if (finalScenes.Count != (late.Length==0 ? 3 : inspect ? 5 : 4)) return false;
        endings.UnionWith(finalScenes);
        return true;

        bool End(Reading state)
        {
            if (book.FindScene(state.SceneId)?.Ending != true ||
                state.Progress.LastOrDefault(p => p.Change.ArcId == topic)?.Change.Status is not ("resolved" or "abandoned"))
                return false;
            finalScenes.Add(state.SceneId);
            return true;
        }

        Reading? Walk(Reading state,HistoryEncounter[] steps,bool explore,bool decide)
        {
            foreach (var e in steps)
            {
                var scene=book.FindScene(state.SceneId);
                if (scene==null || scene.Chapter!=e.Chapter || scene.Passage!=e.Passage ||
                    scene.ViewpointId!=path.Viewpoint) return null;
                var local=StoryEngine.Available(book,state).Where(a=>a.Topic==topic).ToArray();
                var response=decide ? replies.GetValueOrDefault(e.Chapter) : null;
                if (local.Length!=1+(e.Investigate==null ? 0 : 1)+(e.Choice==null ? 0 : 1)+(response==null ? 0 : 1))
                    return null;
                var arrival=SceneContinuity.Arrival(scene,state);
                if (response!=null)
                {
                    if (arrival?.Passage!=e.Passage+"\n\n"+response.Consequence ||
                        local.FirstOrDefault(a=>a.To==null && a.Label==response.Followup.Label) is not {} follow) return null;
                    state=Step(state,follow);
                    if (StoryEngine.Available(book,state).Any(a=>a.Id==follow.Id)) return null;
                }
                else if (arrival!=null) return null;
                if (explore && e.Investigate!=null)
                {
                    if (local.FirstOrDefault(a=>a.To==null && a.Label==e.Investigate.Label) is not {} action) return null;
                    state=Step(state,action);
                    if (StoryEngine.Available(book,state).Any(a=>a.Id==action.Id)) return null;
                }
                var turn=decide && e.Choice!=null ? e.Choice.Decision : e.Forward;
                if (StoryEngine.Available(book,state).FirstOrDefault(a=>a.Topic==topic && a.To!=null &&
                    a.Label==turn.Label) is not {} advance) return null;
                // Reopen at decisions and regular checkpoints. Serializing the
                // entire growing history at every ordinary move is quadratic.
                var prior=state.Minute;
                state=StoryEngine.Apply(book,state,advance.Id);
                if (state.Minute-prior!=e.Minutes) return null;
                if (e.Choice!=null || state.Revision%32==0 || e==steps[^1] ||
                    replies.ContainsKey(book.FindScene(state.SceneId)!.Chapter))
                    state=EditionPlaytest.Restore(state);
            }
            return state;
        }

        Reading Step(Reading state,StoryAction action)
        {
            token.ThrowIfCancellationRequested();
            return EditionPlaytest.Restore(StoryEngine.Apply(book,state,action.Id));
        }
    }
}
