namespace Numa.BookStudio;

internal static partial class SourceRecurrences
{
    // Nominate recurring phrases within one character's cited passages.
    // They never determine what happened, or whether the character knows it.
    internal static string[][] Topics(IReadOnlyList<string> quotes,IEnumerable<string> people)
    {
        var names = people.SelectMany(n => Word().Matches(n).Select(m => m.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> Phrases(string text)
        {
            var words = Word().Matches(text);
            for (int start = 0; start < words.Count; start++)
            {
                if (names.Contains(words[start].Value)) continue;
                int substantial = 0;
                for (int i = start; i < words.Count && i < start+4; i++)
                {
                    var word = words[i];
                    if (names.Contains(word.Value) || i > start && word.Index != words[i-1].Index+words[i-1].Length+1 ||
                        i > start && text[word.Index-1] != ' ') break;
                    if (StopWords.Contains(word.Value.ToLowerInvariant()) || word.Length < 2) continue;
                    if (++substantial < 2) continue;
                    var phrase = text[words[start].Index..(word.Index+word.Length)];
                    if (phrase.Length is >= 6 and <= 80) yield return phrase;
                }
            }
        }
        var phrases = quotes.Select(q => Phrases(q).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()).ToArray();
        var counts = phrases.SelectMany(list => list)
            .GroupBy(p => p,StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key,g => g.Count(),StringComparer.OrdinalIgnoreCase);
        return phrases.Select(list =>
        {
            var chosen = new List<string>();
            foreach (var phrase in list.Where(p => counts[p] >= 2).OrderByDescending(p => counts[p]).ThenByDescending(p => p.Length))
            {
                if (chosen.Any(p => p.Contains(phrase,StringComparison.OrdinalIgnoreCase) ||
                    phrase.Contains(p,StringComparison.OrdinalIgnoreCase))) continue;
                chosen.Add(phrase);
                if (chosen.Count == 3) break;
            }
            return chosen.ToArray();
        }).ToArray();
    }
}
