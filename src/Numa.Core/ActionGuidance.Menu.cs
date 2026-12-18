using System.Text.RegularExpressions;

namespace Numa.Core;

// Keep punctuation until after matching. A bare answer, signed quantity,
// decimal number or action with a condition cannot select a menu position.
internal readonly partial record struct MenuReference(int Index, bool French)
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    [GeneratedRegex(@"^(?:(?:i\s+)?(?:choose|pick|select)\s+)?(?:the\s+)?(?:(?:option|choice)\s+(?:number\s+|#\s*)?(?<slot>[1-4]|one|two|three|four)|(?<slot>first|second|third|fourth)\s+(?:option|choice|one))(?:,?\s+please)?[.!?]?$", Options)]
    private static partial Regex English();

    private const string Ordinal = @"(?<slot>premier|premi[èe]re|deuxi[èe]me|seconde?|troisi[èe]me|quatri[èe]me)";
    [GeneratedRegex(@"^(?:(?:je\s+)?(?:choisis|choisir|prends|prendre|sélectionne|sélectionner)\s+)?" +
        @"(?:(?:(?:l['’])?option|(?:le\s+)?choix)\s+(?:num[ée]ro\s+|n[°º]\s*|#\s*)?(?<slot>[1-4]|un|une|deux|trois|quatre)" +
        @"|(?:le|la)\s+" + Ordinal + @"(?:\s+(?:option|choix))?|" + Ordinal + @"\s+(?:option|choix))" +
        @"(?:\s*,?\s+(?:s['’]il\s+(?:te|vous)\s+pla[iî]t|svp|stp))?\s*[.!?]?$", Options)]
    private static partial Regex FrenchPattern();

    internal static MenuReference? Parse(string input)
    {
        if (input.Length is 0 or > 160 || input.Any(char.IsControl)) return null;
        var text = input.Trim();
        var match = English().Match(text);
        bool french = !match.Success;
        if (french) match = FrenchPattern().Match(text);
        if (!match.Success) return null;
        int index = match.Groups["slot"].Value.ToLowerInvariant().Replace('è','e') switch
        {
            "1" or "one" or "first" or "un" or "une" or "premier" or "premiere" => 0,
            "2" or "two" or "second" or "deux" or "deuxieme" or "seconde" => 1,
            "3" or "three" or "third" or "trois" or "troisieme" => 2,
            "4" or "four" or "fourth" or "quatre" or "quatrieme" => 3,
            _ => -1
        };
        return index >= 0 ? new(index, french) : null;
    }

    internal string Question => French ? "Vous voulez dire cette option ?" : "Do you mean this displayed choice?";
    internal string Missing => French ? "Nommez une option affichée." : "Name one of the displayed choices.";
}

public static partial class ReaderIntentions
{
    internal static void ConfirmMenuReference(MenuReference reference, IReadOnlyList<StoryAction> allowed,
        IReadOnlyList<string>? displayed)
    {
        var choice = displayed?.ElementAtOrDefault(reference.Index);
        if (choice != null && allowed.FirstOrDefault(c => c.Id == choice) is { } pick &&
            !ReadingControls.Utility(pick) && SafeLabel(allowed,pick))
            throw new ClarificationNeeded([pick.Label], reference.Question);
        throw new InvalidOperationException(reference.Missing);
    }
}
