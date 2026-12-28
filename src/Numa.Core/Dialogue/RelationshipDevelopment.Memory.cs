namespace Numa.Core;

internal sealed partial class ResponseIndex
{
    private sealed record ReturnChoice(CharacterResponse Owner, string EventId, RelationshipPath Path);
    private sealed record ObservedMove(int Revision, string EventId, ResponseRecall Recall)
    {
        private string ChoiceId => $"consider-event-{Revision}-{EventId}";

        internal bool Matches(Turn turn) => turn.OfferRevision == Revision && turn.ActionId == ChoiceId &&
            turn.FromSceneId == Recall.SceneId && turn.SceneId == Recall.SceneId &&
            turn.Label == Recall.Label && turn.Passage == Recall.Passage;

        internal StoryAction Choice() => new()
        {
            Id = ChoiceId, Label = Recall.Label, Passage = Recall.Passage, Minutes = Recall.Minutes,
            Quiet = true, RememberPassage = true, RememberedResponse = Revision
        };
    }

    // The branch must contain the winning reply, the chosen initiative
    // and a firsthand observation. Seeing a similar gesture never suffices.
    private IEnumerable<ObservedMove> ObservedMoves(Scene scene, Reading state)
    {
        if (!laterChoices.Contains(scene.Id) || state.SceneId != scene.Id || state.Branch != null ||
            ReadingWorld.Position(state) >= 0 || state.Turns.Count != state.Revision) yield break;
        var after = Math.Max(0, state.Revision - Horizon);
        foreach (var choice in laterChoices[scene.Id])
        {
            var rule = choice.Owner;
            var plan = rule.DevelopmentPlan!;
            var recall = choice.Path.Recall;
            if (state.Minute > int.MaxValue - recall.Minutes || scene.ViewpointId != rule.SubjectId ||
                CharacterReality.Masked(scene, state, rule.ActorId) ||
                !SceneContinuity.Passage(scene, state).Contains(recall.Cue, StringComparison.Ordinal)) continue;
            var occurred = state.Events.TakeLast(Horizon).LastOrDefault(e => e.RuleId == choice.EventId &&
                e.Outcome == EventOutcome.Applied && e.ResolvedRevision <= state.Revision);
            if (occurred is not { EarlierResponse:int source, ResolvedRevision:int n } ||
                source <= after || source > occurred.CauseRevision || n <= source || n > state.Revision ||
                occurred.ResolvedMinute != occurred.DueMinute || occurred.DueMinute > state.Minute ||
                Source(scene, state, rule) != source) continue;
            var recorded = state.Turns[n-1];
            if (recorded.Revision != n || recorded.FromSceneId != plan.SceneId || recorded.SceneId != plan.SceneId ||
                !state.CharacterMemories.TakeLast(Horizon).Any(m => m.Revision == n && m.Kind == "event-observation" &&
                    m.CharacterId == rule.SubjectId && m.SubjectId == rule.ActorId && m.SceneId == plan.SceneId &&
                    m.EventId == choice.EventId && m.Item == choice.Path.Action && m.ObservedAt == occurred.DueMinute &&
                    !m.Confidential && m.ReportedBy == null && KnowledgeHistory.Current(state, m))) continue;
            var evidence = new ObservedMove(n, choice.EventId, recall);
            if (!state.Turns.Skip(n).Any(evidence.Matches)) yield return evidence;
        }
    }

    internal bool MatchesMove(Turn turn, int from, string? eventId = null) =>
        laterChoices[turn.FromSceneId].Any(c => (eventId == null || c.EventId == eventId) &&
            new ObservedMove(from, c.EventId, c.Path.Recall).Matches(turn));
}
