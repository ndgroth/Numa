namespace Numa.Core;

// A reviewed excerpt is a potential sightline, never proof that anyone saw it.
public sealed record VisibleAction(string SceneId, string ActionId, string Excerpt, string? TargetId = null);

internal static class ActionSight
{
    internal static IReadOnlyDictionary<(string, string), VisibleAction> Index(BookEdition book,
        IReadOnlyList<VisibleAction> entries)
    {
        if (entries.Count > 2048) throw new InvalidDataException("Too many visible actions.");
        var index = new Dictionary<(string, string), VisibleAction>();
        foreach (var item in entries)
        {
            if (item is not { SceneId.Length: > 0, ActionId.Length: > 0, Excerpt.Length: >= 8 and <= 240 } ||
                !PrivatePurpose.Line(item.Excerpt, 240) || item.Excerpt.AsSpan().ContainsAny("\"“”«»") ||
                book.FindScene(item.SceneId) is not { Ending: false, ReplyReturn: null } scene ||
                scene.ViewpointId == "source-narrator" || PovChoices.IsPicker(book, scene) ||
                scene.Actions.Find(a => a.Id == item.ActionId) is not
                    { WitnessSummary: null, Hearing: null, Account: null, Participation: null, ParticipationRequires: null } action ||
                action.IsReaderControl || ReadingControls.Utility(action) || action.IsIncidental ||
                !action.Passage.Contains(item.Excerpt, StringComparison.Ordinal) ||
                action.To != null && (book.FindScene(action.To) is not { } to ||
                    to.ViewpointId != scene.ViewpointId || to.HistoryScope != scene.HistoryScope) ||
                item.TargetId != null && !scene.People.Exists(p => p.Id == item.TargetId && p.Id != scene.ViewpointId) ||
                !index.TryAdd((scene.Id, action.Id), item))
                throw new InvalidDataException("The visible action must cite a performed passage in this edition.");
        }
        return index;
    }

    internal static void Record(VisibleAction sight, Scene scene, Reading state, StoryAction action, Turn turn,
        List<CharacterMemory> memories)
    {
        if (ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful || turn.Interior != null ||
            turn.ReportedSpeech || turn.Attempt?.Result is "failure" or "partial" ||
            !PersonalSignal.Performed(scene, action, turn) || !scene.Canonical.Actions.Contains(action)) return;
        foreach (var person in scene.People)
        {
            if (person.Id == scene.ViewpointId || person.LocalAddress ||
                !SocialInteractions.Recognized(scene, state, person) ||
                !Attention.Sees(scene, scene.ViewpointId, person.Id) ||
                !ActionHearing.SafeSight(scene, state, person.Id, sight.Excerpt)) continue;
            var subjectName = CharacterDialogue.MemoryName(scene, state, person.Id, scene.ViewpointId, person.SubjectName);
            memories.Add(new(person.Id, scene.ViewpointId, "witnessed-action", sight.Excerpt,
                scene.Id, turn.Revision, subjectName) { TriggerActionId = action.Id });
        }
    }
}
