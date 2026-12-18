namespace Numa.Core;

// Resources keep their normal story identities and locations. A job never
// acquires a missing tool just because it was in reach when work began.
public sealed record WorkRule
{
    public IReadOnlyList<string> Resume { get; init; } = [];
    public IReadOnlyList<string> Tools { get; init; } = [];
    public IReadOnlyList<string> Materials { get; init; } = [];
    public IReadOnlyList<string> ResetBy { get; init; } = [];
    public IReadOnlyList<string> ResetEvents { get; init; } = [];
}

public sealed record ActivityState(string SceneId,string ActionId,int MinutesWorked,int Remaining,int NextPhase)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Completed => Remaining == 0;
    public bool Abandoned { get; init; }
}

public sealed partial class StoryAction
{
    private int? remainingMinutes;
    internal StoryAction Remaining(int minutes)
    {
        var copy = (StoryAction)MemberwiseClone();
        copy.remainingMinutes = minutes;
        return copy;
    }
}

public static class ActivityProgress
{
    public static ActivityState? Latest(Reading state,string actor,string sceneId,string actionId) =>
        state.Directives.FindLast(d => d.Revision <= state.Revision && d.ActorId == actor &&
            d.Job?.SceneId == sceneId && d.Job.ActionId == actionId)?.Job;

    internal static void Project(BookEdition book,Scene scene,Reading state,List<StoryAction> choices)
    {
        for (int i=choices.Count-1; i>=0; i--)
        {
            var action = choices[i];
            if (action.Timing?.Activity == null) continue;
            var progress = Latest(state,scene.ViewpointId,scene.Id,action.Id);
            if (progress?.Completed == true || !Ready(book,scene,state,action.Timing.Work))
                choices.RemoveAt(i);
            else if (progress is { MinutesWorked:>0, Abandoned:false }) choices[i] = action.Remaining(progress.Remaining);
        }
    }

    internal static bool Ready(BookEdition book,Scene scene,Reading state,WorkRule? work)
    {
        if (work == null) return true;
        foreach (var id in work.Tools.Concat(work.Materials))
        {
            if (!Carriers.Accessible(book,scene,state,id) || WorldRules.ItemCondition(state,id) != null) return false;
            if (state.PersonalItems.Find(i => i.SourceId == id) is { } item &&
                PhysicalItems.Condition(book,state,item) == "stale") return false;
        }
        return true;
    }

    internal static int NextExpiry(BookEdition book,Reading state,WorkRule? work,int limit)
    {
        if (work == null) return limit;
        foreach (var id in work.Tools.Concat(work.Materials))
            if (state.PersonalItems.Find(i => i.SourceId == id) is { AcquiredMinute: { } since } item &&
                PhysicalItems.Type(book,item.Name)?.FreshFor is int span && since + (long)span > state.Minute)
                limit = (int)Math.Min(limit,since + (long)span);
        return limit;
    }

    // The item inventory is the authority for custody and location. The
    // progress record never freezes an old owner or reveals a hidden move.
    internal static string Describe(BookEdition book,Scene scene,Reading state,ReaderDirective progress)
    {
        var job = progress.Job!;
        var line = $"Unfinished · {progress.Text} · {job.Remaining} min left";
        if (scene.Actions.Find(a => a.Id == job.ActionId)?.Timing?.Work is not { } work) return line;
        foreach (var id in work.Tools.Concat(work.Materials).Take(4))
        {
            if (!Carriers.Accessible(book,scene,state,id)) continue;
            string? detail = state.PersonalItems.Find(i => i.SourceId == id) switch
            {
                { Placement: { } p } item => $"{item.Name} {p.Preposition} {p.Surface}",
                { Container: { } container } item => $"{item.Name} in {container}",
                { HolderId: { } owner } item when owner == scene.ViewpointId => $"{item.Name} carried",
                null when scene.InitialPlacements.Find(p => p.Id == id) is { } placed => $"{placed.Name} on {placed.Surface}",
                _ => null
            };
            if (detail != null && PassageSafety.Allows(book,scene,state,detail)) line += " · " + detail;
        }
        return line;
    }

