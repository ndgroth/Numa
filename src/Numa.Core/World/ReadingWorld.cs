namespace Numa.Core;

// Evidence is an exact excerpt of the visible source of an inference. Observation
// is the new detail actually disclosed in this reading, never an edition fact.
public sealed record WorldDetail(string Kind, string Name, string Evidence, string Observation, string Recall, string Memory)
{
    public string? At { get; init; }
    public WorldRoute? Route { get; init; }
    public WorldObject? Object { get; init; }
    public WorldResident? Resident { get; init; }
}
public sealed record WorldAddition(int Revision, string SceneId, string ViewpointId, string Location, WorldDetail Detail)
{
    public int Position { get; init; } = -1;
    public int Anchor { get; init; }
}
public sealed record BranchChapter(int Revision, int Number, string Title, string Objective, string Progress, string? Location = null);
public sealed record ReadingBranch(int Revision, string Commitment, int? EndingRevision = null)
{
    public IReadOnlyList<BranchChapter> Chapters { get; init; } = [];
}
public sealed record BranchTurn(string? Commitment, bool Ending);

public static partial class ReadingWorld
{
    public static ReadingBranch? BranchAt(Reading reading, int revision)
    {
        if (reading.Branch is not { } branch || branch.Revision > revision) return null;
        return branch with
        {
            EndingRevision = branch.EndingRevision > revision ? null : branch.EndingRevision,
            Chapters = branch.Chapters.Where(c => c.Revision <= revision).ToList()
        };
    }

    public static Reading StartChapter(BookEdition book,Reading reading, Scene scene, string title, string location, string objective, string progress)
    {
        if (book.AuthorPolicy!=null && (!book.AuthorPolicy.AlternativeEndings ||
            !AuthorialIntegrity.CanInventSequence(book,scene)) ||
            reading.Branch is not { EndingRevision: null } branch || reading.Turns.LastOrDefault() is not { } turn ||
            turn.Revision != reading.Revision || branch.Chapters.LastOrDefault()?.Revision >= reading.Revision ||
            !turn.Passage.Contains(objective,StringComparison.Ordinal) || !turn.Passage.Contains(progress,StringComparison.Ordinal))
            throw new InvalidOperationException("The new chapter must follow the committed passage.");
        var chapter = new BranchChapter(reading.Revision, checked(scene.Chapter + branch.Chapters.Count + 1),title,objective,progress,location);
        return reading with { Branch = branch with { Chapters = [..branch.Chapters,chapter] } };
    }

    public static IEnumerable<string> Observations(Scene scene, Reading reading, BookEdition? book = null) =>
        CurrentDetails(scene,reading,book).Concat(Known(scene,reading).Select(entry =>
            entry.Detail.Route != null || entry.Detail.Resident != null || entry.Detail.Object != null
                ? entry.Detail.Memory : entry.Detail.Observation)).Distinct(StringComparer.Ordinal);

    public static Reading Record(BookEdition book,Reading reading, Scene scene, string location, IReadOnlyList<WorldDetail> details)
    {
        var additions = reading.Additions.ToList();
        int position = Position(reading);
        int anchor = Anchor(reading);
        foreach (var detail in details)
        {
            if (detail.Route?.MapWalk!=null || !AuthorialIntegrity.AllowsDetail(book,scene,detail))
                throw new InvalidOperationException("This edition does not allow that additional detail.");
            int at = detail.At == null ? position : additions.FindIndex(a => a.Detail.Name == detail.At && a.Detail.Route != null);
            if (detail.At != null && at < 0) throw new InvalidOperationException("This place is unknown.");
            additions.Add(new(reading.Revision,scene.Id,scene.ViewpointId,location,detail) { Position = at, Anchor = anchor });
        }
        return reading with { Additions = additions };
    }

    private static IEnumerable<(int Index, WorldDetail Detail)> Known(Scene scene, Reading reading)
    {
        int remaining = 12;
        for (int i = reading.Additions.Count - 1; i >= 0 && remaining > 0; i--)
        {
            var addition = reading.Additions[i];
            if (addition.ViewpointId != scene.ViewpointId || addition.Revision > reading.Revision) continue;
            yield return (i,addition.Detail);
            remaining--;
        }
    }

