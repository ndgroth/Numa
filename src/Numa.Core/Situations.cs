using System.Globalization;

namespace Numa.Core;

// Each independently changing quantity or progression gets its own identity.
// The edition defines what the scale means and whether numbers may be displayed.
public sealed record SituationDefinition(string Id, string SubjectId, string Label)
{
    public string? Kind { get; init; }
    public string? CounterpartyId { get; init; }
    public string? Unit { get; init; }
    public decimal? InitialValue { get; init; }
    public decimal? Minimum { get; init; }
    public decimal? Maximum { get; init; }
    public bool ShowValue { get; init; } = true;
    public IReadOnlyList<SituationLevel> Levels { get; init; } = [];
    public IReadOnlyList<string>? KnownTo { get; init; }
    public string? Evidence { get; init; }
}

public sealed record SituationLevel(decimal From, string Label);

public sealed record SituationRequirement(string SituationId)
{
    public bool? Active { get; init; }
    public decimal? AtLeast { get; init; }
    public decimal? AtMost { get; init; }
}

public sealed record SituationChange(string SituationId)
{
    public decimal? Initialize { get; init; }
    public decimal? Set { get; init; }
    // At a later source encounter, only continue the cited sequence if this
    // reading still agrees with the previous observation.
    public decimal? Follows { get; init; }
    public decimal? Delta { get; init; }
    public bool Observe { get; init; }
    public bool Close { get; init; }
    public IReadOnlyList<string>? KnownTo { get; init; }
    public string? Evidence { get; init; }
}

public sealed record SourceSituation(int EndOffset,string Quote,SituationChange Change);

public enum SituationCause { Initial, Scenario, Entry, Action, Event, Source, Volume }

// A null Value closes a previously active situation. No receipt means unknown.
// Observers retain their own last report, even when the real value changes elsewhere.
public sealed record SituationRecord(string SituationId, decimal? Value, int Revision, int Minute,
    SituationCause Cause, string SourceId, string SceneId, IReadOnlyList<string> KnownTo)
{
    public bool Observation { get; init; }
    public string? Evidence { get; init; }
}

public static partial class Situations
{
    public static IReadOnlyList<string> Visible(BookEdition book, Scene scene, Reading state, string? alsoKnownTo = null,
        int limit = int.MaxValue)
    {
        if (state.SituationHistory.Count == 0 || limit <= 0) return [];
        Dictionary<string,decimal?>? shared = null;
        if (alsoKnownTo is not null)
        {
            shared = new(StringComparer.Ordinal);
            foreach (var record in state.SituationHistory)
                if (record.KnownTo.Contains(alsoKnownTo)) shared[record.SituationId] = record.Value;
        }
        var known = new HashSet<string>(StringComparer.Ordinal);
        var labels = new List<string>();
        for (int i = state.SituationHistory.Count - 1; i >= 0; i--)
        {
            var record = state.SituationHistory[i];
            if (!record.KnownTo.Contains(scene.ViewpointId) || !known.Add(record.SituationId) ||
                record.Value is not decimal value || !book.SituationsById.TryGetValue(record.SituationId,out var definition)) continue;
            if (shared is not null && shared.GetValueOrDefault(record.SituationId) != value) continue;
            var level = definition.Levels.LastOrDefault(l => l.From <= value)?.Label;
            var amount = definition.ShowValue ? value.ToString(CultureInfo.InvariantCulture) +
                (definition.Unit is null ? "" : " " + definition.Unit) : null;
            var detail = amount is null ? level : level is null ? amount : $"{amount} · {level}";
            var reported = definition.SubjectId == scene.ViewpointId ? "" : " (last observed)";
            labels.Add($"{definition.Label} — {detail}{reported}");
            if (labels.Count >= limit) break;
        }
        return labels;
    }

    internal static SituationRecord? Last(Reading state, string id, string? viewer = null) =>
        state.SituationHistory.LastOrDefault(entry => entry.SituationId == id &&
            (viewer is null || entry.KnownTo.Contains(viewer)));

    internal static bool HasCurrentKnowledge(Reading state,SituationRecord? current,string viewer) =>
        current != null && Last(state,current.SituationId,viewer) is { } known && known.Value == current.Value;

    internal static bool Meets(Reading state, SituationRequirement requirement, string? viewer)
    {
        var current = Last(state,requirement.SituationId);
        if (current is null) return false;
        if (viewer is not null && !HasCurrentKnowledge(state,current,viewer)) return false;
        return Matches(current,requirement);
    }

    internal static bool Matches(SituationRecord current,SituationRequirement requirement)
    {
        if (requirement.Active == false) return current.Value is null;
        return current.Value is decimal value && !(value < requirement.AtLeast || value > requirement.AtMost);
    }

    internal static bool Eligible(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (!action.SituationRequires.All(r => Meets(state,r,scene.ViewpointId))) return false;
        foreach (var change in action.SituationChanges)
        {
            var last = Last(state,change.SituationId);
            if ((change.Delta.HasValue || change.Close) &&
                Last(state,change.SituationId,scene.ViewpointId)?.Value != last?.Value) return false;
            if (!TryValue(book.SituationsById[change.SituationId],change,last,out _)) return false;
        }
        return true;
    }