    internal static Reading Record(Reading state, Scene scene, StoryAction action,int worked,int remaining,int phase)
    {
        var job = new ActivityState(scene.Id,action.Id,worked,remaining,phase);
        var entry = new ReaderDirective(state.Revision,scene.ViewpointId,"activity",action.Label) { Job=job };
        return state with { Directives=[..state.Directives,entry] };
    }

    internal static IEnumerable<ReaderDirective> Current(Scene scene,Reading state)
    {
        if (state.Directives.Count == 0) yield break;
        var seen = new HashSet<string>();
        for (int i=state.Directives.Count-1; i>=0; i--)
        {
            var entry = state.Directives[i];
            if (entry.ActorId == scene.ViewpointId && entry.Revision <= state.Revision &&
                entry.Job is { } job && job.SceneId == scene.Id && seen.Add(job.ActionId) && !job.Abandoned)
                yield return entry;
        }
    }

    internal static bool Undone(Scene scene,Reading state,WorkRule? rule) => rule is { ResetEvents.Count: >0 } &&
        state.CharacterMemories.AsEnumerable().Reverse().TakeWhile(m => m.Revision == state.Revision).Any(m =>
            m.Kind == "event-observation" && m.CharacterId == scene.ViewpointId && m.SceneId == scene.Id &&
            m.EventId is { } id && rule.ResetEvents.Contains(id) && ReadingConcepts.Remembered(state,m));

    internal static Reading Invalidate(BookEdition book,Scene scene,Reading state)
    {
        if (book.FormatVersion < 20 || state.Directives.Count == 0) return state;
        foreach (var active in Current(scene,state))
        {
            var work = active.Job!;
            var rule = scene.Actions.Find(a => a.Id == work.ActionId)?.Timing?.Work;
            if (rule == null || !(state.Turns[^1].FromSceneId == scene.Id &&
                rule.ResetBy.Contains(state.Turns[^1].ActionId)) && !Undone(scene,state,rule)) continue;
            state = state with { Directives=[..state.Directives,active with
                { Revision=state.Revision, Kind="reset", Job=work with
                    { Abandoned=true, MinutesWorked=0, Remaining=work.MinutesWorked+work.Remaining, NextPhase=0 } }] };
        }
        return state;
    }

    internal static void Validate(BookEdition book,Scene scene,StoryAction action,WorkRule rule)
    {
        static bool Names(IReadOnlyList<string>? names,int maxLength = 100) => names is { Count: <= 12 } &&
            names.All(n => !string.IsNullOrWhiteSpace(n) && n.Length <= maxLength &&
                n.Trim() == n && !n.Any(char.IsControl)) &&
            names.DistinctBy(StoryEngine.MatchText).Count() == names.Count;
        bool Known(string id) => book.Scenes.Exists(s => s.InitialPlacements.Exists(i => i.Id == id) ||
            s.Possessions.Exists(i => i.Id == id)) ||
            book.Facts.Any(f => f.Id == id && f.Kind == "item" && FactVisibility.ForViewpoint(f,scene));
        if (book.FormatVersion < 20 || action.Timing?.Activity == null || !scene.Actions.Contains(action) ||
            !Names(rule.Resume,160) || !Names(rule.Tools) || !Names(rule.Materials) || !Names(rule.ResetBy) ||
            !Names(rule.ResetEvents) || rule.Tools.Intersect(rule.Materials).Any() ||
            rule.Tools.Concat(rule.Materials).Any(id => !Known(id)) ||
            rule.ResetBy.Any(id => id == action.Id || !scene.Actions.Exists(a => a.Id == id &&
                (a.To == null || a.To == scene.Id))) ||
            rule.ResetEvents.Any(id => !book.EventRules.Exists(e => e.Id == id &&
                e.Discoveries.Exists(d => d.SceneId == scene.Id))))
            throw new BookValidationException($"'{action.Id}' needs a local format 20 activity, known resources and supported setbacks.");
    }
}
