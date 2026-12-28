namespace Numa.Core;

public sealed record ProfileException(int Revision, int Chapter, string Reason);
public sealed record ProfilePrinciple(string Kind, string Principle, string Reason, string? TargetId,
    int Revision, int Chapter, int Examples, bool Boundary, bool Active, IReadOnlyList<ProfileException> Exceptions)
{
    public string? Subject { get; init; }
    // For comparison within Core only. It can contain the wording of a private question.
    internal string? SubjectKey { get; init; }
}

public static partial class ProfileTimeline
{
    // A pattern is evidence for a preference. A limit identifies the person who set
    // it and its particular occasion. Neither changes the book's participation rules.
    public static IReadOnlyList<ProfilePrinciple> Principles(BookEdition book, Reading state,
        string actorId, string? targetId = null)
    {
        if (!Enabled(book, state) || !CanRecall(book, state, actorId, targetId, out var here) ||
            !Experiences(book, state, here).PrincipleLog.TryGetValue(actorId, out var entries)) return [];
        return entries.Where(p => (targetId == null || p.TargetId == null || p.TargetId == targetId) &&
                RecallAllowed(here, state, actorId, p.TargetId))
            .OrderByDescending(p => p.Active).ThenByDescending(p => p.Revision).Take(12).ToArray();
    }

    // Interpret the same decision the same way while ranking a possible
    // action and after validating an action the reader actually carried out.
    internal static IEnumerable<(string Kind, bool Supports)> PracticeSignals(ProfileIntent intent)
    {
        if (intent.Aim is ProfileIntent.Purpose.Honour or ProfileIntent.Purpose.Cheat)
            yield return ("honour", intent.Aim == ProfileIntent.Purpose.Honour);
        if (intent.ShareProceeds != intent.Excess) yield return ("sharing", intent.ShareProceeds);
        if (intent.Caution != intent.Reckless) yield return ("caution", intent.Caution);
    }

    private sealed partial class Evolution
    {
        internal readonly Dictionary<string, List<ProfilePrinciple>> PrincipleLog = [];
        private readonly Dictionary<(string Actor, string Kind), List<(Moment At, bool Supports)>> practices = [];

        private void RecordPractice(Moment at, StoryAction action, ProfileIntent intent)
        {
            string actor = at.Scene.ViewpointId;
            if (!at.SameViewpoint || action.IsIncidental || action.Discretion != null || action.Passage.Length == 0 ||
                owners.At(actor, null, at.Scene.Chapter) != owners.At(actor, null, chapter)) return;
            foreach (var (kind, supports) in PracticeSignals(intent))
            {
                if (!practices.TryGetValue((actor, kind), out var rows))
                    practices[(actor, kind)] = rows = [];
                rows.Add((at, supports));
            }
        }

        private void AddPrinciple(string actor, ProfilePrinciple entry)
        {
            if (!PrincipleLog.TryGetValue(actor, out var rows)) PrincipleLog[actor] = rows = [];
            rows.Add(entry);
        }

        // A loop on a single action cannot establish a principle. An earlier
        // choice cannot be called an exception to a pattern that hadn't formed.
        private void PersonalPrinciples()
        {
            foreach (var ((actor, kind), decisions) in practices)
            {
                var (principle, support, contrary) = kind switch
                {
                    "honour" => ("Keep commitments", "Honoured commitments on distinct occasions.",
                        "Broke a commitment or cheated."),
                    "sharing" => ("Share proceeds", "Shared proceeds on distinct occasions.",
                        "Claimed an excessive share."),
                    _ => ("Take precautions", "Chose safeguards on distinct occasions.",
                        "Went ahead despite an explicit hazard.")
                };
                var examples = new HashSet<(string, string)>();
                var exceptions = new List<ProfileException>();
                foreach (var (at, supports) in decisions)
                {
                    if (supports) examples.Add((at.Scene.Id, at.Turn.ActionId));
                    else if (examples.Count >= 2) exceptions.Add(new(at.Turn.Revision, at.Scene.Chapter, contrary));
                }
                if (examples.Count < 2) continue;
                var (last, reaffirmed) = decisions[^1];
                AddPrinciple(actor, new(kind, principle, support, null, last.Turn.Revision, last.Scene.Chapter,
                    examples.Count, false, reaffirmed && examples.Count > exceptions.Count,
                    exceptions.TakeLast(4).Reverse().ToArray()));
            }
            practices.Clear();
        }

