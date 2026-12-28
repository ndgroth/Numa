using System.Text.Json.Serialization;
using System.Runtime.CompilerServices;

namespace Numa.Core;

public sealed record PriorDecision(string SceneId, string ActionId);
public sealed record StoryContinuation(string Id, string SceneId, string Label, string Passage,
    IReadOnlyList<PriorDecision> After, string? Finish = null, IReadOnlyList<string>? Requires = null);

public sealed partial class StoryAction
{
    [JsonIgnore] internal int? ContinuationOf { get; init; }
    [JsonIgnore] public bool IsAlternateEnding => ContinuationOf != null && To != null;
}

// Supplemental choices have no authority to open a route. Each can either stay
// here once or follow a simple, currently available closing link. Only a
// completed decision in this viewpoint's own history can earn one.
internal sealed class ContinuationIndex
{
    private sealed record Step(Scene Scene, StoryAction Action);
    private sealed record Choice(string Id, string Label, string Passage, Step[] After,
        StoryAction? Finish, string[] Requires);
    private readonly Dictionary<string, List<Choice>> byScene = new(StringComparer.Ordinal);
    private readonly HashSet<string> ids = new(StringComparer.Ordinal);
    internal IReadOnlyList<StoryContinuation> Choices { get; }
    private readonly ConditionalWeakTable<Reading, Evidence> evidence = new();
    private sealed record Evidence(Turn Last, Dictionary<string, int> Earned);

    internal ContinuationIndex(BookEdition book, IReadOnlyList<StoryContinuation> choices)
    {
        if (choices.Count is < 1 or > 512) throw Invalid();
        Choices = choices.ToArray();
        var reserved = book.Scenes.SelectMany(s => s.Actions).Select(a => a.Id)
            .Concat(book.RulesByAction.Keys).ToHashSet(StringComparer.Ordinal);
        foreach (var entry in choices)
        {
            if (entry is not { Id.Length: > 0 and <= 100, SceneId.Length: > 0, After.Count: >= 1 and <= 4,
                    Passage.Length: > 0 and <= 600 } ||
                !entry.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') ||
                reserved.Contains(entry.Id) || !ids.Add(entry.Id) ||
                ReadingControls.Utility(new() { Id = entry.Id, Label = entry.Label, Passage = entry.Passage }) ||
                !PrivatePurpose.Line(entry.Label, 160) || string.IsNullOrWhiteSpace(entry.Passage) ||
                entry.Passage.Any(c => char.IsControl(c) && c != '\n') ||
                book.FindScene(entry.SceneId) is not { Ending: false, HistoryScope: null, Interventions.Count: 0,
                    ReplyReturn: null } scene || scene.ViewpointId == "source-narrator" || PovChoices.IsPicker(book, scene) ||
                entry.Requires is { Count: > 8 } || entry.Requires?.Any(f => f == null || !book.FactsById.ContainsKey(f)) == true)
                throw Invalid();
            StoryAction? finish = null;
            if (entry.Finish != null)
            {
                finish = scene.Actions.Find(a => a.Id == entry.Finish);
                if (finish?.To is not { } to || !ReadingControls.Continue(finish) ||
                    finish.Minutes != 0 || finish.Add.Count != 0 || finish.EffectiveRemovals.Count != 0 ||
                    finish.Timing != null || finish.Participation != null || finish.SituationChanges.Count != 0 ||
                    finish.ArcChanges.Count != 0 || finish.Speech.Count != 0 ||
                    book.FindScene(to) is not { Ending: true, HistoryScope: null } ending ||
                    ending.ViewpointId != scene.ViewpointId) throw Invalid();
            }
            int previous = 0;
            var steps = new List<Step>();
            foreach (var decision in entry.After)
            {
                if (decision is not { SceneId.Length: > 0, ActionId.Length: > 0 } ||
                    book.FindScene(decision.SceneId) is not { HistoryScope: null, Ending: false } origin ||
                    origin.ViewpointId != scene.ViewpointId || origin.Chapter < previous || origin.Chapter > scene.Chapter ||
                    origin.Actions.Find(a => a.Id == decision.ActionId) is not { Participation: null } action ||
                    ReadingControls.Utility(action) || action.IsReaderControl || action.IsIncidental ||
                    action.To is { } next && book.FindScene(next)?.ViewpointId != scene.ViewpointId)
                    throw Invalid();
                steps.Add(new(origin, action));
                previous = origin.Chapter;
            }
            if (!byScene.TryGetValue(scene.Id, out var group)) byScene[scene.Id] = group = [];
            if (group.Count >= 3 || group.Any(c => ReaderIntentions.EquivalentCommands(c.Label, entry.Label)))
                throw Invalid();
            group.Add(new(entry.Id, entry.Label, entry.Passage, [..steps], finish, [..entry.Requires ?? []]));
        }
        static InvalidDataException Invalid() => new("Invalid continuation decision or closing route.");
    }

