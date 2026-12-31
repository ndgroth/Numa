namespace Numa.Core;

// Compile references once per edition. Scene and action names are opaque.
// A cue must identify a single origin and one later, same-viewpoint use.
internal sealed class EncounterIndex
{
    internal sealed record Link(string Knowledge, string Cue, string Detail, int Chapter, bool Paired);

    private readonly Dictionary<(string Scene, string Action), Link> observations = [];
    private readonly Dictionary<(string Scene, string Action), Link> callbacks = [];

    internal Link? Observation(Scene scene, StoryAction action) => observations.GetValueOrDefault((scene.Id, action.Id));
    internal Link? Callback(Scene scene, StoryAction action) => callbacks.GetValueOrDefault((scene.Id, action.Id));

    internal static EncounterIndex Bind(BookEdition book)
    {
        var index = new EncounterIndex();
        var actions = book.Scenes.SelectMany(s => s.Actions.Select(a => (Scene: s, Action: a))).ToArray();
        var consumers = actions.Where(pair => pair.Action is
            { To: null, Requires.Count: 1 or 2, Remove.Count: 1, Add.Count: 0 } a &&
            a.Requires.Contains(a.Remove[0]) && (a.Quiet || ReadingControls.Memory(a)))
            .ToLookup(pair => pair.Action.Remove[0], StringComparer.Ordinal);
        var producers = actions.SelectMany(pair => pair.Action.Add).Concat(book.Rules.SelectMany(r => r.Action.Add))
            .Concat(book.EventRules.SelectMany(e => e.Add))
            .CountBy(id => id, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);

        foreach (var (scene, action) in actions)
        {
            if (action.To == null || action.To == scene.Id || action.Add.Count < 2 ||
                book.FindScene(action.To) is not { Ending: false } destination ||
                destination.ViewpointId != scene.ViewpointId) continue;

            if (CitedKnowledge(book, scene, action) is not { } fact ||
                action.Add.Where(id => book.FactsById[id].Kind == "event").Take(2).ToArray() is not [var cue]) continue;
            var knowledge = fact.Id;

            var link = new Link(knowledge, cue, fact.Label, scene.Chapter, false);
            if ((ReadingControls.Memory(action) || action.Quiet) && producers[cue] == 1 &&
                consumers[cue].Take(2).ToArray() is [var consumer] &&
                consumer.Scene.ViewpointId == scene.ViewpointId && consumer.Scene.Id != scene.Id &&
                consumer.Action.Passage == fact.Label && consumer.Action.Requires.All(id => id == cue || id == knowledge))
            {
                link = link with { Paired = true };
                index.callbacks.Add((consumer.Scene.Id, consumer.Action.Id), link);
            }
            index.observations.Add((scene.Id, action.Id), link);
        }
        return index;
    }

    internal static FactDefinition? CitedKnowledge(BookEdition book, Scene scene, StoryAction action)
    {
        if (action.Add.Where(id => book.FactsById[id].Kind == "knowledge").Take(2).ToArray() is not [var id]) return null;
        var fact = book.FactsById[id];
        return FactVisibility.ForViewpoint(fact, scene) && fact.Label.Length is >= 3 and <= 320 &&
            Cited(scene.Passage, fact.Label) ? fact : null;
    }

    // A longer passage may retain a complete observation at a paragraph
    // boundary. Never guess which occurrence a repeated phrase refers to.
    internal static bool Cited(string passage, string detail)
    {
        if (passage == detail) return true;
        if (detail.Length is 0 or > 320 || detail[^1] is not ('.' or '!' or '?')) return false;
        var start = passage.IndexOf(detail, StringComparison.Ordinal);
        if (start < 0 || start != passage.LastIndexOf(detail, StringComparison.Ordinal)) return false;
        var end = start + detail.Length;
        return (start == 0 || passage.AsSpan(0, start).EndsWith("\n\n", StringComparison.Ordinal)) &&
            (end == passage.Length || char.IsWhiteSpace(passage[end]));
    }
}
