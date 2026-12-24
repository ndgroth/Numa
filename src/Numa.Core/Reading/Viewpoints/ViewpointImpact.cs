namespace Numa.Core;

// Rank the character's own playable scenes. Following links into the complete
// book would give a brief encounter credit for every chapter after it.
internal sealed class ViewpointImpact
{
    private readonly Dictionary<string, Role> roles = new(StringComparer.Ordinal);
    private readonly HashSet<string> excludedScenarios = new(StringComparer.Ordinal);
    internal IReadOnlyList<(StoryCharacter Person, StoryAction Action)> Openings { get; } = [];

    private readonly record struct Role(int Scenes, int Chapters, int Decisions, int Consequences)
    {
        // Count each scene at most once per signal. A choice with a subsequent
        // effect carries more weight than another scene with local alternatives.
        internal int Score => (Chapters > 0 ? Chapters : Scenes) + Decisions + 2 * Consequences;
        internal bool Substantial => Scenes > 1 || Consequences > 0;
    }

    internal ViewpointImpact(BookEdition book)
    {
        var playable = book.Scenes.Where(s => !s.Ending && s.HistoryScope == null && s.Id != "choose-viewpoint").ToArray();
        var checks = FactChecks(playable);
        foreach (var group in playable.Where(s => s.ViewpointId != "source-narrator" && s.ReplyReturn is null)
                     .GroupBy(s => s.ViewpointId, StringComparer.Ordinal))
            roles[group.Key] = Measure(group, checks);

        if (book.FindScene("choose-viewpoint") is not { } picker) return;
        var authored = PovChoices.ForOpening(book, picker).ToArray();
        var selected = authored.Where(o => o.Person.Id == "source-narrator" ||
            roles.GetValueOrDefault(o.Person.Id).Substantial).ToArray();

        // A short story may consist entirely of individual encounters.
        Openings = selected.Any(o => o.Person.Id != "source-narrator") ? selected : authored;
        foreach (var (person, _) in authored.Except(Openings))
            excludedScenarios.Add("as-" + person.Id);
    }

    // A flag checked only in the scene that sets it (e.g. inspecting
    // something twice) is local. Null denotes checks in multiple scenes.
    private static Dictionary<string, string?> FactChecks(IEnumerable<Scene> playable)
    {
        var checks = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var scene in playable)
        foreach (var action in scene.Actions.Where(IsDecision))
        foreach (var fact in action.Requires.Concat(action.Forbids))
            if (!checks.TryAdd(fact, scene.Id) && checks[fact] != scene.Id) checks[fact] = null;
        return checks;
    }

    private static Role Measure(IGrouping<string, Scene> scenes, Dictionary<string, string?> checks)
    {
        int decisions = 0, consequences = 0;
        foreach (var scene in scenes)
        {
            var actions = scene.Actions.Where(IsDecision).ToArray();
            if (actions.Length > 1) decisions++;
            var branches = actions.Where(a => a.To != null && a.To != scene.Id)
                .Select(a => a.To).Distinct(StringComparer.Ordinal).Skip(1).Any();
            bool CheckedElsewhere(string fact) => checks.TryGetValue(fact, out var other) && other != scene.Id;
            if (branches || actions.Any(a => a.ArcChanges.Count > 0 || a.SituationChanges.Count > 0 ||
                a.Add.Any(CheckedElsewhere) || a.EffectiveRemovals.Any(CheckedElsewhere)))
                consequences++;
        }
        int chapters = scenes.Select(s => s.Chapter).Where(n => n > 0).Distinct().Count();
        return new(scenes.Count(), chapters, decisions, consequences);
    }

    private static bool IsDecision(StoryAction action) => !action.IsReaderControl && !ReadingControls.Utility(action);

    internal int Score(string id) => roles.GetValueOrDefault(id).Score;
    internal bool ExcludesScenario(string scenario) => excludedScenarios.Contains(scenario);
}