        private void ParticipationLimits(Dictionary<int, Moment> actual, Func<Moment, string, string, bool> known)
        {
            // Validate the reviewed decision itself, not the boundary carried
            // forward by a later check-in, pressure, or imposed activity.
            var later = new HashSet<(string, ParticipationScope)>();
            foreach (var at in actual.Values.Where(m => m.Turn.Participation != null).Reverse())
            {
                var (scene, turn, _) = at;
                if (turn.Participation is not { Kind: "refused" or "withdrawn" or "agreed" } entry ||
                    !at.SameViewpoint || turn.ReportedSpeech || turn.Interior != null ||
                    entry.ViewpointId != scene.ViewpointId ||
                    scene.Actions.Find(a => a.Id == turn.ActionId) is not { Participation: { } decision } action ||
                    decision.Scope != entry.Scope || decision.Kind != entry.Kind ||
                    !action.Passage.Contains(decision.Evidence, StringComparison.Ordinal) ||
                    !PersonalSignal.Performed(scene, action, turn with { Participation = null })) continue;
                string partner = entry.Scope.PartnerId;
                if (!known(at, scene.ViewpointId, partner) || owners.At(scene.ViewpointId, partner, scene.Chapter)
                    != owners.At(scene.ViewpointId, partner, chapter)) continue;
                var scope = (scene.ViewpointId, entry.Scope);
                if (entry.Kind == "agreed")
                {
                    later.Add(scope);
                    continue;
                }
                string actor = decision.ByPartner ? partner : scene.ViewpointId;
                string other = decision.ByPartner ? scene.ViewpointId : partner;
                if (entry.Boundary != entry.Kind || entry.SetBy != actor) continue;
                if (entry.Kind == "withdrawn" &&
                    (entry.AgreementRevision is not int earlier || earlier >= turn.Revision ||
                     !actual.TryGetValue(earlier, out var prior) || prior.Scene.Id != scene.Id ||
                     prior.Turn.Participation is not { Kind: "agreed" } agreement ||
                     agreement.ViewpointId != scene.ViewpointId || agreement.Scope != entry.Scope ||
                     scene.Actions.Find(a => a.Id == prior.Turn.ActionId)?.Participation is not { Kind: "agreed" } offer ||
                     offer.Scope != entry.Scope)) continue;
                AddPrinciple(actor, new(entry.Kind, entry.Kind == "withdrawn" ? "Withdrew agreement" : "Declined participation",
                    "The participant set this limit for one activity under specific circumstances.", other,
                    turn.Revision, scene.Chapter, 1, true, later.Add(scope), [])
                    { Subject = $"Activity from turn {turn.Revision}" });
            }
        }

        private void SpokenLimits(string speaker, string listener, PairHistory pair)
        {
            // A negative answer to an ordinary question may just be a fact.
            // Require a delivered refusal of a request or proposal.
            var replies = pair.Contacts.Where(c => c.Context is { Channel: "reply",
                Occasion: "request" or "demand" or "proposition" or "bargain" });
            foreach (var group in replies.GroupBy(c => c.Context!.Topic))
            {
                var refusals = group.Where(c => c.Outcome == "Refusal").ToArray();
                if (refusals.Length == 0) continue;
                var last = refusals[^1];
                AddPrinciple(speaker, new("refusal", "Declined a request", last.Context!.Description + ".",
                    listener, last.Revision, last.Chapter, refusals.Length, true, group.Last() == last, [])
                {
                    SubjectKey = group.Key,
                    Subject = group.Key == "payment:to-speaker" ? "Payment" : $"Subject from turn {group.First().Revision}"
                });
            }
        }
    }
}
