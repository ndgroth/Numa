namespace Numa.Core;

internal static partial class BookValidator
{
    // One explicit intervention enters a history. A location match, a choice
    // from another branch or a chapter jump cannot stand in for that decision.
    private static void ValidateHistoryScopes(BookEdition book, IReadOnlyDictionary<string,Scene> scenes)
    {
        if (!book.Scenes.Any(s => s.HistoryScope != null)) return;
        if (book.FormatVersion < BookEdition.HistoryFormat || scenes[book.StartScene].HistoryScope != null ||
            book.Scenarios.Any(s => scenes[s.Scene].HistoryScope != null))
            throw new BookValidationException("Alternative histories require format 30 and must be entered during play.");

        var origins = new Dictionary<string,Scene>(StringComparer.Ordinal);
        void Transition(Scene from, string? to, bool mayCommit)
        {
            if (to == null) return;
            var target = scenes[to];
            if (from.HistoryScope == null && target.HistoryScope == null) return;
            if (target.HistoryScope == null || from.ViewpointId != target.ViewpointId || target.Chapter < from.Chapter)
                throw new BookValidationException($"'{from.Id}' cannot leave its alternative history or reverse time.");
            if (from.HistoryScope == target.HistoryScope) return;
            if (from.HistoryScope != null || !mayCommit || !origins.TryAdd(target.HistoryScope,from))
                throw new BookValidationException($"'{from.Id}' has an invalid transition into an alternative history.");
        }

        foreach (var scene in book.Scenes)
        {
            if (scene.HistoryScope is { } scope)
            {
                Identifier(scope, $"{scene.Id}.historyScope");
                if (scene.ViewpointId=="source-narrator" || scene.ReplyReturn!=null || scene.SourceEntryOffset!=null)
                    throw new BookValidationException($"'{scene.Id}' cannot combine an alternative history with a source opening.");
            }
            foreach (var action in scene.Actions)
            {
                Transition(scene,action.To,mayCommit:true);
                Transition(scene,action.Inspection?.FoundTo,mayCommit:false);
            }
        }
        foreach (var rule in book.Rules)
        {
            if (rule.Action.To is not { } to) continue;
            if (rule.Scenes.Count == 0)
            {
                if (scenes[to].HistoryScope != null)
                    throw new BookValidationException("A general rule cannot enter an alternative history.");
                continue;
            }
            foreach (var id in rule.Scenes)
            {
                var scene = scenes[id];
                if (!rule.AppliesTo(scene)) continue;
                Transition(scene,to,mayCommit:false);
            }
        }
        foreach (var scene in book.Scenes)
        {
            if (scene.HistoryScope is not { } scope) continue;
            if (!origins.TryGetValue(scope,out var origin) || scene.ViewpointId!=origin.ViewpointId)
                throw new BookValidationException($"'{scene.Id}' requires one intervention by the same viewpoint.");
            scene.HistoryOrigin=origin;
        }
    }
}
