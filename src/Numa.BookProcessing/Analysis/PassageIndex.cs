using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

// Indices are local to one exact passage, in source order. The selector
// cannot supply new wording, join fragments or disambiguate a repeated cue.
internal static partial class PassageIndex
{
    private const int PhraseLimit=120;
    private const int ChoiceLimit=8;

    internal static IReadOnlyList<string> Phrases(string text)
    {
        if (text is not {Length:>=8 and <=4096}) return [];
        var choices=new List<string>();
        foreach (var sentence in FullBookCompiler.Sentences(text))
        {
            if (sentence.Trim().Length<=PhraseLimit) Add(sentence);
            else
            {
                foreach (var clause in Clauses().Split(sentence))
                {
                    if (clause.Length<=PhraseLimit) Add(clause);
                    // A long negative clause is safer to leave unindexed
                    // than to offer its predicate without its qualification.
                    else if (!Negation().IsMatch(clause)) Divide(clause);
                }
            }
        }
        return StudioSource.Sample(choices,ChoiceLimit);

        void Add(string piece)
        {
            var phrase=piece.Trim();
            if (phrase.Length<=PhraseLimit && phrase.Any(char.IsLetter) &&
                LiteraryCue.Anchored(text,phrase) && PerspectiveEvidence.UniqueCue(text,phrase))
                choices.Add(phrase);
        }

        void Divide(string clause)
        {
            int start=0,end=0;
            foreach (var word in Words().EnumerateMatches(clause))
            {
                if (word.Index+word.Length-start>PhraseLimit)
                {
                    Add(clause[start..end]);
                    start=word.Index;
                }
                end=word.Index+word.Length;
                if (end-start>=36 && clause[end-1] is ',' or '—' or '–' or '，')
                {
                    Add(clause[start..end]);
                    start=end;
                }
            }
            Add(clause[start..end]);
        }
    }

    [GeneratedRegex(@"(?<=[;:；。！？”])\s+|[\r\n]+",RegexOptions.CultureInvariant)]
    private static partial Regex Clauses();

    [GeneratedRegex(@"\S+",RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    [GeneratedRegex(@"\b(?:not|no|never|neither|nor|nothing|none|nobody|cannot|without|ne|non|pas|jamais|aucun|aucune|rien|sans|ni)\b|\bn['’]|n['’]t\b",
        RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex Negation();
}
