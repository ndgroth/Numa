namespace Numa.Core;

public sealed record ProfileIntention(int OriginRevision, int Chapter, string ActorId, string TargetId,
    string Kind, string Aim, string Motivation, string Prerequisite, int Priority, long? ExpiresMinute, string Status)
{
    internal string? SubjectKey { get; init; }
    public string Duration { get; init; } = "";
    public string Explanation { get; init; } = "";
}

public static partial class ProfileTimeline
{
    private static bool Clarification(Reading state, PairHistory? reverse, EncounterSample sample,
        string actor, string other) =>
        sample is { Outcome: "Question", Context.Channel: "opening" } &&
        reverse?.Contacts.Any(r => r.Revision == sample.Revision && r.Outcome == "Question") == true &&
        state.SocialHistory.TakeLast(HistoryLimit).Any(e => e.Revision == sample.Revision &&
            e.ActorId == actor && e.SubjectId == other && e.Kind == "exchange" &&
            e.Response is "clarifying" or "Ask" or "clarify");

    // A previous question may have survived a long separation without
    // an eligible pause. Only its originator can reopen it. The listener
    // keeps the decision already made for this encounter.
    private static int? Reopened(BookEdition book, Reading state, string actor, string other, string words)
    {
        if (state.Revision < 2 || !CanRecall(book, state, actor, other, out var site) ||
            !RecallAllowed(site, state, actor, other) || KnowledgeHistory.InCompany(site.At(state), state, actor, other))
            return null;
        var history = Experiences(book, state, site);
        if (!history.Encounters.TryGetValue((actor, other), out var prior) || prior.Contacts.Count < 2 ||
            !history.Encounters.TryGetValue((other, actor), out var replies)) return null;
        var last = prior.Contacts[^1];
        if (last.Revision != state.Revision || last.Context is not { Channel: "opening", InCompany: false } cue ||
            !history.BehaviorLines.Any(l => l.Revision == last.Revision && !l.Reply && l.Actor == other &&
                l.Target == actor && StoryEngine.NormalizeWords(l.Words) == StoryEngine.NormalizeWords(words))) return null;
        var earlier = prior.Contacts.LastOrDefault(c => c.Revision < last.Revision &&
            (c.Context?.Topic == cue.Topic || c.Outcome is "Refusal" or "Withdrawal"));
        if (earlier?.Context is not { InCompany: false } old || cue.Topic != old.Topic ||
            cue.Occasion != old.Occasion || earlier.Chapter > site.Chapter ||
            earlier.Chapter == site.Chapter && !state.Turns.TakeLast(HistoryLimit)
                .Any(t => t.Revision > earlier.Revision && t.Revision < state.Revision && t.FromSceneId != t.SceneId &&
                    t.SceneId == site.Id) ||
            !Clarification(state, replies, earlier, actor, other) ||
            replies.Contacts.Any(c => c.Revision >= earlier.Revision && c.Outcome == "Refusal" &&
                SameOrUnspecified(replies.Subject(c), cue.Topic)) ||
            DeliveredInitiatives(state, actor).ContainsKey((other, earlier.Revision))) return null;
        return earlier.Revision;
    }

