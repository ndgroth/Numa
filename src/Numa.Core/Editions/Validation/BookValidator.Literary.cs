namespace Numa.Core;

internal static partial class BookValidator
{
    private static void ValidateLiteraryLinks(BookEdition book,IReadOnlyDictionary<string,Scene> scenes)
    {
        int count = 0;
        var endpoints = new HashSet<(string Scene,int Cue)>();
        foreach (var scene in book.Scenes)
        {
            if (scene.LiteraryCues is not { Count: <= LiteraryCue.SceneLimit } ||
                scene.LiteraryLinks is not { Count: <= LiteraryLink.SceneLimit })
                throw new BookValidationException($"Invalid literary evidence list in '{scene.Id}'.");
            if (scene.LiteraryCues.Count == 0 && scene.LiteraryLinks.Count == 0) continue;
            if (book.FormatVersion < BookEdition.LiteraryFormat || scene.Ending ||
                scene.ReplyReturn != null || scene.Chapter < 1 || PovChoices.IsPicker(book,scene))
                throw new BookValidationException($"Literary evidence in '{scene.Id}' requires a playable format 31 passage.");

            var quotes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cue in scene.LiteraryCues)
                if (cue is not { Importance: >= 1 and <= 3 } || !LiteraryCue.SupportedKind(cue.Kind) ||
                    !LiteraryCue.Anchored(scene.Passage,cue.Quote) || !quotes.Add(cue.Quote))
                    throw new BookValidationException($"'{scene.Id}' requires distinct, unambiguous literary citations.");

            var pairs = new HashSet<(string,int,int)>();
            foreach (var link in scene.LiteraryLinks)
            {
                if (++count > LiteraryLink.BookLimit || link?.EarlierSceneId == null ||
                    !scenes.TryGetValue(link.EarlierSceneId,out var earlier) ||
                    earlier.ViewpointId != scene.ViewpointId || earlier.HistoryScope != scene.HistoryScope ||
                    earlier.Chapter >= scene.Chapter || earlier.LiteraryCues == null ||
                    link.EarlierCue < 0 || link.EarlierCue >= earlier.LiteraryCues.Count ||
                    link.CurrentCue < 0 || link.CurrentCue >= scene.LiteraryCues.Count ||
                    !LiteraryLink.SupportedRelation(link.Relation) ||
                    !pairs.Add((earlier.Id,link.EarlierCue,link.CurrentCue)))
                    throw new BookValidationException($"'{scene.Id}' requires a unique link to earlier evidence on this route.");
                if (link.Behavior is { } behavior &&
                    (book.FormatVersion < BookEdition.BehaviorFormat ||
                     earlier.LiteraryCues[link.EarlierCue] is not { } origin ||
                     !behavior.SupportedBy(origin.Quote,scene.LiteraryCues[link.CurrentCue].Quote)))
                    throw new BookValidationException($"'{scene.Id}' requires a format 32 explanation grounded in both passages.");
                endpoints.Add((earlier.Id,link.EarlierCue));
                endpoints.Add((scene.Id,link.CurrentCue));
            }
        }
        if (book.FormatVersion < BookEdition.LiteraryFormat) return;
        foreach (var scene in book.Scenes)
        for (int i = 0; i < scene.LiteraryCues.Count; i++)
            if (scene.LiteraryCues[i].Importance == 1 && !endpoints.Contains((scene.Id,i)))
                throw new BookValidationException($"'{scene.Id}' has a local detail without a literary link.");
    }
}
