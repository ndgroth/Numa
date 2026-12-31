using System.Text.RegularExpressions;

namespace Numa.Core;

// Keep punctuation until after matching. A bare answer, signed quantity,
// decimal number or action with a condition cannot select a menu position.
internal readonly partial record struct MenuReference(Index Position, bool French, bool Only = false)
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    [GeneratedRegex(@"^(?:(?:(?:i\s+)?(?:choose|pick|select|take)|i(?:['’]ll|\s+will)\s+take|i(?:['’]d|\s+would)\s+like)\s+)?" +
        @"(?:(?<article>the)\s+)?(?:(?<noun>option|choice)\s+(?:number\s+|#\s*)?(?<slot>[1-4]|one|two|three|four)" +
        @"|(?<only>only)\s+(?:displayed\s+)?(?:choice|option)" +
        @"|(?:(?<slot>first|second|third|fourth|1st|2nd|3rd|4th)|(?<last>last)|(?<previous>penultimate|second[- ]to[- ]last))" +
        @"(?<noun>\s+(?:(?:displayed\s+)?(?:option|choice)|one))?)(?:,?\s+please)?[.!?]?$", Options)]
    private static partial Regex English();

    private const string Last = @"derni(?:er|[èe]re)";
    [GeneratedRegex(@"^(?:(?:je\s+)?(?:choisis|choisir|prends|prendre|s[ée]lectionne|s[ée]lectionner|voudrais)\s+|j['’]aimerais\s+)?" +
        @"(?:(?<noun>(?:l['’])?option|(?:le\s+)?choix)\s+(?:num[ée]ro\s+|n[°º]\s*|#\s*)?(?<slot>[1-4]|un|une|deux|trois|quatre)" +
        @"|(?:(?:le|la)\s+)?(?<only>seule?)\s+(?:option|choix)" +
        @"|(?:(?:(?<article>le|la)\s+)?(?:(?<slot>premier|premi[èe]re|deuxi[èe]me|seconde?|troisi[èe]me|quatri[èe]me|1er|1re|[2-4](?:e|[èe]me))" +
        @"|(?<last>" + Last + @")|(?<previous>p[ée]nulti[èe]me))|(?<article>l['’])?(?<previous>avant[-‑ ]" + Last + @"))" +
        @"(?<noun>\s+(?:option|choix))?)" +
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
        if (match.Groups["only"].Success) return new(Index.Start, french, Only: true);
        var slot = match.Groups["slot"].Value.ToLowerInvariant().Replace('è','e');
        // An ordinal needs either a noun or a definite article. This keeps
        // bare numbers and phrases such as "take first" out of the menu.
        if (!match.Groups["noun"].Success && !match.Groups["article"].Success) return null;
        if (match.Groups["last"].Success) return new(^1, french);
        if (match.Groups["previous"].Success) return new(^2, french);
        int index = slot switch
        {
            ['1', ..] or "one" or "first" or "un" or "une" or "premier" or "premiere" => 0,
            ['2', ..] or "two" or "second" or "deux" or "deuxieme" or "seconde" => 1,
            ['3', ..] or "three" or "third" or "trois" or "troisieme" => 2,
            ['4', ..] or "four" or "fourth" or "quatre" or "quatrieme" => 3,
            _ => -1
        };
        return index >= 0 ? new(index, french) : null;
    }

    // Resolve against the visible page, marker or clarification, never the
    // full action pool. The last row of a short page need not be row four.
    internal T? Select<T>(IReadOnlyList<T>? displayed, int limit = StoryEngine.MaximumSuggestions) where T : class
    {
        if (displayed is not { Count: > 0 } || displayed.Count > limit || Only && displayed.Count != 1)
            return null;
        var offset = Position.GetOffset(displayed.Count);
        return offset >= 0 && offset < displayed.Count ? displayed[offset] : null;
    }

    internal string Question => French ? "Vous voulez dire cette option ?" : "Do you mean this displayed choice?";
    internal string Missing => French ? "Nommez une option affichée." : "Name one of the displayed choices.";
}

public static partial class ReaderIntentions
{
    internal static void ConfirmMenuReference(MenuReference reference, IReadOnlyList<StoryAction> allowed,
        IReadOnlyList<string>? displayed)
    {
        var choice = reference.Select(displayed);
        if (choice != null && allowed.FirstOrDefault(c => c.Id == choice) is { } pick &&
            !ReadingControls.Utility(pick) && SafeLabel(allowed,pick))
            throw new ClarificationNeeded([pick.Label], reference.Question);
        throw new InvalidOperationException(reference.Missing);
    }
}