    // Reconstruct a small agenda from successful deliveries. An earlier
    // fork cannot inherit a later cancellation, completion or plan.
    public static IReadOnlyList<ProfileIntention> Intentions(BookEdition book, Reading state, string actorId,
        string? targetId = null)
    {
        if (!Enabled(book, state) || !CanRecall(book, state, actorId, targetId, out var scene) ||
            ReaderIntentions.Freedom(state) != NarrativeFreedom.Free || state.Revision == 0) return [];
        var history = Experiences(book, state, scene);
        var here = scene.At(state);
        var result = new List<ProfileIntention>();
        var fulfilled = DeliveredInitiatives(state, actorId);
        long day = Math.Max(1, book.Calendar?.MinutesPerDay ?? 1440);
        long When(EncounterSample contact) => state.Turns[contact.Revision - 1].Minute;
        foreach (var ((observer, other), pair) in history.Encounters)
        {
            if (observer != actorId || targetId != null && targetId != other ||
                !RecallAllowed(here, state, observer, other)) continue;
            var plans = new List<ProfileIntention>();
            var refusals = pair.Contacts.Where(c => c.Outcome == "Refusal").ToArray();
            var association = history.Links.FirstOrDefault(a => a.ActorId == observer && a.TargetId == other && !a.Resolved);
            var handled = new HashSet<(string Kind, string? Subject)>();
            string? blocker = other == here.ViewpointId && observer != here.ViewpointId
                ? SocialInteractions.IntentionBlock(book, here, state, observer)
                : "Waiting for a meeting with the other person.";
            history.Encounters.TryGetValue((other, observer), out var reverse);
            var ownRefusals = reverse?.Contacts.Where(c => c.Outcome == "Refusal").ToArray() ?? [];
            var latestBySubject = pair.Contacts.Where(c => pair.Subject(c) != null)
                .GroupBy(c => pair.Subject(c)!).ToDictionary(g => g.Key, g => g.Last().Revision);
            var withdrawal = pair.Contacts.LastOrDefault(c => c.Outcome == "Withdrawal");
            var direct = Direct(book, state, observer, other);
            int investment = Math.Max(direct.Directed("emotionalInvestment") ?? 0, direct.Directed("loyalty") ?? 0);
            var durable = pair.Contacts.Where(c => pair.Unsettled.Contains(c.Revision) ||
                pair.BrokenAgreements.Contains(c.Revision) || c.Outcome == "Question" &&
                pair.Subject(c) is string q && latestBySubject[q] == c.Revision);
            foreach (var sample in pair.Contacts.TakeLast(24).Concat(durable.TakeLast(12))
                .DistinctBy(c => c.Revision).OrderByDescending(c => c.Revision))
            {
                var forecast = pair.Predictions.LastOrDefault(p => p.Revision == sample.Revision);
                var (kind, aim, reason, horizon) = sample.Outcome switch
                {
                    "Breach" when pair.BrokenAgreements.Contains(sample.Revision) =>
                        ("promise", "Revisit the agreement", "A commitment was explicitly broken.", 8),
                    "Question" when Clarification(state, reverse, sample, observer, other) =>
                        ("resume", "Return to an unfinished question", "A request for clarification is still open.", 4),
                    "Breach" or "Concern" => ("verify", "Check the account",
                        "An earlier incident left a question about reliability.", 8),
                    "Pressure" => ("limit", "Set a boundary",
                        "An earlier demand remains unsettled.", 6),
                    "Repair" or "Support" or "Thanks" => ("reciprocate", "Offer support",
                        "An earlier exchange gave a reason to cooperate.", 4),
                    "Refusal" => ("respect", "Leave the request alone",
                        "The other person declined. Do not press the request.", 2),
                    _ when forecast is { Surprise: >= 50 } => ("reconsider", "Understand what changed",
                        "The response differed from earlier encounters.", 4),
                    _ => ("", "", "", 0)
                };
                if (kind.Length == 0) continue;
                // The chapter coordinate is for plotting. Use the actual
                // clock for short-lived plans and verified resolution for
                // commitments, unfinished questions and lasting incidents.
                bool persistent = kind is "promise" or "resume" or "limit" ||
                    pair.Unsettled.Contains(sample.Revision) || sample.Outcome == "Breach" && sample.Strength >= 70;
                long age = Math.Max(0, state.Minute - When(sample));
                long lifetime = horizon * day;
                if (kind == "reciprocate" && investment > 50) lifetime += day * (investment - 50) / 10;
                long? expires = persistent ? null : When(sample) + lifetime;
                int elapsed = persistent ? 0 : (int)(age / day);
                bool delivered = fulfilled.ContainsKey((other, sample.Revision));
                var subject = pair.Subject(sample);
                var refusal = refusals.LastOrDefault(c => SameOrUnspecified(pair.Subject(c), subject));
                bool superseded = !handled.Add((kind, kind == "resume" || kind == "promise" ? subject : null)) ||
                    refusal?.Revision > sample.Revision;
                bool ownRefusal = ownRefusals.Any(c => c.Revision >= sample.Revision &&
                    SameOrUnspecified(reverse!.Subject(c), subject));
                bool movedOn = kind == "resume" && (withdrawal?.Revision > sample.Revision ||
                    subject != null && latestBySubject[subject] > sample.Revision);
                int cue = association?.Revision == sample.Revision ? association.Strength / 5 : 0;
                int repeated = pair.Contacts.TakeLast(24).Count(c => c.Outcome == sample.Outcome &&
                    (kind != "resume" || pair.Subject(c) == subject) && c.ResolvedAt == null && c.Revision < sample.Revision && When(sample) - When(c) <= lifetime &&
                    c.Revision > (refusal?.Revision ?? 0));
                int urgency = kind switch
                {
                    "resume" => 16,
                    "promise" => 15 + (int)Math.Min(4, age / day) * 3,
                    "verify" or "limit" => 15,
                    "reciprocate" => 5 + Math.Max(0, investment - 50) / 3 + Willingness(direct),
                    _ => 5
                };
                int priority = Math.Clamp(sample.Strength + (forecast?.Significance ?? 0) / 3 +
                    urgency + cue + Math.Min(12, repeated * 5) - 3 * Math.Min(30, elapsed), 1, 100);
                bool available = blocker == null && state.Revision > sample.Revision && priority >= 50;
                string status = delivered ? "fulfilled" :
                    sample.ResolvedAt != null || superseded || ownRefusal || movedOn || here.Ending ? "abandoned" :
                    state.Minute > expires ? "expired" :
                    kind != "respect" && available ? "ready" : "pending";
                string explanation = status switch
                {
                    "fulfilled" => "Both sides of the follow-up are recorded.",
                    "expired" => "The opportunity passed before the next suitable meeting.",
                    "abandoned" when sample.ResolvedAt != null => "The incident was resolved.",
                    "abandoned" when ownRefusal || refusal?.Revision > sample.Revision => "A refusal closed this approach.",
                    "abandoned" when movedOn => "The conversation moved on.",
                    "abandoned" => here.Ending ? "The story ended." : "A more recent encounter replaced this plan.",
                    "ready" => "The channel is open. An eligible pause or arrival can trigger this plan.",
                    _ when kind == "respect" => "A refusal takes precedence over earlier plans.",
                    _ when blocker != null => blocker,
                    _ when priority < 50 => "The reason to act is too weak to interrupt.",
                    _ => "Waiting for a later turn."
                };
                plans.Add(new(sample.Revision, sample.Chapter, observer, other, kind, aim, reason,
                    kind == "respect" ? "Wait for the other person to reopen the subject." :
                        "Wait for a private conversation and a pause or a later encounter.", priority, expires, status)
                {
                    SubjectKey = subject,
                    Explanation = explanation,
                    Duration = kind switch
                    {
                        "resume" => "Until the question moves on or is addressed",
                        "promise" => "Until addressed or superseded",
                        "limit" => "Until withdrawn, addressed or superseded",
                        _ when persistent => "While the incident remains unresolved",
                        _ when state.Minute > expires => "Time elapsed",
                        _ => $"{(int)Math.Ceiling((lifetime - age) / (double)day)} story days remaining"
                    }
                });
            }
            // The same boundary must govern both the inspector and the
            // speaking decision, including new plans formed after a refusal.
            if (plans.Any(p => p.Kind == "respect" && p.Status == "pending"))
                for (int i = 0; i < plans.Count; i++)
                    if (plans[i].Status == "ready" && plans.Any(p => p.Kind == "respect" && p.Status == "pending" &&
                        SameOrUnspecified(p.SubjectKey, plans[i].SubjectKey)))
                        plans[i] = plans[i] with { Status = "pending", Explanation = "A refusal still takes priority." };
            result.AddRange(plans);
        }
        if (targetId == null || targetId == here.ViewpointId)
            Unfinished(book, state, here, actorId, history, fulfilled, result);
        return result.OrderBy(p => p.Status switch { "ready" => 0, "pending" => 1, _ => 2 })
            .ThenByDescending(p => p.Priority).ThenByDescending(p => p.OriginRevision).Take(12).ToArray();
    }

    private static Dictionary<(string Target, int Origin), SocialChange> DeliveredInitiatives(Reading state, string actor)
    {
        var completed = new Dictionary<(string, int), SocialChange>();
        foreach (var reply in state.SocialHistory.TakeLast(HistoryLimit))
        {
            if (reply.Response != "initiative" && reply.ProfileReaction?.Rule != "reopened") continue;
            if (reply is not { Kind: "exchange", Detail: { } line, Speech: [var span],
                    ProfileReaction.EpisodeRevision: int origin } || reply.ActorId != actor ||
                origin < 1 || reply.Revision < origin || reply.Revision > state.Turns.Count ||
                state.Turns[reply.Revision - 1] is not { } turn || turn.Revision != reply.Revision ||
                turn.Minute != reply.Minute || turn.SceneId != reply.SceneId || span.CharacterId != actor ||
                span.Start != 0 || span.Length != line.Length || !SpeechAttribution.IsQuotedLine(line)) continue;
            if (ExchangeReceipt.DirectDelivery(state.CharacterMemories, reply.Revision, reply.SceneId, turn.Minute,
                actor, reply.SubjectId, line[1..^1])) completed.TryAdd((reply.SubjectId, origin), reply);
        }
        return completed;
    }
}
