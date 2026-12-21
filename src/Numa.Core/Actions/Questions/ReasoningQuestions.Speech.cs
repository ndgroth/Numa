using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class ReasoningQuestions
{
    // Work on normalized requests. Never interpret a live instruction
    // like "Tell Lia about the lock" as a retrospective question.
    [GeneratedRegex(@"^(?:what did we (?:say|talk about|discuss)|what did (?<name>.+) and i (?:say|discuss|talk about)|" +
        @"show me (?:my|the) (?:conversation|exchange) with (?<name>.+)|" +
        @"(?<outgoing>what did i (?:say(?: to (?<name>.+))?|tell (?<name>.+))|what have i said)|" +
        @"(?<incoming>what did i hear(?: directly| from (?<name>.+))?|what did (?<name>.+) (?:say(?: to me)?|tell me)|what was said to me))$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SpeechQuestion();

    private const string Order = @"(?<order>first|last)";
    private const string Sent = @"(?:say to|tell) (?<name>.+)";
    private const string Heard = @"(?:say(?: to me)?|tell me)";

    [GeneratedRegex(@"^(?:what did (?:(?<outgoing>i (?:" + Order + " " + Sent + "|" + Sent + " " + Order + @"))|" +
        @"(?<incoming>(?<name>.+) (?:" + Order + " " + Heard + "|" + Heard + " " + Order + @")))|" +
        @"what was the " + Order + @" thing (?:(?<outgoing>i (?:said to|told) (?<name>.+))|(?<incoming>(?<name>.+) (?:said to me|told me)))|" +
        @"what were (?:(?<outgoing>my " + Order + @" words to (?<name>.+))|(?<incoming>(?<name>.+) s " + Order + @" words(?: to me)?)))$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex OrderedSpeech();

    [GeneratedRegex(@"^(?:(?:(?<incoming>que m a dit (?<name>.+)|qu est ce que (?<name>.+) m a dit)|" +
        @"(?<outgoing>(?:qu ai je|qu est ce que j ai) dit à (?<name>.+))) en (?<order>premier|dernier)|" +
        @"quels (?:ont été|étaient) (?:(?<incoming>les (?<order>premiers|derniers) mots de (?<name>.+))|" +
        @"(?<outgoing>mes (?<order>premiers|derniers) mots à (?<name>.+))))$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex OrderedSpeechFrench();

    [GeneratedRegex(@"^(?:(?<incoming>(?:what|which) (?:gestures|signals) did i (?:see|receive)(?: from (?<name>.+))?|what did (?<name>.+) signal)|" +
        @"(?<outgoing>(?:what|which) (?:gestures|signals) did i (?:make|send)(?: to (?<name>.+))?|what did i signal to (?<name>.+))|" +
        @"show me (?:the )?(?:gestures|signals)(?: with (?<name>.+))?)$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SignalQuestion();

    [GeneratedRegex(@"^quels (?:gestes|signes|signaux) ai je (?:(?<incoming>(?:vus|reçus)(?: de (?:la part de )?(?<name>.+))?)|" +
        @"(?<outgoing>(?:faits|envoyés)(?: à (?<name>.+))?))$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SignalQuestionFrench();

    private readonly record struct ExchangeQuestion(string Name, string Topic, bool Incoming, bool Outgoing,
        bool French, bool Signals, bool? First)
    {
        internal static ExchangeQuestion? Parse(string text)
        {
            bool french = text.StartsWith("qu ", StringComparison.Ordinal) || text.StartsWith("que ", StringComparison.Ordinal) ||
                text.StartsWith("quels ", StringComparison.Ordinal);
            if (!french && !text.StartsWith("what ", StringComparison.Ordinal) &&
                !text.StartsWith("which ", StringComparison.Ordinal) && !text.StartsWith("show me ", StringComparison.Ordinal))
                return null;
            var separator = french ? " à propos de " : " about ";
            int split = text.IndexOf(separator, StringComparison.Ordinal);
            var query = split < 0 ? text : text[..split];
            var match = (french ? SignalQuestionFrench() : SignalQuestion()).Match(query);
            bool signals = match.Success;
            if (!signals) match = (french ? OrderedSpeechFrench() : OrderedSpeech()).Match(query);
            if (!match.Success && !french) match = SpeechQuestion().Match(query);
            if (!match.Success) return null;
            var name = match.Groups["name"].Value;
            if (name is "you" or "he" or "she" or "they" or "it" or "tu" or "vous" or "il" or "elle" or "lui") return null;
            return new(name, split < 0 ? "" : text[(split + separator.Length)..],
                match.Groups["incoming"].Success, match.Groups["outgoing"].Success, french, signals,
                match.Groups["order"].Value switch { "" => null, "first" or "premier" or "premiers" => true, _ => false });
        }
    }

    private sealed partial class Review
    {
        public Answer SpokenAnswer(ExchangeQuestion question)
        {
            var (name, topic, incoming, outgoing, french, signals, first) = question;
            var terms = CharacterRecall.SignificantWords(topic).Distinct().ToArray();
            var missing = signals ? (french ? "Je ne me souviens d’aucun geste correspondant." : "I don’t remember a matching signal.") :
                french ? "Je ne me souviens d’aucun échange direct correspondant." : "I don’t remember a direct exchange that matches.";
            var importance = new MemorySalience(state, Actor, book.Calendar?.MinutesPerDay ?? 1440);
            var matches = new List<((int Minute, int Revision) Time, string Quote)>(7);
            string? person = null;
            int length = 0;
            // Check identity before filtering by topic or direction. A name
            // shared by two people doesn't become unique when one was silent.
            foreach (var m in CharacterRecall.Candidates(scene, state, null, null))
            {
                bool gesture = m.Kind is "sent-signal" or "observed-signal";
                if (!gesture && m.Kind is not ("said-to" or "heard-from" or "unshared-speech") ||
                    m.SubjectId == Actor || m.ReportedBy != null || m.Confidential && m.Kind != "unshared-speech" ||
                    m.Revision < 0 || m.Revision > state.Revision || m.ObservedAt > state.Minute ||
                    KnowledgeHistory.LearnedMinute(state, m) > state.Minute || string.IsNullOrWhiteSpace(m.Item) || importance.Strength(m) <= 0 ||
                    CharacterReality.Masked(scene, state, m.SubjectId) || !Safe(m.Item)) continue;
                var label = string.IsNullOrWhiteSpace(m.SubjectName) ? null : m.SubjectName;
                if (label != null && !Safe(label)) continue;
                if (name.Length != 0)
                {
                    if (label == null || !(" " + StoryEngine.NormalizeWords(label) + " ").Contains(" " + name + " ", StringComparison.Ordinal))
                        continue;
                    if (person != null && person != m.SubjectId)
                        return new(french ? "Plusieurs personnes portent ce nom. Précisez le nom complet." :
                            "More than one person matches that name. Try the full name or search by topic.");
                    person = m.SubjectId;
                }
                bool received = m.Kind is "heard-from" or "observed-signal";
                if (signals != gesture || incoming && !received || outgoing && received) continue;
                if (topic.Length != 0 && !(terms.Length > 0
                    ? CharacterRecall.SignificantWords(m.Item).ToHashSet().IsSupersetOf(terms)
                    : (" " + StoryEngine.NormalizeWords(m.Item) + " ").Contains(" " + topic + " ", StringComparison.Ordinal)))
                    continue;
                var quote = Describe(m, label, received, signals, french);
                if (!Safe(quote)) continue;
                // Several lines can share one turn. Preserve their order on ties,
                // while delayed observations use the time they reached this reader.
                var time = (KnowledgeHistory.LearnedMinute(state, m), m.Revision);
                int position = matches.FindLastIndex(line => line.Time.CompareTo(time) <= 0) + 1;
                matches.Insert(position, (time, quote));
                length += quote.Length + 2;
                while (matches.Count > (first == null ? 6 : 1) || length > 2402)
                {
                    int drop = first == true ? matches.Count - 1 : 0;
                    length -= matches[drop].Quote.Length + 2;
                    matches.RemoveAt(drop);
                }
            }
            return new(matches.Count == 0 ? missing : string.Join("\n\n", matches.Select(m => m.Quote)));
        }

        private static string Describe(CharacterMemory memory, string? label, bool received, bool signals, bool french)
        {
            // A gesture can be observed from the sidelines. Never imply that it
            // was directed at this observer or that anyone understood its meaning.
            if (signals)
            {
                var by = french
                    ? received ? $"Geste observé de la part de {label ?? "quelqu’un"}" : $"Geste adressé à {label ?? "l’autre personne"}"
                    : received ? $"Signal I saw from {label ?? "someone"}" : $"Signal I sent to {label ?? "the other person"}";
                return $"{by} · {memory.Item}";
            }
            var quote = french
                ? received ? $"{label ?? "Quelqu’un"} m’a dit « {memory.Item} »" : $"J’ai dit à {label ?? "l’autre personne"} « {memory.Item} »"
                : received ? $"{label ?? "Someone"} told me, “{memory.Item}”" : $"I said to {label ?? "the other person"}, “{memory.Item}”";
            if (memory.Kind == "unshared-speech")
                quote += french ? " Je ne sais pas si mon interlocuteur a compris." : " I don’t know whether they understood.";
            return quote;
        }
    }
}
