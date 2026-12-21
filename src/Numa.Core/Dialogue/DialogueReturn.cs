using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed partial class Scene
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DialogueReturn? ReplyReturn { get; init; }
}

// Offsets always refer to the unmodified narrator passage, even if an earlier
// choice changed the length of the words shown to this reader.
public sealed record DialogueReturn(string SourceId, string EntryAction, int OpeningStart, int Start, int End)
{
    public const int Format = 26;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReplyConsequences? Consequences { get; init; }

    internal static void Validate(BookEdition book, IReadOnlyDictionary<string, Scene> scenes,
        IReadOnlyDictionary<string, FactDefinition> facts)
    {
        var replies = book.Scenes.Where(s => s.ReplyReturn != null).ToArray();
        if (book.FormatVersion < Format && replies.Length > 0)
            throw new BookValidationException("Reply scenes require book format 26.");
        var previousEnds = new Dictionary<string, int>();
        foreach (var scene in replies.OrderBy(s => s.ReplyReturn!.Start))
        {
            var link = scene.ReplyReturn!;
            if (link.Consequences != null && book.FormatVersion < ReplyConsequences.Format)
                throw new BookValidationException("Shared memories of a reply require format 27.");
            if (string.IsNullOrEmpty(link.SourceId) || !scenes.TryGetValue(link.SourceId, out var source) ||
                source.ViewpointId != "source-narrator" || source.Ending || scene.Chapter != source.Chapter ||
                scene.ViewpointId == source.ViewpointId || scene.SourceEntryOffset is not int cut ||
                cut < 1 || cut >= link.Start || link.Start >= link.End || link.End >= source.Passage.Length ||
                link.OpeningStart < 0 || link.OpeningStart > cut - scene.Passage.Length ||
                !source.Passage.AsSpan(link.OpeningStart, scene.Passage.Length).SequenceEqual(scene.Passage) ||
                !source.Passage.AsSpan(cut, link.Start - cut).IsWhiteSpace() ||
                !source.Interventions.Any(i => i.ActionId == link.EntryAction && i.Offset == cut) ||
                source.Actions.Find(a => a.Id == link.EntryAction) is not { } entry ||
                entry.To != scene.Id || entry.Id != "enter-" + scene.Id || !ReadingControls.Navigation(entry) ||
                entry.Requires.Count != 0 || entry.NeedsSituation || scene.Actions is not [var first, var second] ||
                first.Passage != source.Passage[link.Start..link.End] || first.Passage == second.Passage ||
                !entry.Forbids.SequenceEqual([first.Id, second.Id]) || !SpeechAttribution.IsQuotedLine(scene.Passage) ||
                scene.Speech is not [{ Start: 0 } opening] || opening.Length != scene.Passage.Length ||
                opening.CharacterId == scene.ViewpointId || scene.People.All(p => p.Id != opening.CharacterId))
                throw new BookValidationException($"Invalid source, speakers or return position for {scene.Id}.");

            foreach (var action in scene.Actions)
                if (action.To != source.Id || ReadingControls.Utility(action) || action.Requires.Count + action.Forbids.Count != 0 ||
                    action.Add is not [var memory] || memory != action.Id || !facts.TryGetValue(memory, out var fact) ||
                    fact.ReaderVisible || fact.KnownTo is not [var owner] || owner != scene.ViewpointId ||
                    action.Passage.Length > 302 || !SpeechAttribution.IsQuotedLine(action.Passage) ||
                    action.Speech is not [{ Start: 0 } line] || line.CharacterId != scene.ViewpointId ||
                    line.Length != action.Passage.Length)
                    throw new BookValidationException($"Invalid answer or private memory for {scene.Id}.");

            if (link.Consequences?.Problem(first.Passage[1..^1], second.Passage[1..^1], book.Calendar) is { } problem)
                throw new BookValidationException(problem);

            // An answer cannot double as the question in another scene. After
            // a substitution that scene would replay the discarded source line.
            if (previousEnds.GetValueOrDefault(source.Id) > link.OpeningStart)
                throw new BookValidationException($"Two reply scenes share a line in chapter {scene.Chapter}. Choose one exchange.");
            previousEnds[source.Id] = link.End;
            bool Overlaps(int end, string quote) => end > cut && end - quote.Length < link.End;
            if (source.Interventions.Any(i => i.ActionId != entry.Id && i.Offset >= cut && i.Offset < link.End) ||
                source.SourceHandoffs.Any(h => Overlaps(h.EndOffset, h.Quote)) ||
                source.SourceSituations.Any(s => Overlaps(s.EndOffset, s.Quote)) ||
                source.Claims.Any(c => c.Start < link.End && c.Start + c.Quote.Length > link.OpeningStart))
                throw new BookValidationException($"Another decision or continuity change overlaps the reply in chapter {scene.Chapter}.");
        }
    }
}
