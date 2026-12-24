namespace Numa.Core;

internal static partial class BookValidator
{
    private static void ValidatePerspectives(BookEdition book,IReadOnlyDictionary<string,Scene> scenes)
    {
        if (book.Rules.Any(r => r.Action.PerspectiveRequires != null))
            throw new BookValidationException("A viewpoint prerequisite must belong to a local choice.");
        foreach (var scene in book.Scenes)
        {
            if (scene.Perspectives is not { Count: <= PerspectiveEvidence.Limit })
                throw new BookValidationException($"Invalid viewpoint evidence in '{scene.Id}'.");
            if (scene.Perspectives.Count == 0 && !scene.Actions.Any(a => a.PerspectiveRequires != null)) continue;
            if (book.FormatVersion < BookEdition.PerspectiveFormat || scene.Ending || scene.Chapter < 1 ||
                scene.ReplyReturn != null || scene.Interventions.Count != 0 ||
                scene.ViewpointId == "source-narrator" || PovChoices.IsPicker(book,scene))
                throw new BookValidationException($"'{scene.Id}' needs a playable character passage in format 33.");

            bool Prior(string? id,int index) => id != null && scenes.TryGetValue(id,out var prior) &&
                prior.HistoryScope == scene.HistoryScope && prior.ViewpointId == scene.ViewpointId &&
                prior.Chapter < scene.Chapter && prior.Perspectives != null &&
                index >= 0 && index < prior.Perspectives.Count;

            var spans = new Dictionary<(string Topic,string Lane,string? Peer),List<(int Start,int End)>>();
            foreach (var entry in scene.Perspectives)
            {
                if (entry == null || !PerspectiveEvidence.Valid(entry.Kind,entry.Topic,entry.Quote) ||
                    !LiteraryCue.Anchored(scene.Passage,entry.Quote) ||
                    PerspectiveEvidence.Directed(entry.Kind) != (entry.TowardId != null) ||
                    entry.TowardId is { } peer && (peer == scene.ViewpointId ||
                        !scene.People.Any(p => p.Id == peer && !p.Masked && !string.IsNullOrWhiteSpace(p.Name)) ||
                        scene.World?.Reality?.Identities.Any(i => i.ObserverId == scene.ViewpointId &&
                            i.SubjectId == peer && i.Mode != "recognized") == true) ||
                    (entry.EarlierSceneId == null) != (entry.EarlierIndex == null) ||
                    entry.EarlierIndex is int index && !Prior(entry.EarlierSceneId,index))
                    throw new BookValidationException($"'{scene.Id}' has unsupported or misattributed viewpoint evidence.");
                var key = (StoryEngine.MatchText(entry.Topic),PerspectiveEvidence.Lane(entry.Kind),entry.TowardId);
                if (!spans.TryGetValue(key,out var ranges)) spans.Add(key,ranges=[]);
                var start = scene.Passage.IndexOf(entry.Quote,StringComparison.Ordinal);
                int end = start+entry.Quote.Length;
                if (ranges.Any(r => r.Start < end && r.End > start))
                    throw new BookValidationException($"'{scene.Id}' has conflicting readings of the same words.");
                ranges.Add((start,end));
            }
            foreach (var action in scene.Actions)
                if (action.PerspectiveRequires is { } required && !Prior(required.SceneId,required.Index))
                    throw new BookValidationException($"'{action.Id}' requires earlier evidence on this character's route.");
        }
    }
}
