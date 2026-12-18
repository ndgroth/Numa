namespace Numa.Core;

// This is a private reading of an already chosen action. A prediction describes
// the actor's expectation at that time, never an effective change of state.
public sealed record EpisodeIntent(string Purpose, string Evidence)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Importance { get; init; }
    public string? Expectation { get; init; }
}

public sealed record RememberedEpisode(int Revision, int Started, int Ended, string Place, string Action,
    string? Purpose, string? Expectation, string Outcome, IReadOnlyList<string> Consequences, IReadOnlyList<string> Audience)
{
    public bool Faint { get; init; }

    internal string Describe(bool french)
    {
        if (Faint) return (french ? "Souvenir vague · " : "Faint recollection · ") + Place + " · " + Action;
        var interval = Started == Ended ? $"{Started}" : $"{Started}–{Ended}";
        var lines = new List<string> { $"{Place} · {interval} min · {Action}" };
        if (Purpose != null && Purpose != Action)
            lines.Add((french ? "But · " : "Purpose · ") + Purpose);
        if (Expectation != null)
            lines.Add((french ? "Attente · " : "Expected · ") + Expectation);
        lines.Add(Outcome);
        if (Audience.Count > 0) lines.Add((french ? "Témoins · " : "Witnesses · ") + string.Join(", ", Audience));
        lines.AddRange(Consequences);
        return string.Join("\n", lines);
    }
}

