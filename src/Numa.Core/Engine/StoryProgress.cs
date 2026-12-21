namespace Numa.Core;

public sealed record ObjectRequirement(string ItemId, string Access, bool Missing = false)
{
    public int? MinimumValue { get; init; }
}
public sealed record ArcRequirement(string ArcId, string Stage);
public sealed record ArcChange(string ArcId, string Stage, string Status, string? Evidence = null)
{
    public List<string> KnownTo { get; init; } = [];
    public List<ArcRequirement> DependsOn { get; init; } = [];
    public string? ReaderLabel { get; init; }
}
public sealed record ArcProgress(ArcChange Change, string SceneId, int Revision);

internal static class StoryProgress
{
    internal static bool Matches(BookEdition book, Scene scene, Reading state, ObjectRequirement? requirement)
    {
        if (requirement is null) return true;
        var available = requirement.Access == "carried"
            ? state.PersonalItems.Any(i => i.SourceId == requirement.ItemId && i.HolderId == scene.ViewpointId && !i.Consumed)
            : IncidentalActions.VisibleInScene(scene,state,requirement.ItemId);
        if (available && requirement.MinimumValue is int minimum)
        {
            var name = state.PersonalItems.Find(i => i.SourceId == requirement.ItemId)?.Name ??
                scene.InitialPlacements.Find(p => p.Id == requirement.ItemId)?.Name;
            available = name is not null && PhysicalItems.Type(book,name)?.Value >= minimum;
        }
        return available != requirement.Missing;
    }

    internal static bool Meets(Reading state, ArcRequirement requirement, string? viewer = null)
    {
        var current = state.Progress.LastOrDefault(p => p.Change.ArcId == requirement.ArcId &&
            (viewer is null || p.Change.KnownTo.Contains(viewer)));
        return current?.Change.Stage == requirement.Stage;
    }

    internal static Reading Record(Reading state, string sceneId, IEnumerable<ArcChange> changes)
    {
        var applicable = changes.Where(change =>
            {
                var last = state.Progress.LastOrDefault(p => p.Change.ArcId == change.ArcId)?.Change;
                return (last?.Stage != change.Stage || last.Status != change.Status || change.KnownTo.Except(last.KnownTo).Any()) &&
                    change.DependsOn.All(requirement => Meets(state,requirement));
            })
            .Select(change =>
            {
                var last = state.Progress.LastOrDefault(p => p.Change.ArcId == change.ArcId)?.Change;
                return new ArcProgress(last?.Stage == change.Stage && last.Status == change.Status
                    ? change with { KnownTo = last.KnownTo.Union(change.KnownTo,StringComparer.Ordinal).ToList() } : change,sceneId,state.Revision);
            }).ToArray();
        return applicable.Length == 0 ? state : state with { Progress = [..state.Progress,..applicable] };
    }

    internal static Reading Observe(BookEdition book, Scene scene, Reading state)
    {
        if (book.BeatIndex is null || book.Arcs.Count == 0) return state;
        var facts = state.Facts.ToHashSet(StringComparer.Ordinal);
        var observed = book.BeatIndex[scene.Id].Where(entry => entry.Beat.Evidence is not null &&
            entry.Beat.Requires.All(facts.Contains) && !entry.Beat.Forbids.Any(facts.Contains) &&
            CanObserve(entry))
            .Select(entry => new ArcChange(entry.Position.ArcId,entry.Beat.Id,"progress",entry.Beat.Evidence)
                { KnownTo = [scene.ViewpointId] });
        return Record(state,scene.Id,observed);

        bool CanObserve(AnchoredBeat entry)
        {
            var history = state.Progress.Where(p => p.Change.ArcId == entry.Position.ArcId);
            var last = history.LastOrDefault()?.Change;
            return last?.Status is not ("resolved" or "abandoned") && (last?.Stage == entry.Beat.Id
                ? !last.KnownTo.Contains(scene.ViewpointId) : !history.Any(p => p.Change.Stage == entry.Beat.Id));
        }
    }
}
