using System.Text.RegularExpressions;

namespace Numa.BookStudio;

// The offline pass recognises how the text introduces a detail. Names come
// from this passage, never from a catalogue shared between manuscripts.
internal static partial class SourcePhrases
{
    private const string Custody = "held|carried|clutched|holds|carries|clutches";
    internal const string Handling = Custody +
        "|read|opened|closed|signed|took|found|saw|noticed|examined|inspected|studied|lifted|handled|touched|adjusted|checked|picked up";
    private const string Word = @"\p{L}[\p{L}\p{M}\d]*(?:[-’']\p{L}[\p{L}\p{M}\d]*)*";
    private const string Phrase = @"(?<noun>" + Word + "(?: +" + Word + @"){0,3}?)";
    private const string Article = @"(?<article>the|a|an|his|her|their|my|our|this|that) +";
    private const string Boundary = @"(?=$|[.,!;:…—]| +(?:in|on|at|by|from|under|beside|against|near|with|into|onto|to|through|" +
        @"over|for|along|across|below|towards?|above|behind|after|when|before|and|but|while|twice|again)\b)";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // A stated intention to keep something can be remembered. It is
    // never evidence of custody and does not create a pickup action.
    [GeneratedRegex(@"\b(?<verb>" + Handling + @"|looked at|watched|said (?:she|he|they|we|I) would keep) +" +
        Article + Phrase + Boundary, Options, 100)]
    private static partial Regex DirectObject();

    [GeneratedRegex(@"^" + Article + Phrase +
        @"(?= +(?:(?:lay|lies|rested|rests|sat|stood|hung|hangs) +(?:on|in|by|beside|under|above|from|against)|" +
        @"felt like\b.{1,70}\bin (?:her|his|their|my) hands?)\b)", Options, 100)]
    private static partial Regex VisibleSubject();

    [GeneratedRegex(@"(?:^(?:at|inside|in|within)|\b(?:stood|sat|waited|stayed|worked|lived|arrived|remained) +(?:at|inside|in|within)|\b(?:stepped|walked|went|came) +into|\bentered) +(?:" +
        Article + ")?" + Phrase + Boundary, Options, 100)]
    private static partial Regex Setting();

    // Exclude reported, hypothetical or figurative mentions. A later
    // comparison can still describe a literal object at the start of a line.
    [GeneratedRegex(@"\b(?:as if|as though|like|if|unless|without|neither|no|never|not|nothing|nobody|none|cannot|can|could|would|should|might|may|perhaps|almost|used to|imagined?|dream(?:t|ed)?|pictured|remembered|recalled|supposed|pretended|wished|wanted|planned|thought|said|told|claimed|reported|heard that|picture of|photograph of|drawing of)\b|n['’]t\b", Options, 100)]
    private static partial Regex Indirect();

    [GeneratedRegex(@"\b(?:if|unless|provided that|as though|as if)\b", Options, 100)]
    private static partial Regex Conditional();

    // A physical verb can also take a time, person, body part or idiom.
    // Decline uncertain boundaries instead of cutting a phrase down to fit.
    [GeneratedRegex(@"\b(?:the|a|an|and|or|of|that|who|whose|which|until|without|not|no|he|she|they|we|it|I|" +
        @"was|were|is|are|has|had|will|could|would|out|up|down|away|open|shut|still|here|there|upstairs|downstairs|" +
        @"now|then|today|yesterday|tomorrow|morning|evening|afternoon|night|time|day|moment|minute|hour|year|" +
        @"absence|breath|silence|hands?|arms?|head|face|eyes|gaze|voice|man|woman|child|boy|girl|person|people|thing|" +
        @"thoughts?|mind|idea|dream|truth|future|past|hope|fear|doubt|anger|love|grudge|secret|memory|promise|belief|" +
        @"question|answer|opinion|conversation|meeting|chance|opportunity|decision|plan|look|step|turn|way|place|" +
        @"power|attention|responsibility|burden|pain|news|refusal|weight|ground)\b", Options, 100)]
    private static partial Regex Uncertain();

    private static bool Literal(string sentence) =>
        sentence.Length is > 0 and <= 900 && sentence.IndexOfAny(['“','”','"','«','»','‘','?']) < 0 &&
        !Conditional().IsMatch(sentence);

    private static bool Concrete(string noun) =>
        noun.Length is >= 2 and <= 60 && !Uncertain().IsMatch(noun);

    internal static string? Location(string sentence)
    {
        if (!Literal(sentence)) return null;
        foreach (Match match in Setting().Matches(sentence))
        {
            var name = match.Groups["noun"].Value;
            if (!Concrete(name) || Indirect().IsMatch(sentence.AsSpan(0, match.Index))) continue;
            // A bare name needs a proper-name cue ("at West Lock").
            if (match.Groups["article"].Success || char.IsUpper(name[0]))
                return char.ToUpperInvariant(name[0]) + name[1..];
        }
        return null;
    }

    internal static string? Observation(string sentence, int citedLength)
    {
        if (!Literal(sentence)) return null;
        var match = VisibleSubject().Match(sentence);
        if (!match.Success) match = DirectObject().Match(sentence);
        if (!match.Success || match.Index + match.Length > citedLength || !Concrete(match.Groups["noun"].Value))
            return null;
        if (Indirect().IsMatch(sentence.AsSpan(0, match.Index))) return null;
        var noun = match.Groups["noun"].Value;
        return match.Groups["article"].Value.Equals("the", StringComparison.OrdinalIgnoreCase) ? "the " + noun : noun;
    }

    internal static IEnumerable<(string Subject, string Item)> Held(string quote)
    {
        // Studio citations may end at a word boundary in the middle of a
        // longer noun or a conditional. Only use complete statements.
        if (!Literal(quote) || quote[^1] is not ('.' or '!') || quote.EndsWith("...", StringComparison.Ordinal)) yield break;
        foreach (var sentence in quote.Split(['.', '!'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Indirect().IsMatch(sentence)) continue;
            var match = DirectObject().Match(sentence);
            if (!match.Success || !Holding().IsMatch(match.Groups["verb"].Value)) continue;
            var item = match.Groups["noun"].Value;
            // A qualifying clause may describe a favour, a position, or a
            // subsequent transfer. Require an unqualified custody statement.
            if (!Concrete(item) || match.Index + match.Length != sentence.Length) continue;
            var prefix = sentence[..match.Index].TrimEnd();
            yield return (prefix[(prefix.LastIndexOf(',') + 1)..].Trim(), item.ToLowerInvariant());
        }
    }

    [GeneratedRegex(@"^(?:" + Custody + ")$", Options)]
    private static partial Regex Holding();
}
