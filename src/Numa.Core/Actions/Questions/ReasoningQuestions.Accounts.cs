namespace Numa.Core;

public static partial class ReasoningQuestions
{
    private sealed partial class Review
    {
        private Answer? AccountAnswer(string text)
        {
            const string begin = "has ", end = " been reliable";
            var split = text.IndexOf(" about ",StringComparison.Ordinal);
            var question = split < 0 ? text : text[..split];
            var kind = question switch
            {
                "which accounts conflict" or "which reports conflict" or "which accounts disagree" => "conflict",
                "what did i see for myself" or "what did i observe directly" or "what have i seen for myself" => "direct",
                "who told me" or "who gave me a report" or "who sent me a report" => "source",
                "which reports are out of date" or "which accounts are out of date" or "which reports have expired" => "stale",
                _ when question.StartsWith(begin,StringComparison.Ordinal) && question.EndsWith(end,StringComparison.Ordinal)
                    && question.Length > begin.Length + end.Length => "reliability",
                _ => null
            };
            if (kind == null) return null;
            var subject = split < 0 ? "" : text[(split+7)..];
            var terms = CharacterRecall.SignificantWords(subject).ToArray();
            bool Matches(AccountReview.Entry entry)
            {
                if (subject.Length == 0) return true;
                var words = entry.Row.Topic + " " + entry.Memory.Item;
                return terms.Length > 0 ? CharacterRecall.SignificantWords(words).ToHashSet().IsSupersetOf(terms)
                    : (" " + StoryEngine.NormalizeWords(words) + " ").Contains(" " + subject + " ",StringComparison.Ordinal);
            }

            var entries = AccountReview.Entries(book,scene,state);
            if (kind == "reliability") return ReliabilityAnswer(entries,question[begin.Length..^end.Length],Matches);
            var matches = entries.Where(Matches);
            if (kind == "conflict")
            {
                // Include both accounts even if a search word occurs in just
                // one version, or several people repeated the same version.
                var pairs = matches.Where(e => e.Rival != null).DistinctBy(e => e.Row.Topic)
                    .Select(e => (e.Row, Other: entries.FirstOrDefault(b => b.Memory == e.Rival)?.Row))
                    .Where(pair => pair.Other != null).Take(3)
                    .Select(pair => $"{pair.Row.Text}\n{pair.Other!.Text}");
                return new(Join(pairs,"I don't recall any conflicting accounts that match."));
            }
            return kind switch
            {
                "direct" => new(Join(matches.Where(e => e.Row.Direct).Select(e => e.Row.Text),
                    "I don't recall observing that myself.")),
                "source" => new(Join(matches.Where(e => !e.Row.Direct).Select(e => e.Row.Text),
                    "I don't recall anyone reporting that to me.")),
                _ => new(Join(matches.Where(e => e.Row.Stale).Select(e => e.Row.Text),
                    "I don't recall a matching account that's out of date."))
            };
        }

        private Answer ReliabilityAnswer(AccountReview.Entry[] entries, string name, Func<AccountReview.Entry,bool> matches)
        {
            const string missing = "I haven't checked enough reports to judge that.";
            var speakers = entries.Where(e => e.Row.Speaker is { } label && e.Memory.ReportedBy != null &&
                (" " + StoryEngine.NormalizeWords(label) + " ").Contains(" " + name + " ",StringComparison.Ordinal)).ToArray();
            var people = speakers.Select(e => e.Memory.ReportedBy!).Distinct().ToArray();
            if (people.Length > 1) return new("More than one person matches that name. Try their full name.");
            if (people is not [var person]) return new(missing);
            var topics = speakers.Where(matches).Select(e => e.Row.Topic).Distinct().ToArray();
            if (topics.Length > 1) return new("I've heard reports on several subjects. Which one do you mean?");
            if (topics is not [var topic]) return new(missing);

            // Reuse the same check as the decision engine, limited to records
            // suitable for this reader. Don't link an unrecognised alias.
            var personal = state with { CharacterMemories = entries.Where(e => e.Row.Direct || speakers.Contains(e))
                .Reverse().Select(e => e.Memory).ToList() };
            var lines = new List<string>();
            foreach (bool company in new[] { true, false })
            {
                var (matched,total) = KnowledgeHistory.VerificationCounts(personal,Actor,person,topic,company);
                if (total == 0) continue;
                var context = company ? "With others present" : "Without visible company";
                var result = matched == 1 ? "matched" : "disagreed with";
                lines.Add(total == 1 ? $"{context}, the report about {topic} {result} my later check."
                    : $"{context}, {matched} of {total} reports about {topic} matched my later checks.");
            }
            return new(Join(lines,missing));
        }
    }
}