    // Only consult the history at a possible continuation. A very early
    // decision can survive a long book. A different fork gets its own index.
    private Evidence Project(Reading reading)
    {
        var earned = new Dictionary<string, int>(StringComparer.Ordinal);
        var group = byScene[reading.SceneId];
        Span<int> matched = stackalloc int[3];
        matched.Clear();
        for (int i = 0; i < reading.Turns.Count; i++)
        {
            var turn = reading.Turns[i];
            if (turn.Revision != i + 1 || turn.Minute > reading.Minute ||
                i > 0 && (reading.Turns[i - 1].Minute > turn.Minute || reading.Turns[i - 1].SceneId != turn.FromSceneId))
            {
                earned.Clear();
                break;
            }
            if (turn.Attempt?.Result is "failure" or "partial") continue;
            for (int j = 0; j < group.Count; j++)
            {
                var choice = group[j];
                if (turn.ActionId == choice.Id)
                {
                    matched[j] = choice.After.Length;
                    earned.Remove(choice.Id);
                }
                if (matched[j] == choice.After.Length) continue;
                var step = choice.After[matched[j]];
                if (PersonalSignal.Performed(step.Scene, step.Action, turn) && ++matched[j] == choice.After.Length)
                    earned[choice.Id] = turn.Revision;
            }
        }
        return new(reading.Turns[^1], earned);
    }

    internal void Append(BookEdition book, Scene scene, Reading reading, List<StoryAction> allowed)
    {
        if (!byScene.TryGetValue(scene.Id, out var group) || allowed.Count == 0 ||
            reading.Turns.Count == 0 || reading.Revision != reading.Turns.Count ||
            reading.Turns[^1].SceneId != scene.Id || reading.Environment != null ||
            !ReaderIntentions.Available(scene, reading) || ReaderIntentions.Freedom(reading) == NarrativeFreedom.Faithful)
            return;
        var history = evidence.GetValue(reading, Project);
        if (!ReferenceEquals(history.Last, reading.Turns[^1]))
        {
            history = Project(reading);
            evidence.AddOrUpdate(reading, history);
        }
        foreach (var choice in group)
        {
            if (choice.Finish != null && !allowed.Contains(choice.Finish) ||
                choice.After.Any(s => book.ProfileIdentities.At(s.Scene.ViewpointId, null, s.Scene.Chapter) !=
                    book.ProfileIdentities.At(scene.ViewpointId, null, scene.Chapter)) ||
                !choice.Requires.All(reading.Facts.Contains) || !history.Earned.TryGetValue(choice.Id, out int from)) continue;
            ConsequenceActions.TryOffer(book, scene, reading, allowed, new()
            {
                Id = choice.Id, Label = choice.Label, Passage = choice.Passage, ContinuationOf = from,
                To = choice.Finish?.To
            });
        }
    }

    internal static void Verify(BookEdition book, Reading reading, StoryAction action)
    {
        if (action.ContinuationOf == null) return;
        if (!StoryEngine.Available(book, reading).Any(a =>
                a.Id == action.Id && a.ContinuationOf == action.ContinuationOf && a.Label == action.Label &&
                a.To == action.To && a.Passage == action.Passage))
            throw new InvalidOperationException("The earlier decision no longer supports this choice.");
    }
}
