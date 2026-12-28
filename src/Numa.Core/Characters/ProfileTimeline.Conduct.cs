namespace Numa.Core;

// Samples contain only the selected, delivered words. No names derived from
// private profiles, future text, action alternatives or authored assessments.
public sealed record ConductSample(string Actor, string? Target, string Passage, bool Public);
public sealed record ConductCue(string Trait, int Value, int Confidence, string Evidence);
public sealed record ConductAssessment(string ActorId, string? TargetId, string Kind, IReadOnlyList<ConductCue>? Cues);
public sealed record ProfileAssessment(int Revision, int Chapter, string ActorId, string? TargetId,
    string Kind, string Status, IReadOnlyList<ConductCue> Cues);

public static partial class ProfileTimeline
{
    internal sealed record ConductInput(string ActorId, string? TargetId, string Kind, ConductSample Sample);

    public static bool ValidConduct(ConductSample sample, IReadOnlyList<ConductCue>? items)
    {
        if (sample is not { Actor.Length: > 0 and <= 120, Passage.Length: >= 4 and <= 1200 } ||
            string.IsNullOrWhiteSpace(sample.Actor) || sample.Target is { Length: 0 or > 120 } ||
            sample.Actor == sample.Target || items is not { Count: <= 3 }) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item is not { Value: >= 0 and <= 100, Confidence: >= 1 and <= 100,
                    Trait.Length: > 0, Evidence.Length: >= 4 and <= 180 } ||
                ProfileCharacteristic.Find(item.Trait) is not { } trait || trait.Key != ProfileCharacteristic.CatalogKey(item.Trait) ||
                !seen.Add(trait.Key) || !item.Evidence.Any(char.IsLetterOrDigit) ||
                item.Evidence.Any(char.IsControl) || !Narration(sample.Passage, item.Evidence) ||
                sample.Public && trait.RequiresExplicitEvidence ||
                ConflictingAttribution(sample, item.Evidence) ||
                trait.Directed && (sample.Target == null || !Names(item.Evidence, sample.Target))) return false;
        }
        return true;
    }

    // The model's performer field cannot overrule the text. A sentence
    // led by the other named participant is ambiguous (including passive
    // voice), so do not award the actor credit on that sentence alone.
    private static bool ConflictingAttribution(ConductSample sample, string evidence)
    {
        if (sample.Target is not { Length: > 0 } target) return false;
        var text = evidence.TrimStart();
        return text.StartsWith(target, StringComparison.OrdinalIgnoreCase) && text.Length > target.Length &&
            !char.IsLetterOrDigit(text[target.Length]) && Names(text, sample.Actor);
    }

    private static bool Narration(string text, string citation)
    {
        int start = text.IndexOf(citation, StringComparison.Ordinal);
        return start >= 0 && !SpeechAttribution.QuotationRanges(text)
            .Any(r => r.Start.Value < start + citation.Length && r.End.Value > start);
    }

    private static bool Names(string text, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        for (int i = 0; i < text.Length; i++)
        {
            i = text.IndexOf(name, i, StringComparison.Ordinal);
            if (i < 0) break;
            if ((i == 0 || !char.IsLetterOrDigit(text[i - 1])) &&
                (i + name.Length == text.Length || !char.IsLetterOrDigit(text[i + name.Length]))) return true;
        }
        return false;
    }

    public static IReadOnlyList<ProfileAssessment> RecentAssessments(BookEdition book, Reading state) =>
        state.BookId == book.Id && state.Edition == book.Edition && book.FindScene(state.SceneId) is { } here
            ? Experiences(book, state, here).Assessments.OrderByDescending(a => a.Revision).Take(8).ToArray() : [];

    internal static ConductInput? ConductFor(BookEdition book, Reading state) =>
        state.BookId == book.Id && state.Edition == book.Edition && book.FindScene(state.SceneId) is { } here
            ? Experiences(book, state, here).LastConduct : null;

    private sealed partial class Evolution
    {
        internal readonly List<ProfileAssessment> Assessments = [];
        internal ConductInput? LastConduct { get; private set; }

        private void Assess(Moment at, string actor, string? target, string kind, IReadOnlyList<ConductCue>? cues)
        {
            if (owners.At(actor, target, at.Scene.Chapter) != owners.At(actor, target, chapter)) return;
            Assessments.Add(new(at.Turn.Revision, at.Scene.Chapter, actor, target, kind,
                cues == null ? "unavailable" : cues.Count == 0 ? "insufficient" : "rated", cues ?? []));
        }

        // Recreate the authorized sample on reload, including the audience.
        // An unsupported receipt never becomes a second way to supply scores.
        private void Conduct(BookEdition book, Reading state, Dictionary<int, Moment> actual,
            CharacterMemory[] memories, Func<Moment, string, string, bool> known)
        {
            var witnesses = memories.Where(m => m.Kind is "witnessed-action" or "heard-action" or
                "observed-signal" or "sent-signal").ToLookup(m => m.Revision);
            foreach (var (revision, at) in actual)
            {
                var turn = at.Turn;
                var origin = at.Scene;
                string actor = origin.ViewpointId;
                if (turn.ObservedExchange != null || turn.ObservedConduct == null && revision != state.Revision ||
                    turn.Interior != null || turn.ReportedSpeech || turn.Participation != null ||
                    turn.Environment != null || origin.ReplyReturn != null || PovChoices.IsPicker(book, origin) ||
                    book.FindScene(turn.SceneId) is not { } destination || destination.ViewpointId != actor ||
                    destination.HistoryScope != origin.HistoryScope) continue;

                var audience = new Dictionary<string, string>(StringComparer.Ordinal);
                if (SelectedConduct(book, at, witnesses[revision], known, audience) is not { } input) continue;
                if (revision == state.Revision && LastExchange == null) LastConduct = input;
                if (turn.ObservedConduct is { } entry && entry.ActorId == actor &&
                    entry.TargetId == input.TargetId && entry.Kind == input.Kind &&
                    (entry.Cues == null || ValidConduct(input.Sample, entry.Cues)))
                    ApplyConduct(at, input, entry, audience);
            }
        }

        private static string? ObservedChannel(Scene origin, StoryAction action, CharacterMemory receipt,
            string summary, bool linked)
        {
            if (receipt.SubjectId != origin.ViewpointId || receipt.Item != summary ||
                receipt.TriggerActionId != (linked ? action.Id : null)) return null;
            if (receipt.Kind == "witnessed-action" && Attention.Sees(origin, origin.ViewpointId, receipt.CharacterId))
                return "witnessed";
            if (receipt.Kind == "heard-action" && action.WitnessSummary != null && action.Audible &&
                WorldRules.CanSense(origin, receipt.CharacterId, "hearing")) return "heard";
            return null;
        }

        private static ConductInput? SelectedConduct(BookEdition book, Moment at,
            IEnumerable<CharacterMemory> receipts, Func<Moment, string, string, bool> known,
            Dictionary<string, string> audience)
        {
            var (origin, turn, _) = at;
            if (string.IsNullOrWhiteSpace(origin.ViewpointName)) return null;
            var actor = origin.ViewpointId;
            bool Known(string id) => known(at, actor, id) &&
                origin.People.Exists(p => p.Id == id && !p.LocalAddress && !p.Masked);
            var action = origin.Actions.Find(a => a.Id == turn.ActionId);
            if (action == null && book.RulesByAction.TryGetValue(turn.ActionId, out var rule) && rule.AppliesTo(origin))
                action = rule.Action;

            string text;
            string? target = null;
            if (action == null)
            {
                var sent = receipts.FirstOrDefault(m => m.Kind == "sent-signal" && m.CharacterId == actor &&
                    Known(m.SubjectId) && turn.Passage.Contains(m.Item, StringComparison.Ordinal));
                if (sent == null || !receipts.Any(m => m.Kind == "observed-signal" && m.CharacterId == sent.SubjectId &&
                    m.SubjectId == actor && m.Item == sent.Item)) return null;
                target = sent.SubjectId;
                audience[target] = "witnessed";
                text = sent.Item;
            }
            else
            {
                if (action.IsReaderControl || ReadingControls.Utility(action) || action.IsIncidental ||
                    action.Participation != null || action.ParticipationRequires != null ||
                    !PersonalSignal.Performed(origin, action, turn)) return null;
                var sight = book.VisibleActions.GetValueOrDefault((origin.Id, action.Id));
                var summary = sight?.Excerpt ?? action.Hearing?.Sight ?? action.WitnessSummary;
                if (summary != null)
                {
                    foreach (var memory in receipts)
                    {
                        if (Known(memory.CharacterId) && ObservedChannel(origin, action, memory, summary,
                            sight != null || action.Hearing != null) is { } channel)
                            audience[memory.CharacterId] = channel;
                    }
                }
                text = audience.Count > 0 ? summary! : action.Passage;
                target = sight?.TargetId ?? action.Handoff?.ToId ?? action.Exchange?.PersonId ??
                    action.Account?.SpeakerId ?? action.Team?.DelegateId;
                if (target == actor || target != null && !Known(target)) target = null;
            }
            if (text.Length is < 4 or > 1200 || string.IsNullOrWhiteSpace(text)) return null;
            string? name = target == null ? null : origin.People.Find(p => p.Id == target)?.Name;
            if (string.IsNullOrWhiteSpace(name) || !Names(text, name) ||
                origin.People.Exists(p => p.Id != target && (p.Name == name || p.Aliases.Contains(name))))
            {
                name = null;
                target = null;
            }
            var kind = audience.Count == 0 ? "decision" :
                audience.ContainsValue("witnessed") ? "witnessed" : "heard";
            var sample = new ConductSample(origin.ViewpointName, name, text, audience.Count > 0);
            return ValidConduct(sample, []) ? new(actor, target, kind, sample) : null;
        }

        private void ApplyConduct(Moment at, ConductInput input, ConductAssessment entry,
            IReadOnlyDictionary<string, string> audience)
        {
            var (actor, target, kind, _) = input;
            int revision = at.Turn.Revision;
            Assess(at, actor, target, kind, entry.Cues);
            if (entry.Cues == null) return;
            if (!input.Sample.Public) AssessedDecisions.Add(revision);
            foreach (var cue in entry.Cues)
            {
                var trait = ProfileCharacteristic.Find(cue.Trait)!;
                if (!input.Sample.Public)
                {
                    Learn(at, trait.Directed ? target : null, trait, cue);
                    continue;
                }
                // A bystander can see the act, but a directed attitude
                // toward someone else is never a signal toward them.
                foreach (var (observer, source) in audience)
                {
                    if (trait.Directed && observer != target ||
                        Pair(at, observer, actor) is not { } pair) continue;
                    pair.Displays.Add(new(revision, at.Scene.Chapter, at.Time, at.Scene.Id,
                        new(trait.Key, cue.Value, cue.Confidence, cue.Evidence), source));
                }
            }
        }

        private readonly HashSet<int> AssessedDecisions = [];

        private void Learn(Moment at, string? target, ProfileCharacteristic trait, ConductCue cue)
        {
            // Do not turn judgments about the body, appearance, sexuality,
            // or a scripted social balance into inferred changes to facts.
            if (cue.Confidence < 60 || AttitudeTrack(trait.Key) ||
                trait.Group is "Body" or "Appearance and expression" ||
                trait.Key is "promiscuity" or "attraction" or "domination" or "sadism" or "desireToInflictPain")
                return;
            var key = RecordKey(at.Scene.ViewpointId, target, trait.Key, at.Scene.Chapter);
            if (!Changes.TryGetValue(key, out var track)) Changes.Add(key, track = []);
            if (track.Any(c => c.Revision == at.Turn.Revision)) return;
            track.Add(new(at.Time, at.Turn.Revision, at.Scene.Id, 0, cue.Value,
                $"Decision evidence · {cue.Confidence}% confidence · {cue.Evidence}", cue.Confidence));
        }
    }
}
