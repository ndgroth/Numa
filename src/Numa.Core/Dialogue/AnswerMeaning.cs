using System.Text.RegularExpressions;

namespace Numa.Core;

// Paraphrases can select a meaning supplied by the author. All tokens in
// the reply must be accounted for. Do not select by similarity alone.
internal static partial class AnswerMeaning
{
    internal static readonly AnswerOption Ambiguous = new("ambiguous",[]);

    [GeneratedRegex(@"^(?:no[ ,]+(?:i meant? )?|actually[ ,]+|i (?:mean|meant) |on second thought[ ,]+|non[ ,]+|je voulais dire |en fait[ ,]+)",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Change();

    [GeneratedRegex(@"(?:[.,;!—]\s*|\s+(?:but|mais)\s+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Break();

    // This is a report of what happened during ordinary handling, never an
    // instruction to perform the handling. Preserve the full utterance.
    [GeneratedRegex(@" when (?:i|we) (?:lift|raise|lower|turn|push|pull|move|open|close|use) (?:it|them)$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Handling();

    internal static bool Correction(string words) => Change().IsMatch(words.TrimStart());

    private static string Words(string text) => StoryEngine.NormalizeWords(text.ToLowerInvariant()
        .Replace('’','\'').Replace("n't"," not",StringComparison.Ordinal));

    private static string[] Terms(string words) => words.Split(' ',StringSplitOptions.RemoveEmptyEntries)
        .Where(w => w is not ("i" or "a" or "an" or "it" or "is" or "the" or "s" or "of" or "that" or "this" or
            "does" or "do" or "are" or "its" or "certainly" or "definitely" or "really" or "just" or
            "le" or "la" or "les" or "c" or "l" or "est" or "du" or "de" or "ne" or "n"))
        .ToArray();

    // Alternate phrasings belong to this particular answer. Keep them separate
    // so a reply cannot combine unrelated fragments or reverse who did what.
    private sealed record Choice(AnswerOption Option, string[][] Labels)
    {
        internal bool Accepts(string[] cue) => Labels.Any(label => label.AsSpan().IndexOf(cue.AsSpan()) >= 0);
    }

    // Infer ordinal positions from the question the player actually heard.
    // The order of the rule's alternatives can be entirely different.
    private static Choice[] Order(string asked, Choice[] choices)
    {
        if (choices.Length != 2 || Words(asked).Split([" or "," ou "],StringSplitOptions.None)
            is not [var before,var after]) return [];
        Choice? Pick(string half,string other)
        {
            var words = Terms(half).ToHashSet(StringComparer.Ordinal);
            words.ExceptWith(Terms(other));
            var hits = choices.Where(c => c.Labels.Any(words.Overlaps)).ToArray();
            return hits is [var match] ? match : null;
        }
        var a = Pick(before,after);
        var b = Pick(after,before);
        if (a == null || b == null || a == b) return [];
        return [a,b];
    }

    private static string Qualify(string words,ref bool tentative)
    {
        foreach (var phrase in new[] { "i think", "i guess", "i suppose", "probably", "possibly", "perhaps",
            "maybe", "i suspect", "je pense que", "je crois que", "peut être", "il me semble que" })
        {
            if (words.StartsWith(phrase + " ",StringComparison.Ordinal))
            {
                tentative = true;
                return words[(phrase.Length+1)..];
            }
            if (words == phrase || words.EndsWith(" " + phrase,StringComparison.Ordinal))
            {
                tentative = true;
                return words[..^phrase.Length].TrimEnd();
            }
        }
        return words;
    }

    internal static AnswerOption? Interpret(string question, string words, IReadOnlyList<AnswerOption> options, bool authored)
    {
        var spoken = options.Where(o => !o.Signal)
            .Select(o => new Choice(o,o.Phrases.Select(p => Terms(Words(p))).ToArray())).ToArray();
        var choices = spoken.Where(c => c.Option.Outcome == "answered").ToArray();
        if (choices.Length == 0) return null;
        var ordered = Order(question,choices);
        if (ordered.Length == 2 && Words(words) is "yes" or "no" or "that one" or "this one" or "oui" or "non" or "celui là")
            return Ambiguous;

        Choice? selected = null;
        bool tentative = false;
        int clauses = 0;
        var parts = Break().Split(words).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        foreach (var part in parts)
        {
            if (++clauses > 5) return null;
            var text = part.Trim();
            bool correction = Correction(text);
            if (correction || clauses < parts.Length && Words(text) is "no" or "non" or "actually" or "i mean")
            {
                selected = null;
                tentative = false;
                if (!correction) continue;
                text = Change().Replace(text,"",1);
            }
            var clause = Qualify(Words(text),ref tentative);
            // A comma can separate the hedge from the substantive words.
            if (clause.Length == 0) continue;
            // "Fine" alone may express preference, permission or absence of
            // trouble. Only accept it as a contrast with a second assertion.
            var tokens = clause.Split(' ');
            bool Negated(string token) => token is "not" or "pas" ||
                parts.Length > 1 && token is "fine" or "okay";
            bool negative = tokens.Any(Negated);
            if (negative && (!authored || ordered.Length != 2)) return null;
            if (negative)
            {
                if (tokens.Count(Negated) != 1) return null;
                clause = string.Join(' ',tokens.Where(w => !Negated(w)));
            }
            int index = clause switch
            {
                "the first one" or "the first" or "first" or "the former" or "the former one" or
                    "le premier" or "la première" => 0,
                "the second one" or "the second" or "second" or "the latter" or "the latter one" or
                    "le deuxième" or "la deuxième" or "le second" or "la seconde" => 1,
                _ => -1
            };
            Choice? match;
            if (index >= 0)
                match = ordered.ElementAtOrDefault(index);
            else
            {
                foreach (var prefix in new[] { "something s wrong with ","something is wrong with ",
                    "the problem is ","the trouble is ","the problem s ","it s because " })
                    if (clause.StartsWith(prefix,StringComparison.Ordinal)) clause = clause[prefix.Length..];
                var cue = Terms(Handling().Replace(clause,""));
                if (cue.Length == 0 || cue.Any(w => w is "if" or "and" or "or" or "unless" or "never" or "no" or
                    "neither" or "nor" or "et" or "ou" or "si" or "jamais"))
                    return null;
                // A fragment shared with an evasion, partial answer or lie
                // cannot establish a definite answer either.
                var hits = spoken.Where(c => c.Accepts(cue)).Take(2).ToArray();
                if (parts.Length == 1 && hits.Length == 2 && ordered.Length == 2 && hits.All(h => h.Option.Outcome == "answered"))
                    return Ambiguous;
                match = hits is [var hit] && hit.Option.Outcome == "answered" ? hit : null;
            }
            if (match == null) return null;
            if (negative) match = ordered[match == ordered[0] ? 1 : 0];
            if (selected != null && selected != match) return ordered.Length == 2 ? Ambiguous : null;
            selected = match;
        }
        if (selected == null) return null;
        return tentative ? selected.Option with { Outcome="partial", Reply=null } : selected.Option;
    }
}
