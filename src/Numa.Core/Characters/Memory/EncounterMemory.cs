namespace Numa.Core;

// Older cast routes pair a plain continuation with a memory link to the
// same place. A pause can reveal that decision without awarding either fact.
internal static class EncounterMemory
{
    internal static bool IsReflection(StoryAction action) => action.IsEncounterDecision ||
        action.Id.StartsWith("consider-role.cast-", StringComparison.Ordinal);

    private static bool PublicDetail(BookEdition book, Scene scene, string key, string words) =>
        book.FactsById.TryGetValue(key + ".knowledge", out var fact) &&
        fact.Kind == "knowledge" && fact.Label == words && FactVisibility.ForViewpoint(fact, scene);

    private static bool Usable(Scene scene, Reading state, StoryAction action) =>
        !ReadingConcepts.Denied(scene, state, action) && Embodiment.Eligible(scene, state, action);

    private static bool Callback(StoryAction action, string key) =>
        action.Id == key + ".recall" && action.To == null && ReadingControls.Memory(action) &&
        action.Requires is [var required] && required == key + ".consequence" &&
        action.Remove is [var removed] && removed == required && action.Add.Count == 0;

    internal static void Consider(BookEdition book, Scene scene, Reading state, StoryAction link,
        List<StoryAction> available)
    {
        var knowledge = link.Id + ".knowledge";
        var consequence = link.Id + ".consequence";
        if (!ReadingControls.Memory(link) || scene.Actions.Any(a => !ReadingControls.Utility(a)) ||
            !Usable(scene, state, link) || state.Facts.Contains(knowledge) || state.Facts.Contains(consequence) ||
            !link.Add.Contains(consequence) || link.To == scene.Id || link.To == null ||
            book.FindScene(link.To) is not { Ending: false } next || next.ViewpointId != scene.ViewpointId ||
            !available.Any(a => ReadingControls.Continue(a) && a.To == link.To && Usable(scene, state, a) &&
                WorldRules.Duration(scene, a) == WorldRules.Duration(scene, link) && a.Remove.SequenceEqual(link.Remove) &&
                link.Add.Where(f => f != knowledge && f != consequence).SequenceEqual(a.Add))) return;

        var words = SceneContinuity.Passage(scene, state);
        if (words.Length is < 3 or > 320 || words != scene.Passage || !PublicDetail(book, scene, link.Id, words) ||
            !PassageSafety.Allows(book, scene, state, words) ||
            !next.Actions.Any(a => Callback(a, link.Id) && a.Passage == words)) return;

        string? quote = null;
        foreach (var range in SpeechAttribution.QuotationRanges(words))
        {
            quote = words[range];
            break;
        }
        // An unmatched quotation mark is common at the boundary of an
        // excerpt. Never complete it, infer a speaker or invent a reply.
        if (quote == null && words.AsSpan().ContainsAny("“”\"«»")) return;
        var question = quote != null && quote[1..^1].TrimEnd().EndsWith('?');
        var id = "consider-" + link.Id;
        if (state.Turns.LastOrDefault() is { } turn && turn.ActionId == id && turn.FromSceneId == scene.Id)
        {
            var keep = question ? "Remember the question and continue" :
                quote != null ? "Keep the exact words in mind and continue" : "Keep this detail in mind and continue";
            if (!available.Any(a => a.Label == keep)) available[available.IndexOf(link)] = link.ForEncounter(keep);
            return;
        }
        var label = question ? "Pause over the question" :
            quote != null ? "Consider the exact words" : "Look again at this detail";
        if (available.Any(a => a.Id == id || a.Label == label) || scene.Actions.Any(a => a.Id == id)) return;
        available.Add(new StoryAction { Id = id, Label = label, Passage = quote ?? words, Quiet = true });
    }

    // Surface the original, still eligible callback. Its removal consumes
    // the invitation once while leaving the character's knowledge intact.
    internal static void Recall(BookEdition book, Scene scene, Reading state, List<StoryAction> available)
    {
        for (int i = 0; i < available.Count; i++)
        {
            var action = available[i];
            if (!action.Id.StartsWith("role.cast-", StringComparison.Ordinal) ||
                !action.Id.EndsWith(".recall", StringComparison.Ordinal)) continue;
            var key = action.Id[..^".recall".Length];
            if (!Callback(action, key) || !Usable(scene, state, action) ||
                !state.Facts.Contains(key + ".knowledge") || !PublicDetail(book, scene, key, action.Passage)) continue;
            var separator = key.LastIndexOf(".choice.", StringComparison.Ordinal);
            if (separator <= 0 || book.FindScene(key[..separator]) is not { } origin ||
                origin.ViewpointId != scene.ViewpointId || origin.Passage != action.Passage ||
                !origin.Actions.Any(a => a.Id == key &&
                    ReadingControls.Memory(a) && a.To == scene.Id && a.Add.Contains(key + ".consequence") &&
                    a.Add.Contains(key + ".knowledge"))) continue;
            // The identical earlier passage is already public to this viewpoint.
            // A word in it can also occur in another character's private facts.
            if (!PassageSafety.Allows(book, scene, state, action.Passage, approvedOutcome: origin.Passage)) continue;
            var label = origin.Chapter > 0 ? $"Recall the moment from chapter {origin.Chapter}" : "Revisit the earlier moment";
            if (!available.Any(a => a.Label == label)) available[i] = action.ForEncounter(label);
        }
    }
}
