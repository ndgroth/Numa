namespace Numa.Core;

// Public projections identify a subject by its first receipt. Neither private
// speech nor a possibly unpublished topic identifier leaves the projection.
public sealed record ProfileConversationSubject(string TargetId, string Label, int FirstRevision,
    int LastRevision, int FirstChapter, int LastChapter, int Exchanges, int Questions,
    int Commitments, int Contradictions, int Significance, string Status, bool InCompany);

public static partial class ProfileTimeline
{
    private sealed partial class PairHistory
    {
        internal readonly Dictionary<int, (string Key, string Status, int Chapter)> EvidenceSubjects = [];

        internal string? Subject(EncounterSample sample) =>
            EvidenceSubjects.TryGetValue(sample.Revision, out var item) ? item.Key :
            sample.Context is { Channel: "opening" or "reply" } cue ? cue.Topic : null;
    }

    private static string PublishedSubject(string topic) => "topic:" + StoryEngine.NormalizeWords(topic);

    // Book vocabulary comes first. Only the exact delivered cue can select a
    // rule. A book can reuse an unfamiliar noun or map different cues to one
    // topic without making every occurrence of that noun a conversation.
    private static string SubjectKey(BehaviorLine cue, Moment at)
    {
        var text = StoryEngine.NormalizeWords(cue.Words);
        if (text.Length == 0) return "";
        if (at.Turn.Topic is { Length: > 0 } topic &&
            at.Scene.Actions.Exists(a => a.Id == at.Turn.ActionId && a.Topic == topic) &&
            DiscreetAddress.Includes(text, topic)) return PublishedSubject(topic);
        if (at.Scene.Exchanges is { Count: > 0 } rules)
        {
            string? matched = null;
            foreach (var rule in rules)
            {
                if (rule.TargetId != cue.Target || StoryEngine.NormalizeWords(rule.Cue) != text) continue;
                if (matched != null && matched != rule.Topic) return text;
                matched = rule.Topic;
            }
            if (matched is { Length: > 0 } declared) return PublishedSubject(declared);
        }

        // Strip a question frame, preserving qualifiers, possessives and
        // negation. Avoid stemming names and treating all money as a debt.
        if (text is "you still haven t paid me" or "you haven t paid me" or "you have not paid me" or
            "i still haven t been paid" or "i haven t been paid" or "vous ne m avez pas payé" or
            "vous ne m avez pas payée") return "payment:to-speaker";
        if (cue.Words.IndexOfAny(['?', '？', '؟']) < 0) return text;
        string phrase = text;
        foreach (var frame in QuestionFrames)
            if (text.StartsWith(frame, StringComparison.Ordinal) && text.Length > frame.Length)
            {
                phrase = text[frame.Length..];
                break;
            }
        if (phrase is "my wages" or "my salary" or "my pay" or "my paycheck" or "paying me" or
            "when will i get paid" or "when do i get paid" or "when will you pay me" or
            "when am i getting paid" or "when can i expect my pay" or "the money you owe me" or
            "what you owe me" or "mon salaire" or "ma paie" or "quand serai je payé" or
            "quand serai je payée" or "quand vas tu me payer" or "quand allez vous me payer")
            return "payment:to-speaker";
        return phrase != text ? "about:" + phrase : text;
    }

    private static readonly string[] QuestionFrames =
    [
        "what about ", "how about ", "what happened to ", "what has happened to ",
        "can we discuss ", "could we discuss ", "can we talk about ", "could we talk about ",
        "tell me about ", "can you tell me about ", "what do you know about ",
        "have you forgotten ", "qu en est il de ", "peut on parler de ", "parlons de "
    ];

    private static bool SameOrUnspecified(string? a, string? b) =>
        a == null || b == null || a == "Refusal" || b == "Refusal" || a == b;

    public static IReadOnlyList<ProfileConversationSubject> Subjects(BookEdition book, Reading state,
        string actorId, string? targetId = null)
    {
        if (!Enabled(book, state) || !CanRecall(book, state, actorId, targetId, out var site)) return [];
        var history = Experiences(book, state, site);
        var subjects = new List<ProfileConversationSubject>();
        var delivered = DeliveredInitiatives(state, actorId);
        foreach (var ((observer, other), pair) in history.Encounters)
        {
            if (observer != actorId || targetId != null && targetId != other ||
                !RecallAllowed(site, state, observer, other)) continue;
            history.Encounters.TryGetValue((other, observer), out var reverse);
            var replies = reverse?.Contacts.ToLookup(c => c.Revision);
            // Equal wording spoken in opposite directions is a different
            // obligation. A refusal in reply inherits the original prompt.
            var entries = pair.Contacts.Where(c => pair.Subject(c) != null)
                .Select(c => (c.Revision, c.Chapter, Key: pair.Subject(c)!, Reply: !pair.EvidenceSubjects.ContainsKey(c.Revision) && c.Context?.Channel == "reply",
                    Contact: (EncounterSample?)c))
                .Concat(pair.EvidenceSubjects.Select(e => (Revision: e.Key, e.Value.Chapter, Key: e.Value.Key, Reply: false,
                    Contact: (EncounterSample?)null))).DistinctBy(e => e.Revision);
            foreach (var group in entries.GroupBy(e => (e.Key, e.Reply)))
            {
                var events = group.OrderBy(e => e.Revision).ToArray();
                var first = events[0];
                var last = events[^1];
                var lines = events.Select(e => e.Contact).OfType<EncounterSample>().ToArray();
                var evidence = events.Select(e => pair.EvidenceSubjects.GetValueOrDefault(e.Revision).Status).ToArray();
                var response = replies?[last.Revision].FirstOrDefault();
                var status = evidence.LastOrDefault(s => s != null) ?? "discussed";
                status = status switch
                {
                    "broken" or "kept" or "contradicted" => status,
                    _ when last.Contact?.Outcome == "Refusal" || response?.Outcome == "Refusal" => "declined",
                    _ when last.Contact?.Outcome == "Withdrawal" => "withdrawn",
                    _ when delivered.ContainsKey((other, last.Revision)) => "followed up",
                    _ when last.Contact?.Outcome == "Question" && response?.Outcome == "Question" => "awaiting clarification",
                    _ => status
                };
                string label = group.Key.Key switch
                {
                    "payment:to-speaker" => "Payment",
                    "Thanks" => "Thanks",
                    "Refusal" => "Refusal",
                    _ when evidence.Contains("promised") => "Agreement",
                    _ when evidence.Contains("reported") => "Reported account",
                    _ when first.Contact?.Outcome is "Pressure" or "Question" or "Request" or "Apology" or "Withdrawal" =>
                        $"{first.Contact.Outcome} from turn {first.Revision}",
                    _ => $"Subject from turn {first.Revision}"
                };
                subjects.Add(new(other, label, first.Revision, last.Revision, first.Chapter, last.Chapter,
                    events.Length, lines.Count(c => c.Context?.Occasion == "question"), evidence.Count(s => s == "promised"),
                    evidence.Count(s => s == "contradicted"), lines.Select(c => c.Strength).DefaultIfEmpty(0).Max(),
                    status, lines.Any(c => c.Context?.InCompany == true)));
            }
        }
        return subjects.OrderByDescending(s => s.LastRevision).Take(24).ToArray();
    }
}
