namespace Numa.Core;

public static partial class ProfileTimeline
{
    private sealed partial class Evolution
    {
        private void Decisions(BookEdition book, Reading state, Dictionary<int, Moment> actual)
        {
            var practices = state.DevelopmentHistory.TakeLast(HistoryLimit)
                .Where(e => e.Revision > 0 && e.Revision <= state.Revision && (e.PractisedAt == null || e.PractisedAt <= state.Minute))
                .ToLookup(e => e.Revision);
            var observed = new HashSet<(string Scene, string Label)>();
            var discoveries = state.CharacterMemories.TakeLast(HistoryLimit)
                .Where(m => m.Kind == "observed-detail" && m.CharacterId == m.SubjectId && m.TriggerActionId != null &&
                    m.ReportedBy == null && !m.Confidential && !Attention.Partial(m))
                .ToLookup(m => m.Revision);
            foreach (var (revision, at) in actual)
            {
                var (scene, turn, _) = at;
                var actor = scene.ViewpointId;
                // Private observations fade. Navigation, imposed activity,
                // hypothetical scenes and an unchosen alternative teach nothing.
                if (turn.Participation != null || turn.ReportedSpeech ||
                    turn.Interior != null || PovChoices.IsPicker(book, scene)) continue;
                var action = scene.Actions.Find(a => a.Id == turn.ActionId);
                if (action == null && book.RulesByAction.TryGetValue(turn.ActionId, out var rule) && rule.AppliesTo(scene))
                    action = rule.Action;
                if (action == null && turn.SceneId == scene.Id && turn.Passage.Length > 0 &&
                    (turn.ObservedSurroundings || discoveries[revision].Any(m => m.CharacterId == actor &&
                        m.SceneId == scene.Id && m.TriggerActionId == turn.ActionId &&
                        !(m.ObservedAt > turn.Minute || m.ReceivedAt > turn.Minute) &&
                        scene.DiscoveredUses.Any(use => use.Label == turn.Label && use.Passage == turn.Passage &&
                            (use.Observation ?? use.InferenceEvidence) == m.Item))))
                {
                    if (observed.Add((scene.Id, turn.Label)))
                        Change("attention", 2, 55, "Examined the surroundings.");
                    continue;
                }
                if (action == null || action.IsReaderControl || ReadingControls.Utility(action) ||
                    action.Participation != null || action.ParticipationRequires != null ||
                    !PersonalSignal.Performed(scene, action, turn)) continue;
                var intent = ProfileIntent.ReadLabel(action.Label);
                RecordPractice(at, action, intent);
                if (AssessedDecisions.Contains(revision)) intent = new ProfileIntent();
                void Change(string trait, int delta, int estimate, string reason) =>
                    Add(at, actor, null, trait, delta, estimate, reason);
                if (intent.Verify || action.Inspection != null)
                {
                    Change("attention", 3, 60, "Checked a detail.");
                    Change("carelessness", -2, 35, "Checked before proceeding.");
                }
                else if ((intent.Investigate || intent.Ask || action.Account?.QuestionForm != null) &&
                    !AlreadyChanged("curiosity"))
                    Change("curiosity", 2, 55, "Sought information.");
                if (intent.Persist)
                    Change("determination", 3, 60, "Pursued another attempt.");
                if (intent.Wait)
                    Change("patience", 2, 55, "Chose to wait.");
                if (intent.Reckless)
                    Change("recklessness", 5, 65, "Proceeded despite a stated hazard.");
                else if (intent.Caution)
                    Change("recklessness", -3, 35, "Took a precaution.");
                if (intent.Excess)
                    Change("greed", 4, 65, "Claimed an excessive share.");
                else if (intent.ShareProceeds)
                    Change("greed", -3, 35, "Shared the proceeds.");
                if (intent.Conceal)
                    Change("secrecy", 3, 60, "Withheld a detail.");
                bool cover = action.Account is { Basis: "cover" } account && account.SpeakerId == actor;
                if (cover)
                    Change("honesty", -4, 35, "Gave an authored cover account.");
                switch (intent.Aim)
                {
                    case ProfileIntent.Purpose.Advance:
                        Change("ambition", 2, 55, "Pursued advancement.");
                        break;
                    case ProfileIntent.Purpose.Honour:
                        Change("honour", 3, 60, "Kept a commitment.");
                        break;
                    case ProfileIntent.Purpose.Cheat:
                        Change("honour", -4, 35, "Broke a commitment or cheated.");
                        break;
                    case ProfileIntent.Purpose.Deceive when !cover:
                        Change("honesty", -3, 35, "Chose to mislead someone.");
                        break;
                    case ProfileIntent.Purpose.Regroup:
                        Change("selfControl", 2, 55, "Paused to regain composure.");
                        break;
                }
                if (intent.Reasoning == ProfileIntent.Thought.Improvise)
                    Change("resourcefulness", 2, 55, "Improvised with what was available.");

                foreach (var practice in practices[revision])
                {
                    if (practice.ActorId != actor || practice.SceneId != scene.Id || practice.ActionId != action.Id ||
                        practice.PractisedAt > turn.Minute ||
                        scene.World?.Development?.FirstOrDefault(t => t.Actor(scene) == actor && t.Key == practice.Key)
                            is not { Dependent: false } track ||
                        track.Experiences.FirstOrDefault(e => e.ActionId == action.Id) is not { } step) continue;
                    int previous = practice.AfterInactivity ?? practice.Previous;
                    if (previous == practice.Level || Math.Clamp(previous + step.Delta, 0, 10) != practice.Level) continue;
                    if (track.Kind == "confidence" && !AlreadyChanged("confidence"))
                    {
                        Change("confidence", Math.Sign(step.Delta) * 4, practice.Level * 10, "Confidence changed with practice.");
                        Practised(at, track, practice, "confidence", Math.Sign(step.Delta) * 4);
                    }
                    else if (!intent.Persist && step.Delta > 0 && track.Adaptation != null && !AlreadyChanged("determination"))
                    {
                        Change("determination", 2, 55, "Completed a practice session.");
                        Practised(at, track, practice, "determination", 2);
                    }
                }
                bool AlreadyChanged(string key) =>
                    Changes.GetValueOrDefault(new(actor, null, key, owners.At(actor, null, scene.Chapter)))?
                        .Any(c => c.Revision == revision) == true;
            }
        }
    }
}
