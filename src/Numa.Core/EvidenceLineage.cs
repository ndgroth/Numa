namespace Numa.Core;

// The source key stays in the server-side receipt. A listener can have many
// conversational memories of one claim without gaining independent evidence.
public static class EvidenceLineage
{
    internal static string SourceOf(CharacterMemory memory) =>
        memory.EvidenceSource ?? (memory.EventId is { } id
            ? "event/" + id : "speaker/" + (memory.ReportedBy ??
                (memory.Kind == "account-heard" ? memory.SubjectId : memory.CharacterId)));

    public static int IndependentSources(Reading state, string observer, string topic, string text)
    {
        var records = KnowledgeHistory.Evidence(state,observer,topic);
        return KnowledgeHistory.Supporting(state,records).Count(m =>
            StatementMeaning.Equivalent(m.Item,text,m.PaidDaysPerWeek));
    }

    internal static void Validate(BookEdition book)
    {
        void Check(AccountRequirement? guard)
        {
            if (guard?.MinimumSources is int count && (book.FormatVersion < 18 || count is < 1 or > 32))
                throw new BookValidationException("A corroboration guard needs one to 32 independent sources in format 18.");
        }

        foreach (var action in book.Scenes.SelectMany(s => s.Actions).Concat(book.Rules.Select(r => r.Action)))
        {
            if (action.Account?.Source is { } source && (book.FormatVersion < 18 || !MotiveCue.Name(source)))
                throw new BookValidationException($"'{action.Id}' needs a short evidence origin in format 18.");
            Check(action.BeliefRequires);
            foreach (var effect in action.Forecast?.Outcomes ?? []) Check(effect.Belief);
        }
        foreach (var rule in book.EventRules)
        {
            Check(rule.ActorBelieves);
            foreach (var effect in rule.Forecast?.Outcomes ?? []) Check(effect.Belief);
        }
        foreach (var rule in book.Scenes.SelectMany(s => s.World?.Social?.Conversations ?? []))
        {
            Check(rule.Believes);
            if (rule.Answers != null && book.FormatVersion < 18)
                throw new BookValidationException($"'{rule.Key}' needs format 18 for authored answers.");
        }
    }

    // Re-entering the same place is a separate opportunity to observe the
    // behaviour. A named origin can deliberately span more than one visit.
    internal static string AtVisit(Reading state, Scene scene, string actionId)
    {
        int start = state.Turns.FindLastIndex(t => t.SceneId == scene.Id && t.FromSceneId != scene.Id);
        return $"visit/{scene.Id}/{start + 1}/{actionId}";
    }
}
