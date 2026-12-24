using System.Globalization;
using System.Text.RegularExpressions;

namespace Numa.Core;

// Reader commentary only. Never copy a private editorial interpretation
// into this type, or use these statements as facts or character memories.
public sealed partial record BehaviorReading(string Kind, string Basis, string EarlierAnchor, string LaterAnchor,
    string Explanation, string? Alternative = null)
{
    internal static IReadOnlyList<string> Kinds { get; } =
        ["concealment","recognition-disclosed","changed-mind","changed-circumstances","conflicting-accounts","purpose-revealed"];
    public static bool SupportedKind(string? kind) => kind != null && Kinds.Contains(kind,StringComparer.Ordinal);

    public string Heading(bool french) => Kind switch
    {
        "concealment" => french ? "Ce qui a été caché" : "What was concealed",
        "recognition-disclosed" => french ? "Une reconnaissance révélée" : "When recognition became known",
        "changed-mind" => french ? "Un changement d’avis" : "A change of mind",
        "changed-circumstances" => french ? "De nouvelles circonstances" : "Changed circumstances",
        "conflicting-accounts" => french ? "Des récits divergents" : "Conflicting accounts",
        "purpose-revealed" => french ? "Une intention révélée" : "A purpose revealed",
        _ => french ? "Une autre lecture" : "Another reading"
    };

    // An attributed explanation is still an account. Disagreement alone
    // cannot establish a lie or the purpose of somebody's earlier behavior.
    public bool SupportedBy(string earlier,string later)
    {
        if (!SupportedKind(Kind) || Basis is not ("stated" or "inferred") ||
            Basis == "inferred" && Kind is "concealment" or "recognition-disclosed" or "purpose-revealed" ||
            Basis == "stated" && Kind == "conflicting-accounts" ||
            !Anchor(earlier,EarlierAnchor) || !Anchor(later,LaterAnchor) ||
            EarlierAnchor.Equals(LaterAnchor,StringComparison.OrdinalIgnoreCase) ||
            Explanation is not { Length: >= 12 and <= 240 } ||
            (Basis == "stated" ? Alternative != null : Alternative is not { Length: >= 8 and <= 180 })) return false;

        var evidence = string.Concat(earlier," ",later);
        var known = Tokens().Matches(evidence).Select(m => m.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ValidLine(Explanation,known) && (Alternative == null ||
            StoryEngine.NormalizeWords(Explanation) != StoryEngine.NormalizeWords(Alternative) &&
            ValidLine(Alternative,known));
    }

    internal static bool Anchor(string source,string anchor) => source is { Length: >= 8 and <= 240 } &&
        anchor is { Length: >= 5 and <= 120 } && anchor == anchor.Trim() && !anchor.Any(char.IsControl) &&
        anchor.Count(char.IsLetterOrDigit) >= 3 && WorldStudy.FindPhrase(source,anchor,StringComparison.Ordinal) >= 0 &&
        source.IndexOf(anchor,StringComparison.Ordinal) == source.LastIndexOf(anchor,StringComparison.Ordinal);

    [GeneratedRegex(@"[\p{L}\p{M}\p{Nd}]+",RegexOptions.CultureInvariant)]
    private static partial Regex Tokens();

    [GeneratedRegex(@"(?:https?://|www\.|\b(?:chapter|chapitre|paragraph|paragraphe|scene id|system prompt)\b)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex Metadata();

    private static bool ValidLine(string line,HashSet<string> known)
    {
        if (line != line.Trim() || line.IndexOfAny(['<','>','{','}','[',']','@']) >= 0 || Metadata().IsMatch(line) ||
            line.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or
                UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)) return false;
        bool grounded = false;
        foreach (Match token in Tokens().Matches(line))
        {
            var word = token.Value;
            if (known.Contains(word))
            {
                if (word.Length >= 4 && !SceneObservation.FunctionWord(word.ToLowerInvariant())) grounded = true;
                continue;
            }
            if (word.Any(char.IsDigit)) return false;
            if (!word.Any(char.IsUpper)) continue;
            // Do not export an extra named participant or place. Permit
            // common sentence openings and pronouns in the two reader locales.
            if (word is not ("I" or "He" or "His" or "She" or "Her" or "They" or "Their" or "It" or "Its" or
                "The" or "A" or "An" or "At" or "By" or "In" or "That" or "This" or "Now" or "Perhaps" or
                "One" or "Earlier" or "Later" or "What" or "When" or "Another" or "Only" or "But" or
                "Il" or "Elle" or "Ils" or "Elles" or "Son" or "Sa" or "Ses" or "Un" or "Une" or "Le" or
                "Les" or "La" or "L" or "Ce" or "Cet" or "Cette" or "Ces" or "On" or "En" or "Au" or "Peut" or "Mais"))
                return false;
        }
        return grounded;
    }

    internal BehaviorReading? Visible(BookEdition book,Reading state,Scene here,string earlier,string later)
    {
        bool Safe(string text) => PassageSafety.Allows(book,here,state,text,approvedOutcome:earlier,visiblePassage:later);
        return SupportedBy(earlier,later) && Safe(Explanation) && (Alternative == null || Safe(Alternative)) ? this : null;
    }
}
