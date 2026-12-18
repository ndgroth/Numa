using System.Text.RegularExpressions;

namespace Numa.BookStudio;

// Editorial hints never become runtime permissions. A citation in a different
// sentence of the same paragraph cannot close a missing rule.
internal static partial class RuleCoverage
{
    internal const string Instructions="""

        Look for unmodelled consequences anywhere in the supplied evidence, in its original language.
        Check repeated triggers, thresholds, permissions, exceptions, delayed or reversible effects, transfer
        and decay. Use the existing rule or situation fields only where justified by the exact source words.
        A simile, question, someone else's belief or a hypothetical is insufficient evidence.
        """;

    [GeneratedRegex(@"(?i)\b(?:each time|every time|whenever|only (?:if|when|after)|unless|as long as|until|requires?|cannot .{1,60} without|if .{1,120}(?:,| then )|chaque fois que|dès que|uniquement (?:si|quand|après)|à moins que|tant que|jusqu[’']à|nécessite|ne .{1,60} sans|si .{1,120}(?:,| alors ))",RegexOptions.NonBacktracking|RegexOptions.CultureInvariant)]
    private static partial Regex Condition();

    [GeneratedRegex(@"(?i)\b(?:after|within|every|once per|au bout de|après|tous les|toutes les|au moins|at least|more than|plus de)\s+(?:\d+|one|two|three|four|five|un|une|deux|trois|quatre|cinq)\s+\p{L}+",RegexOptions.NonBacktracking|RegexOptions.CultureInvariant)]
    private static partial Regex Threshold();

    internal static IEnumerable<(string Kind,int Offset,string Quote)> Missing(string text,IReadOnlySet<string>? evidence)
    {
        if(string.IsNullOrWhiteSpace(text)) yield break;
        int offset=0;
        while(offset<text.Length)
        {
            int end=text.IndexOfAny(['.','!','?','\n','。','！','？'],offset);
            int next=end<0?text.Length:end+1;
            var sentence=text[offset..next].Trim();
            int start=offset;
            offset=next;
            if(sentence.Length is <12 or >1200 || sentence.EndsWith('?') || sentence.EndsWith('？')) continue;
            var trigger=Condition().Match(sentence);
            var kind="Conditional effect";
            if(!trigger.Success)
            {
                trigger=Threshold().Match(sentence);
                kind="Timing or threshold";
            }
            if(!trigger.Success || evidence!=null && evidence.Any(q=>q.Length>=8 &&
                (q.Contains(sentence,StringComparison.Ordinal) || sentence.Contains(q,StringComparison.Ordinal)))) continue;
            int first=Math.Clamp(trigger.Index-65,0,Math.Max(sentence.Length-240,0));
            int last=Math.Min(sentence.Length,first+240);
            if(char.IsLowSurrogate(sentence[first])) first++;
            if(char.IsHighSurrogate(sentence[last-1])) last--;
            yield return (kind,text.IndexOf(sentence,start,StringComparison.Ordinal)+first,sentence[first..last]);
        }
    }
}
