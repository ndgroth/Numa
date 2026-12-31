namespace Numa.Core;

// Use the actual, eligible edition links. The reader can stop over the evidence
// without executing the transition or acquiring its knowledge and consequences.
internal static class EncounterMemory
{
    internal static bool IsReflection(StoryAction action) => action.IsEncounterDecision;

    private static bool Usable(Scene scene, Reading state, StoryAction action) =>
        !ReadingConcepts.Denied(scene, state, action) && Embodiment.Eligible(scene, state, action);

    internal static bool Visible(BookEdition book, Scene scene, Reading state, StoryAction action, EncounterIndex.Link link) =>
        !state.Facts.Contains(link.Knowledge) && !state.Facts.Contains(link.Cue) && Usable(scene, state, action) &&
        VisibleDetail(book, scene, state, link.Detail);

    private static bool VisibleDetail(BookEdition book, Scene scene, Reading state, string detail) =>
        EncounterIndex.Cited(SceneContinuity.Passage(scene, state), detail) &&
        PassageSafety.Allows(book, scene, state, detail);

    // Some editions have no separate continuation. Preserve the actual eligible
    // link, including its cost and effects, even when it closes the character's route.
    internal static void KeepSoleExit(BookEdition book, Scene scene, Reading state, List<StoryAction> available)
    {
        if (!ReaderIntentions.Available(scene, state)) return;
        var exit = -1;
        for (var i = 0; i < available.Count; i++)
        {
            var action = available[i];
            if (action.To is not { } to || to == scene.Id || book.FindScene(to) is not { } next ||
                next.ViewpointId != scene.ViewpointId || next.HistoryScope != scene.HistoryScope) continue;
            if (exit >= 0 || !ReadingControls.Memory(action)) return;
            exit = i;
        }
        if (exit < 0) return;
        var link = available[exit];
        if (!scene.Actions.Contains(link) || EncounterIndex.CitedKnowledge(book, scene, link) is not { } fact ||
            !VisibleDetail(book, scene, state, fact.Label)) return;
        var label = KeepLabel(StoryEnvironment.French(book));
        if (!available.Any(a => a.Label == label)) available[exit] = link.ForEncounter(label);
    }

    internal static string KeepLabel(bool french, bool question = false, bool quoted = false) =>
        french ? "Garder ce souvenir et continuer" :
        question ? "Remember the question and continue" :
        quoted ? "Keep the exact words in mind and continue" : "Keep this detail in mind and continue";

    internal static bool Consider(BookEdition book, Scene scene, Reading state, StoryAction action,
        List<StoryAction> available, EncounterIndex.Link link)
    {
        if (!link.Paired) return false;
        // A pause may accompany a real alternative with the same destination.
        // Never suggest that it bypasses a time cost, a gate, or another effect.
        bool Bypass(StoryAction a) => a != action && a.To == action.To &&
            (ReadingControls.Continue(a) || a.Quiet) && Usable(scene, state, a) &&
            WorldRules.Duration(scene, a) == WorldRules.Duration(scene, action) &&
            a.EffectiveRemovals.SequenceEqual(action.EffectiveRemovals) &&
            action.Add.Where(f => f != link.Knowledge && f != link.Cue).SequenceEqual(a.Add);
        if (!available.Any(Bypass) ||
            available.Any(a => a != action && !ReadingControls.Utility(a) && scene.Actions.Any(local => local.Id == a.Id) && !Bypass(a)))
            return false;

        var words = link.Detail;
        string? quote = null;
        foreach (var range in SpeechAttribution.QuotationRanges(words))
        {
            quote = words[range];
            break;
        }
        if (quote == null && words.AsSpan().ContainsAny("“”\"«»")) return false;
        var question = quote != null && quote[1..^1].TrimEnd().EndsWith('?');
        var id = "consider-" + action.Id;
        var french = StoryEnvironment.French(book);
        if (state.Turns.LastOrDefault() is { } turn && turn.ActionId == id && turn.FromSceneId == scene.Id)
        {
            var keep = ReadingControls.Memory(action) ? KeepLabel(french, question, quote != null) : action.Label;
            if (!available.Any(a => a != action && a.Label == keep)) available[available.IndexOf(action)] = action.ForEncounter(keep);
            return true;
        }
        var label = french ? question ? "S’arrêter sur la question" : "Revenir sur ce passage" :
            question ? "Pause over the question" : quote != null ? "Consider the exact words" : "Look again at this detail";
        return Offer(book, scene, state, available, id, label, quote ?? words);
    }

    internal static bool Offer(BookEdition book, Scene scene, Reading state, List<StoryAction> available,
        string id, string label, string passage, bool remember = false) =>
        ConsequenceActions.TryOffer(book, scene, state, available, new StoryAction
        {
            Id = id, Label = label, Passage = passage, Quiet = true, RememberPassage = remember
        }.ForEncounter(label));

    // In a short final scene the next action can close the route. Record only
    // what this reader can see here. Do not copy a possibly superseded fact or
    // make an unearned claim about what the character does next.
    internal static void LastMoment(BookEdition book, Scene scene, Reading state, List<StoryAction> available)
    {
        bool Exit(StoryAction a) => a.To != null && (ReadingControls.Continue(a) || a.Quiet) &&
            book.FindScene(a.To) is { Ending: true } end && end.ViewpointId == scene.ViewpointId;
        if (!available.Any(a => Exit(a) && Usable(scene, state, a)) ||
            available.Any(a => !a.IsReaderControl && !ReadingControls.Utility(a) &&
                scene.Actions.Any(local => local.Id == a.Id) && !Exit(a)))
            return;
        var words = SceneContinuity.Passage(scene, state);
        if (words.Length is < 3 or > 320 || state.CharacterMemories.Any(m => m.CharacterId == scene.ViewpointId &&
            m.SceneId == scene.Id && m.Item == words && m.Kind == "observed-detail")) return;
        var french = StoryEnvironment.French(book);
        var label = french ? "Garder ce passage en mémoire" : "Remember this passage";
        Offer(book, scene, state, available, "remember-" + scene.Id, label, words, remember: true);
    }

    internal static void Recall(BookEdition book, Scene scene, Reading state, List<StoryAction> available)
    {
        for (var i = available.Count - 1; i >= 0; i--)
        {
            var action = available[i];
            if (book.Encounters.Callback(scene, action) is not { } link) continue;
            if (!Usable(scene, state, action) || !state.Facts.Contains(link.Knowledge) ||
                !state.Facts.Contains(link.Cue) || action.Passage != link.Detail ||
                !PassageSafety.Allows(book, scene, state, link.Detail, approvedOutcome: link.Detail))
            {
                available.RemoveAt(i);
                continue;
            }
            var label = !ReadingControls.Memory(action) ? action.Label :
                StoryEnvironment.French(book) ? "Revenir sur ce souvenir" :
                link.Chapter > 0 ? $"Recall the moment from chapter {link.Chapter}" : "Revisit the earlier moment";
            if (!available.Any(a => a != action && a.Label == label)) available[i] = action.ForEncounter(label);
        }
    }
}
