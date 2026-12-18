namespace Numa.Core;

// The observer knows what to look for from the cited passage or earlier
// encounters. They can notice a missing cue without learning what caused it.
public sealed record EventExpectation(string Sense, string Text)
{
    public string? EventId { get; init; }
    public string? Topic { get; init; }
    public string? Words { get; init; }
    public string? SpeakerId { get; init; }
    public string? ItemId { get; init; }
    public int PriorObservations { get; init; }

    internal void Validate(BookEdition book, Scene site, StoryEventRule rule, IReadOnlyDictionary<string, FactDefinition> facts)
    {
        static bool Short(string? value, int limit) => !string.IsNullOrWhiteSpace(value) && value.Length <= limit &&
            value == value.Trim() && !value.Any(char.IsControl);

        if (book.FormatVersion < 15 || rule.PlanId != null || rule.AfterEvent != null || rule.Crossing != null ||
            rule.Recurrence != null || rule.Repetitions != 1 || rule.Delay < 1 ||
            rule.Trigger != null && rule.Trigger.SceneId != site.Id || rule.AlsoTriggeredBy.Any(t => t.SceneId != site.Id) ||
            rule.OnEntry.Any(id => id != site.Id) || !Short(Text, 360) || Text == rule.Intention ||
            !Short(Sense, 40) || PriorObservations is < 0 or > 16)
            throw new BookValidationException($"'{rule.Id}' needs a local format 15 observation with a positive time window.");

        if (new[] { EventId, Topic, Words, ItemId }.Count(x => x != null) != 1 ||
            EventId != null && (!book.EventsById.TryGetValue(EventId, out var expected) ||
                expected.SiteSceneId != site.Id || expected.Expectation != null || expected.Forecast?.WaitMinutes != null ||
                !expected.Discoveries.Any(d => d.SceneId == site.Id && d.Requires is null or { Count: 0 }) ||
                rule.ActorId != site.ViewpointId && expected.ActorId != rule.ActorId &&
                    !expected.Witnesses.Contains(rule.ActorId)) ||
            Topic != null && (!Short(Topic, 80) || Topic == rule.Topic) ||
            SpeakerId != null && (Topic == null && Words == null || Sense != "hearing" || SpeakerId == rule.ActorId ||
                SpeakerId != site.ViewpointId && !site.People.Any(person => person.Id == SpeakerId)) ||
            Words != null && (!Short(Words, 300) || Sense != "hearing") ||
            ItemId != null && (PriorObservations != 0 || Sense != "sight" || !site.InitialPlacements.Any(p => p.Id == ItemId)))
            throw new BookValidationException($"'{rule.Id}' must watch one local event, topic, audible line or placed item.");

        // A private inference may open a response for its observer. Let a
        // subsequent witnessed act carry consequences to somebody else.
        if (rule.LocationIndependent || rule.Witnesses.Count + rule.Discoveries.Count + rule.SituationChanges.Count > 0 ||
            rule.Contest != null || rule.Exchange != null || rule.Fulfils != null || rule.Reactions != null ||
            rule.Hint != null || rule.Opportunity != null ||
            rule.Add.Concat(rule.Remove).Any(id => facts.TryGetValue(id, out var fact) &&
                (fact.Fixture != null || fact.Relationship != null ||
                    (fact.KnownTo.Count == 0 ? rule.ActorId != "protagonist" :
                        fact.KnownTo.Count != 1 || fact.KnownTo[0] != rule.ActorId))))
            throw new BookValidationException($"'{rule.Id}' may change only the observer's own knowledge or experience.");
    }

    internal bool CanBegin(Scene site, Reading state, StoryEventRule rule)
    {
        if (state.SceneId != site.Id ||
            !SceneContinuity.Passage(site, state).Contains(rule.Evidence!, StringComparison.Ordinal)) return false;
        if (PriorObservations == 0) return true;
        return state.CharacterMemories.AsEnumerable().Reverse().Where(memory => Matches(memory, rule) &&
                ReadingConcepts.Remembered(state, memory))
            .Select(memory => memory.Revision).Distinct().Take(PriorObservations).Count() == PriorObservations;
    }

    private bool Matches(CharacterMemory memory, StoryEventRule rule)
    {
        if (memory.CharacterId != rule.ActorId || memory.SceneId != rule.SiteSceneId) return false;
        if (SpeakerId != null && (memory.ReportedBy ?? memory.SubjectId) != SpeakerId) return false;
        if (EventId != null) return memory.Kind == "event-observation" && memory.EventId == EventId;
        if (Words != null) return memory.Kind is "heard-from" or "overheard-speech" && memory.Item == Words;
        return Topic != null && memory.Topic == Topic &&
            memory.Kind is "account-heard" or "account-correction" or "heard-from" or "overheard-speech" or "event-observation";
    }

    internal bool CanObserve(BookEdition book, Reading state, StoryEventRule rule)
    {
        var site = book.ScenesById[rule.SiteSceneId].At(state);
        if (!WorldRules.CanSense(site, rule.ActorId, Sense)) return false;
        if (rule.ActorId == site.ViewpointId)
            return state.SceneId == site.Id && PassageSafety.Allows(book, site, state, Text);
        if (book.ScenesById[state.SceneId].ViewpointId == rule.ActorId && state.SceneId != site.Id) return false;
        var participant = site.People.Find(p => p.Id == rule.ActorId);
        return participant != null && (Sense != "sight" || participant.ObservesActions) &&
            (Sense != "hearing" || participant.HearsSpeech);
    }

    internal bool Missing(Scene site, Reading state, StoryEventRule rule, StoryOccurrence watch,
        List<StoryOccurrence> history, List<CharacterMemory> memories, int initialMemoryCount)
    {
        if (ItemId != null)
        {
            var surface = site.InitialPlacements.Single(p => p.Id == ItemId).Surface;
            return !IncidentalActions.PlacedHere(site, state).Any(item => item.SourceId == ItemId &&
                item.Placement is { Preposition: "on" } placed &&
                placed.Surface.Equals(surface, StringComparison.OrdinalIgnoreCase));
        }
        if (EventId != null)
            return !history.Exists(e => e.RuleId == EventId && e.Outcome == EventOutcome.Applied &&
                e.ResolvedRevision > watch.CauseRevision && e.ResolvedMinute <= watch.DueMinute);

        // A single wait can span many events. Memories appended by the queue
        // so far are on time, even when the end of this turn is much later.
        for (int i = memories.Count - 1; i >= 0; i--)
        {
            var memory = memories[i];
            if (memory.Revision <= watch.CauseRevision) break;
            if ((i >= initialMemoryCount || memory.Revision < state.Revision || state.Minute <= watch.DueMinute) &&
                Matches(memory, rule)) return false;
        }
        return true;
    }
}