    internal static Reading Start(BookEdition book, Scene scene, Reading state, Scenario? scenario)
    {
        if (book.Situations.Count == 0) return state;
        var restored = state.SituationHistory.Select(record => record.SituationId).ToHashSet(StringComparer.Ordinal);
        var initial = book.Situations.Where(d => d.InitialValue.HasValue && !restored.Contains(d.Id)).Select(d =>
            new SituationRecord(d.Id,d.InitialValue,0,state.Minute,SituationCause.Initial,d.Id,scene.Id,d.KnownTo ?? [d.SubjectId])
                { Evidence = d.Evidence }).ToList();
        initial.AddRange(state.SituationHistory);
        var opened = state with { SituationHistory=initial };
        if (scenario is not null)
            opened = Apply(book,opened,scenario.SituationChanges,SituationCause.Scenario,scenario.Id,scene.Id);
        return Enter(book,scene,opened);
    }

    internal static Reading Enter(BookEdition book, Scene scene, Reading state) =>
        scene.SituationChanges.Count == 0 ? state :
            Apply(book,state,scene.SituationChanges,SituationCause.Entry,scene.Id,scene.Id);

    internal static Reading ObserveOnReturn(BookEdition book, Scene scene, Reading state)
    {
        // Repeat observations only, never deposits, charges or other entry effects.
        var observations = scene.SituationChanges.Where(c => c.Observe &&
            Last(state,c.SituationId) is { } current &&
            (c.KnownTo ?? book.SituationsById[c.SituationId].KnownTo ??
                [book.SituationsById[c.SituationId].SubjectId]).Any(actor => !HasCurrentKnowledge(state,current,actor)))
            .ToArray();
        return Apply(book,state,observations,SituationCause.Entry,scene.Id,scene.Id);
    }

    internal static Reading ReadSourceThrough(BookEdition book, Scene scene, Reading state, int offset)
    {
        if (scene.SourceSituations.Count == 0 || scene.SourceSituations[0].EndOffset > offset) return state;
        var consumed = state.SituationHistory.Where(r => r.Cause == SituationCause.Source && r.SceneId == scene.Id)
            .Select(r => (r.SituationId,r.SourceId)).ToHashSet();
        // A long section can commit many consecutive observations. Build the new
        // history once and let later observations see the earlier ones in order.
        var updated = state with { SituationHistory=[..state.SituationHistory] };
        foreach (var point in scene.SourceSituations)
        {
            if (point.EndOffset > offset) break;
            var sourceId = point.EndOffset.ToString(CultureInfo.InvariantCulture);
            if (!consumed.Add((point.Change.SituationId,sourceId))) continue;
            if (!TryRecord(book,updated,point.Change,SituationCause.Source,sourceId,scene.Id,state.Minute,out var receipt))
                throw new InvalidOperationException("The source observation is outside its supported scale.");
            if (receipt is not null) updated.SituationHistory.Add(receipt);
        }
        return updated.SituationHistory.Count == state.SituationHistory.Count ? state : updated;
    }

    internal static Reading Apply(BookEdition book, Reading state, IReadOnlyList<SituationChange> changes,
        SituationCause cause, string sourceId, string sceneId) =>
        TryApply(book,state,changes,cause,sourceId,sceneId,state.Minute) ??
        throw new InvalidOperationException("The changes are unavailable in this situation.");

    internal static Reading? ApplyEvent(BookEdition book, Reading state, StoryEventRule rule, int minute) =>
        rule.SituationRequires.All(r => Meets(state,r,null))
            ? TryApply(book,state,rule.SituationChanges,SituationCause.Event,rule.Id,rule.SiteSceneId,minute)
            : null;

    // Conditions and changes in a group all read the same before-state. Commit only
    // after every adjustment succeeds, including exact balance and capacity limits.
    private static Reading? TryApply(BookEdition book, Reading state, IReadOnlyList<SituationChange> changes,
        SituationCause cause, string sourceId, string sceneId, int minute)
    {
        if (changes.Count == 0) return state;
        var receipts = new List<SituationRecord>(changes.Count);
        foreach (var change in changes)
        {
            if (!TryRecord(book,state,change,cause,sourceId,sceneId,minute,out var receipt)) return null;
            if (receipt is not null) receipts.Add(receipt);
        }
        return receipts.Count == 0 ? state : state with { SituationHistory=[..state.SituationHistory,..receipts] };
    }

    private static bool TryRecord(BookEdition book, Reading state, SituationChange change, SituationCause cause,
        string sourceId, string sceneId, int minute, out SituationRecord? receipt)
    {
        receipt = null;
        var definition = book.SituationsById[change.SituationId];
        var last = Last(state,definition.Id);
        if (last is not null && (change.Initialize.HasValue ||
            change.Follows is decimal expected && last.Value != expected)) return true;
        if (!TryValue(definition,change,last,out var value))
            return cause == SituationCause.Entry && (change.Observe || change.Close);
        receipt = new(definition.Id,value,state.Revision,minute,cause,sourceId,sceneId,
            change.KnownTo ?? definition.KnownTo ?? [definition.SubjectId])
            { Observation=change.Observe, Evidence=change.Evidence };
        return true;
    }

    private static bool TryValue(SituationDefinition definition, SituationChange change, SituationRecord? last, out decimal? value)
    {
        value = change.Initialize ?? change.Set;
        if (change.Close) return last?.Value is not null;
        if (change.Observe)
        {
            value = last?.Value;
            return last is not null;
        }
        if (change.Delta is decimal delta)
        {
            if (last?.Value is not decimal before) return false;
            try
            {
                value = before + delta;
                if (value - before != delta || value - delta != before) return false;
            }
            catch (OverflowException) { return false; }
        }
        return value.HasValue && InBounds(definition,value.Value);
    }

    private static bool InBounds(SituationDefinition definition, decimal value) =>
        !(value < definition.Minimum || value > definition.Maximum);
}
