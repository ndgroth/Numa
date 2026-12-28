using Numa.Core;

namespace Numa.BookStudio;

public sealed record InitiativeRequestReview(int RequestTriggers, IReadOnlyList<RequestTrial> Trials)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GoalRevisitCoverage? Revisits { get; init; }
}
public sealed record RequestTrial(int Chapter, string ActionId, string Label, int Scheduled, int Applied, int Cancelled,
    int Pending, RequestComparison? Comparison);
public sealed record RequestComparison(int Minute, int NewObservations, int ChoicesGained, int ChoicesLost);

// Probe one eligible example per spoken request. Several actors or competing
// plans can answer the same request, so count decisions separately from requests.
internal sealed partial class InitiativePlaytest
{
    private const int TrialLimit = 16, DetourLimit = 16, MinuteLimit = 1440;
    private readonly BookEdition book;
    private readonly ILookup<string, StoryEventRule> byScene;
    private readonly HashSet<StoryTrigger> remaining;
    private readonly List<RequestTrial> trials = [];
    private int detours;

    internal InitiativePlaytest(BookEdition book)
    {
        this.book = book;
        var rules = book.EventRules.Where(r => r.Initiative?.Request != null && r.Trigger != null).ToArray();
        byScene = rules.ToLookup(r => r.Trigger!.SceneId, StringComparer.Ordinal);
        remaining = rules.Select(r => r.Trigger!).ToHashSet();
        revisits = RevisitPlans(book);
        revisitSites = revisits.Take(TrialLimit).ToLookup(r=>r.Earlier.SiteSceneId,StringComparer.Ordinal);
    }

    internal InitiativeRequestReview? Report() => trials.Count + remaining.Count == 0 && revisits.Length == 0 ? null :
        new(trials.Count + remaining.Count, trials.ToArray()) { Revisits=Coverage() };

    internal void Check(Reading state, Scene scene, IReadOnlyList<StoryAction> available, CancellationToken token)
    {
        if (revisits.Length>0) ProbeRevisits(state,scene,token);
        if (Full || scene.Interventions.Count > 0 || PovChoices.IsPicker(book, scene)) return;
        Probe(state, scene, available, token);
        // A request may be in an optional room one action off the principal
        // route. Follow the actual entrance, never manufacture a starting state.
        foreach (var action in available)
        {
            if (Full || detours >= DetourLimit) break;
            if (action.To is not { } target || target == scene.Id || !byScene.Contains(target) ||
                !byScene[target].Any(r => remaining.Contains(r.Trigger!)) ||
                book.FindScene(target) is not { Ending: false, Interventions.Count: 0 } destination ||
                destination.ViewpointId != scene.ViewpointId || ReadingControls.Utility(action)) continue;
            token.ThrowIfCancellationRequested();
            detours++;
            var arrived = StoryEngine.Apply(book, state, action.Id);
            if (arrived.SceneId == target) Probe(arrived, destination, StoryEngine.Available(book, arrived), token);
        }
    }

    private bool Full => trials.Count >= TrialLimit || remaining.Count == 0;

    private void Probe(Reading state, Scene scene, IReadOnlyList<StoryAction> available, CancellationToken token)
    {
        foreach (var request in byScene[scene.Id].GroupBy(r => r.Trigger!))
        {
            if (Full) return;
            if (!remaining.Contains(request.Key) ||
                available.FirstOrDefault(a => a.Id == request.Key.ActionId) is not { } action) continue;
            token.ThrowIfCancellationRequested();
            var ids = request.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            var asked = EditionPlaytest.Restore(StoryEngine.Apply(book, state, action.Id));
            bool Matches(StoryOccurrence e) => e.CauseRevision == asked.Revision && ids.Contains(e.InitialRule ?? e.RuleId);
            var due = asked.Events.Where(Matches).Select(e => e.DueMinute).DefaultIfEmpty(asked.Minute).Max();
            var after = Advance(asked, due, token);
            var decisions = after.Events.Where(Matches).ToArray();
            var applied = decisions.Where(e => e.Outcome == EventOutcome.Applied).ToArray();
            var cancelled = decisions.Count(e => e.Outcome == EventOutcome.Cancelled);
            trials.Add(new(scene.Chapter, action.Id, action.Label, decisions.Length, applied.Length, cancelled,
                decisions.Count(e => e.Outcome == EventOutcome.Pending),
                decisions.Length == 0 ? null : Compare(state, after, applied, scene, token)));
            remaining.Remove(request.Key);
        }
    }

    private Reading Advance(Reading from, int minute, CancellationToken token)
    {
        var minutes = minute - from.Minute;
        if (minutes is < 1 or > MinuteLimit ||
            book.FindScene(from.SceneId) is not { Ending: false, Interventions.Count: 0 } scene)
            return from;
        // A known decision window can end before the listener acts. At that
        // checkpoint explicitly choose to keep waiting, as a reader would.
        // Never skip an earlier unexpected interruption.
        var state = from;
        for (var step = 0; step < 8 && state.Minute < minute; step++)
        {
            token.ThrowIfCancellationRequested();
            var checkpoint = StoryTime.DecisionMinute(book, scene, state);
            var next = PhysicalItems.Wait(book, state, $"wait {minute - state.Minute} minutes")?.State;
            if (next == null || next.Minute <= state.Minute) break;
            state = next;
            if (state.Minute != checkpoint || state.SceneId != scene.Id) break;
        }
        return state;
    }

    private RequestComparison? Compare(Reading before, Reading asked, StoryOccurrence[] applied, Scene scene,
        CancellationToken token)
    {
        if (asked.SceneId != scene.Id) return null;
        var quiet = Advance(EditionPlaytest.Restore(before), asked.Minute, token);
        // Honour interrupts. Never compare two different places or times as
        // if the request alone accounted for every visible difference.
        if (quiet.Minute != asked.Minute || quiet.SceneId != scene.Id) return null;
        HashSet<string> Choices(Reading state) => StoryEngine.Available(book, state)
            .Where(a => !a.IsReaderControl && !ReadingControls.Utility(a)).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var left = Choices(quiet);
        var right = Choices(asked);
        var acted = applied.Select(e => e.RuleId).ToHashSet(StringComparer.Ordinal);
        IEnumerable<string> Seen(Reading state) => state.CharacterMemories
            .Where(m => m.CharacterId == scene.ViewpointId && m.Kind == "event-observation" && m.Revision > before.Revision &&
                m.EventId != null && acted.Contains(m.EventId)).Select(m => m.EventId!);
        return new(asked.Minute, Seen(asked).Except(Seen(quiet)).Count(), right.Except(left).Count(), left.Except(right).Count());
    }
}
