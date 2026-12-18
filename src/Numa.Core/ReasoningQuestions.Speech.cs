using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class ReasoningQuestions
{
    // Work on normalized English requests. Never interpret a live instruction
    // like "Tell Lia about the lock" as a retrospective question.
    [GeneratedRegex(@"^(?:what did we (?:say|talk about|discuss)|what did (?<name>.+) and i (?:say|discuss|talk about)|" +
        @"show me (?:my|the) (?:conversation|exchange) with (?<name>.+)|" +
        @"(?<outgoing>what did i (?:say(?: to (?<name>.+))?|tell (?<name>.+))|what have i said)|" +
        @"(?<incoming>what did i hear(?: directly| from (?<name>.+))?|what did (?<name>.+) (?:say(?: to me)?|tell me)|what was said to me))$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SpeechQuestion();

    private sealed partial class Review
    {
        private Answer? SpokenAnswer(string text)
        {
            var split = text.IndexOf(" about ", StringComparison.Ordinal);
            var question = SpeechQuestion().Match(split < 0 ? text : text[..split]);
            if (!question.Success) return null;
            var topic = split < 0 ? "" : text[(split + 7)..];
            var terms = CharacterRecall.SignificantWords(topic).Distinct().ToArray();
            var name = question.Groups["name"].Value;
            if (name is "you" or "he" or "she" or "they" or "it") return null;
            bool incoming = question.Groups["incoming"].Success;
            bool outgoing = question.Groups["outgoing"].Success;
            const string missing = "I don’t remember a direct exchange that matches.";
            var importance = new MemorySalience(state, Actor, book.Calendar?.MinutesPerDay ?? 1440);
            var matches = new Queue<string>();
            string? person = null;
            int length = 0;
            // Check identity before filtering by topic or direction. A name
            // shared by two people doesn't become unique when one was silent.
            foreach (var m in CharacterRecall.Candidates(scene, state, null, null))
            {
                if (m.Kind is not ("said-to" or "heard-from" or "unshared-speech") ||
                    m.SubjectId == Actor || m.ReportedBy != null || m.Confidential && m.Kind != "unshared-speech" ||
                    m.Revision < 0 || m.Revision > state.Revision || m.ObservedAt > state.Minute ||
                    m.ReceivedAt > state.Minute || string.IsNullOrWhiteSpace(m.Item) || importance.Strength(m) <= 0 ||
                    CharacterReality.Masked(scene, state, m.SubjectId) || !Safe(m.Item)) continue;
                var label = string.IsNullOrWhiteSpace(m.SubjectName) ? null : m.SubjectName;
                if (label != null && !Safe(label)) continue;
                if (name.Length != 0)
                {
                    if (label == null || !(" " + StoryEngine.NormalizeWords(label) + " ").Contains(" " + name + " ", StringComparison.Ordinal))
                        continue;
                    if (person != null && person != m.SubjectId)
                        return new("More than one person matches that name. Try the full name or search by topic.");
                    person = m.SubjectId;
                }
                bool heard = m.Kind == "heard-from";
                if (incoming && !heard || outgoing && heard) continue;
                if (topic.Length != 0 && !(terms.Length > 0
                    ? CharacterRecall.SignificantWords(m.Item).ToHashSet().IsSupersetOf(terms)
                    : (" " + StoryEngine.NormalizeWords(m.Item) + " ").Contains(" " + topic + " ", StringComparison.Ordinal)))
                    continue;
                var quote = heard ? $"{label ?? "Someone"} told me, “{m.Item}”" :
                    $"I said to {label ?? "the other person"}, “{m.Item}”";
                if (m.Kind == "unshared-speech") quote += " I don’t know whether they understood.";
                if (!Safe(quote)) continue;
                matches.Enqueue(quote);
                length += quote.Length + 2;
                while (matches.Count > 6 || length > 2402) length -= matches.Dequeue().Length + 2;
            }
            return new(matches.Count == 0 ? missing : string.Join("\n\n", matches));
        }
    }
}