    // Seeing an object grants no possession. Seeing someone grants neither
    // speech nor comprehension. An observer can recall the encounter offline.
    internal static IEnumerable<StoryAction> Recall(BookEdition book, Scene scene, Reading reading, List<StoryAction> eligible)
    {
        if (reading.Additions.Count == 0 || scene.Interventions.Count != 0) yield break;
        var reserved = eligible.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var labels = eligible.SelectMany(a => a.Aliases.Append(a.Label)).Select(StoryEngine.MatchText)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var (index,detail) in Known(scene,reading))
        {
            if (!AuthorialIntegrity.AllowsDetail(book,scene,detail)) continue;
            var id = $"recall-addition-{index}";
            if (!reserved.Add(id) || !labels.Add(StoryEngine.MatchText(detail.Recall)) ||
                !PassageSafety.Allows(book,scene,reading,detail.Recall) ||
                !PassageSafety.Allows(book,scene,reading,detail.Memory)) continue;
            yield return new StoryAction { Id = id, Label = detail.Recall, Passage = detail.Memory, IsWorldRecall = true, Quiet = true };
        }
    }

    public static bool Fits(BookEdition book, Scene scene, Reading reading, IReadOnlyList<WorldDetail> details,
        string visible, string opening)
    {
        if (details.Count is < 1 or > 3 || details.Any(d=>!AuthorialIntegrity.AllowsDetail(book,scene,d))) return false;
        var names = reading.Additions.Select(a => a.Detail.Name)
            .Concat(book.Characters.SelectMany(c => c.Aliases.Append(c.Name)))
            .Concat(scene.People.Select(p => p.Name)).Append(scene.ViewpointName).Append(scene.Location)
            .Concat(reading.PersonalItems.Select(i => i.Name)).Concat(scene.IncidentalItems)
            .Select(StoryEngine.MatchText).ToHashSet(StringComparer.Ordinal);
        var labels = reading.Additions.Select(a => a.Detail.Recall).Concat(scene.Actions.Select(a => a.Label))
            .Select(StoryEngine.MatchText).ToHashSet(StringComparer.Ordinal);
        foreach (var detail in details)
        {
            var name = StoryEngine.MatchText(detail.Name);
            if (detail.Kind is not ("person" or "place" or "object") || name.Length == 0 || !names.Add(name) ||
                !labels.Add(StoryEngine.MatchText(detail.Recall)) || IncidentalActions.IsProtected(book,new(detail.Name,null)) ||
                detail.Evidence.Length < 3 || !detail.Evidence.Any(char.IsLetterOrDigit) ||
                !visible.Contains(detail.Evidence,StringComparison.Ordinal) ||
                !opening.Contains(detail.Observation,StringComparison.Ordinal) ||
                !detail.Observation.Contains(detail.Name,StringComparison.OrdinalIgnoreCase) ||
                !detail.Recall.Contains(detail.Name,StringComparison.OrdinalIgnoreCase) ||
                !detail.Memory.Contains(detail.Name,StringComparison.OrdinalIgnoreCase)) return false;
        }
        return FitsInteractions(book,scene,reading,details,visible);
    }

    internal static ReadingBranch? Advance(Reading reading, BranchTurn? turn, string passage)
    {
        if (reading.Branch is null && turn is null) return null;
        if (reading.Branch is null && turn is { Commitment: { Length: >= 3 and <= 240 } change, Ending: false } &&
            change.Any(char.IsLetterOrDigit) && passage.Contains(change,StringComparison.Ordinal))
            return new(reading.Revision + 1,change);
        if (reading.Branch is { EndingRevision: null } active && turn is { Commitment: null })
            return turn.Ending ? active with { EndingRevision = reading.Revision + 1 } : active;
        throw new InvalidOperationException("Fork before this decision to follow another route.");
    }
}