public static class EpisodeMemory
{
    internal static void Validate(BookEdition book)
    {
        static bool Short(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 240 &&
            text == text.Trim() && !text.Any(char.IsControl);
        if (book.Rules.Any(r => r.Action.Episode != null))
            throw new BookValidationException("A personal motive must belong to a local character choice.");
        foreach (var scene in book.Scenes)
        foreach (var action in scene.Actions)
        {
            if (action.Episode is not { } intent) continue;
            if (book.FormatVersion < 16 || scene.Interventions.Count != 0 ||
                intent.Importance != null && (book.FormatVersion < 17 || intent.Importance is < 0 or > 3) ||
                scene.ViewpointId == "source-narrator" || scene.Id == "choose-viewpoint" ||
                !Short(intent.Purpose) || intent.Expectation != null && !Short(intent.Expectation) ||
                !Short(intent.Evidence) || intent.Evidence.Length < 3 ||
                !scene.Passage.Contains(intent.Evidence, StringComparison.Ordinal) &&
                !action.Label.Contains(intent.Evidence, StringComparison.Ordinal) &&
                !action.Passage.Contains(intent.Evidence, StringComparison.Ordinal))
                throw new BookValidationException($"'{scene.Id}.{action.Id}' needs a cited motive in format 16.");
        }
    }

    private sealed record Entry(Turn Turn, Scene Origin, StoryAction Choice, FactDefinition[] Visible, int Score, int Strength);

    // Reconstruct from the branch journal instead of keeping a second, mutable
    // history. This also covers turns saved before episodes were introduced.
    public static IReadOnlyList<RememberedEpisode> Find(BookEdition book, Reading state, string subject) =>
        Match(book, state, CharacterRecall.SignificantWords(subject).Take(48).ToHashSet(StringComparer.Ordinal)).Episodes;

    internal static (int Score, IReadOnlyList<RememberedEpisode> Episodes) Match(
        BookEdition book, Reading state, HashSet<string> terms, MemorySalience? salience = null)
    {
        if (terms.Count == 0 || state.BookId != book.Id || state.Edition != book.Edition ||
            book.FindScene(state.SceneId)?.At(state) is not { } scene || !ReaderIntentions.Available(scene, state))
            return (0, []);
        var viewer = scene.ViewpointId;
        salience ??= new MemorySalience(state, viewer, book.Calendar?.MinutesPerDay ?? 1440);
        var entries = new List<Entry>();
        var recentTopics = new Dictionary<string, int>(StringComparer.Ordinal);
        var recentActions = new Dictionary<(string,string), int>();
        var lost = state.Concepts.Count == 0 ? null : state.CharacterMemories
            .Where(m => m.CharacterId == viewer && !ReadingConcepts.Remembered(state, m))
            .Select(m => m.Revision).ToHashSet();
        // Walk references in reverse so a subsequent encounter can cue an
        // earlier one. Idle time contributes elapsed minutes even in old saves.
        for (int i = state.Turns.Count - 1; i >= 0; i--)
        {
            var turn = state.Turns[i];
            if (turn.ActionId is "wait-in-place" or "reader:instruction" or CharacterRecall.ActionId ||
                turn.Revision < 1 || turn.Revision > state.Revision ||
                book.FindScene(turn.FromSceneId) is not { Interventions.Count: 0 } origin ||
                origin.ViewpointId != viewer || origin.Id == "choose-viewpoint" ||
                book.FindScene(turn.SceneId)?.ViewpointId != viewer) continue;
            var id = ActionTiming.SelectedActionId(turn);
            var choice = origin.Actions.Find(a => a.Id == id) ?? book.Rules
                .FirstOrDefault(r => r.Action.Id == id && r.AppliesTo(origin))?.Action;
            if (choice == null || choice.Label != turn.Label || choice.Account is { SpeakerId: var speaker } && speaker != viewer ||
                (ActionTiming.WasInterrupted(turn) ? choice.Timing?.Interrupted : choice.Passage) != turn.Passage) continue;
            if (lost?.Contains(turn.Revision) == true) continue;
            var key = (turn.FromSceneId, turn.ActionId);
            int reminder = recentActions.GetValueOrDefault(key);
            recentActions.TryAdd(key, turn.Minute);
            if (turn.Topic != null)
            {
                reminder = Math.Max(reminder,recentTopics.GetValueOrDefault(turn.Topic));
                recentTopics.TryAdd(turn.Topic,turn.Minute);
            }
            int importance = choice.Episode?.Importance ??
                (choice.Document != null || choice.Account != null || choice.Add.Count > 0 ||
                 choice.SituationChanges.Count > 0 || choice.Episode != null ? 2 : choice.Quiet ? 0 : 1);
            int strength = salience.Strength(turn.Revision, importance, reminder);
            if (strength <= 0) continue;
            var changes = ActionTiming.WasInterrupted(turn) ? [] : choice.Add
                .Select(key => book.FactsById.GetValueOrDefault(key)).OfType<FactDefinition>()
                .Where(f => FactVisibility.ForViewpoint(f, origin) && FactVisibility.ForViewpoint(f, scene))
                .Take(8).ToArray();
            var cues = string.Join(" ", changes.Select(f => f.Label).Prepend(turn.Label)
                .Append(choice.Episode?.Purpose).Append(choice.Episode?.Expectation));
            var matches = CharacterRecall.SignificantWords(cues).Intersect(terms).Count();
            entries.Add(new(turn, origin, choice, changes, matches, strength));
        }
        entries.Reverse();

        bool Safe(string text) => PassageSafety.Allows(book, scene, state, text);
        bool Available(Entry entry) => Safe(entry.Turn.Label) && Safe(entry.Origin.Location) &&
            entry.Turn.Passage.Length is > 0 and <= 1000 && Safe(entry.Turn.Passage);
        var best = entries.Where(e => e.Score > 0).OrderByDescending(e => e.Score)
            .ThenByDescending(e => e.Strength).ThenByDescending(e => e.Turn.Revision).Take(12).FirstOrDefault(Available);
        if (best == null) return (0, []);

        // Follow a real dependency (for example a private copy and its later
        // delivery), never a shared noun or a possible, unchosen destination.
        bool Linked(Entry earlier, Entry later) =>
            !ActionTiming.WasInterrupted(earlier.Turn) && (
                earlier.Visible.Any(f => f.Kind == "item" && later.Choice.Requires.Contains(f.Id)) ||
                earlier.Choice.Document is { } document && later.Choice.Document is { } follow &&
                    (document.Id == follow.SourceId || document.Id == follow.Id) ||
                earlier.Choice.Message is { } message && later.Choice.Message is { } next &&
                    (message.Id == next.SourceId || message.Id == next.Id));
        var selected = new List<Entry> { best };
        var cause = entries.LastOrDefault(e => e.Turn.Revision < best.Turn.Revision && Linked(e, best) && Available(e));
        if (cause != null) selected.Insert(0, cause);
        foreach (var entry in entries.Where(e => e.Turn.Revision > best.Turn.Revision))
        {
            if (selected.Count == 4) break;
            if (selected.Any(prior => Linked(prior, entry)) && Available(entry)) selected.Add(entry);
        }
        return (best.Score, selected.Select(entry => Describe(book, state, entry, Safe)).ToArray());
    }

    private static RememberedEpisode Describe(BookEdition book, Reading state, Entry entry, Func<string,bool> safe)
    {
        var (turn, origin, action, changes, _, _) = entry;
        var start = turn.Revision > 1 ? state.Turns[turn.Revision - 2].Minute :
            book.Scenarios.Find(s => s.Id == state.ScenarioId)?.StartMinute ?? 0;
        if (entry.Strength <= 3)
            return new(turn.Revision, start, turn.Minute, origin.Location, turn.Label, null, null, "", [], []) { Faint = true };
        var intent = action.Episode;
        var instruction = state.Directives.FindLast(d => d.Revision == turn.Revision && d.ActorId == origin.ViewpointId &&
            d.Kind is "fulfilled" or "performed" && d.Reference != null);
        var purpose = intent?.Purpose ?? (instruction == null ? null : state.Directives
            .FindLast(d => d.Revision == instruction.Reference && d.ActorId == origin.ViewpointId)?.Text);
        var outcome = changes.Select(f => f.Label).Where(safe).Distinct().Take(3).ToList();
        foreach (var update in state.SituationHistory.Where(change => change.Revision == turn.Revision &&
            change.Cause == SituationCause.Action && change.SourceId == action.Id &&
            change.KnownTo.Contains(origin.ViewpointId) && change.Value != null).Take(3))
        {
            if (book.SituationsById.TryGetValue(update.SituationId, out var measure) && measure.ShowValue &&
                safe(measure.Label)) outcome.Add($"{measure.Label} · {update.Value} {measure.Unit}".TrimEnd());
        }
        // A report gives its sender an identified recipient. Other witnesses
        // require an actual receipt and joint, visible attendance. Private
        // listening, off-site work and another role's knowledge stay private.
        var audience = new HashSet<string>(StringComparer.Ordinal);
        if (action.Document is { RecipientId: { } recipient } && !ActionTiming.WasInterrupted(turn) &&
            book.CastById?.TryGetValue(recipient, out var contact) == true)
        {
            var spokenName = contact.Aliases.Prepend(contact.Name)
                .FirstOrDefault(name => turn.Label.Contains(name, StringComparison.Ordinal));
            if (spokenName != null) audience.Add(spokenName);
        }
        foreach (var m in state.CharacterMemories.Where(m => m.Revision == turn.Revision && m.SceneId == origin.Id))
        {
            if (m.CharacterId == origin.ViewpointId && m.Kind == "said-to" && m.SubjectName != null)
                audience.Add(m.SubjectName);
            if (m.CharacterId == origin.ViewpointId && m.AddressedTo != null && origin.World?.Reality == null)
                foreach (var id in m.AddressedTo)
                    if (origin.People.Find(p => p.Id == id)?.Name is { Length: > 0 } name) audience.Add(name);
            if (m.Kind == "witnessed-action" && m.SubjectId == origin.ViewpointId &&
                m.Item == action.WitnessSummary && WorldRules.CanSense(origin, origin.ViewpointId, "sight") &&
                origin.World?.Reality == null && origin.People.Find(p => p.Id == m.CharacterId) is { Name.Length: > 0 } witness &&
                origin.Passage.Contains(witness.Name, StringComparison.Ordinal))
                audience.Add(witness.Name);
        }
        return new(turn.Revision, start, turn.Minute, origin.Location, turn.Label,
            purpose != null && safe(purpose) ? purpose : null,
            intent?.Expectation is { } expected && safe(expected) ? expected : null, turn.Passage, outcome,
            audience.Where(safe).Take(4).ToArray());
    }
}
