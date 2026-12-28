using System.Text.RegularExpressions;
using Numa.Core;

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

    [GeneratedRegex(@"[;—–]\s+(?:(?:\p{Lu}[\p{L}’'-]*\s+){1,3}|(?:he|she|they|we|you|I)\s+)(?:would|could|might|will|may|should)\b",
        RegexOptions.CultureInvariant, 100)]
    private static partial Regex SeparateIntention();

    private static bool Literal(string sentence) =>
        sentence.Length is > 0 and <= 900 && sentence.IndexOfAny(['“','”','"','«','»','‘','?']) < 0 &&
        !Conditional().IsMatch(sentence);

    [GeneratedRegex(@"^(?:" + SourceHandling.Verbs + ")$", Options)]
    internal static partial Regex PlacementVerb();

    internal static SourceHandling? Placement(string sentence, string? paragraph = null)
    {
        // The entire relation must fit an unabridged Studio citation. A
        // neighbouring sentence, remembered act or line of speech cannot place it.
        if (sentence.Length > 190 || SourceHandling.Read(sentence) is not { } relation ||
            !Literal(sentence) || Indirect().IsMatch(sentence) ||
            !CapabilityPreparation.DirectStatement(paragraph, sentence)) return null;
        return relation;
    }

    internal static string? Location(string sentence)
    {
        if (!Literal(sentence))
        {
            // A separate future intention can be conditional even though
            // the arrival before it is definite. Never use the condition
            // itself as a location, or extend this exception to custody.
            if (sentence.Length>900 || sentence.IndexOfAny(['“','”','"','«','»','‘','?'])>=0 ||
                SeparateIntention().Match(sentence) is not { Success:true } boundary ||
                !Literal(sentence[..boundary.Index])) return null;
            sentence=sentence[..boundary.Index].TrimEnd();
        }
        foreach (Match match in Setting().Matches(sentence))
        {
            var name = match.Groups["noun"].Value;
            if (!SourceHandling.IsConcrete(name) || Indirect().IsMatch(sentence.AsSpan(0, match.Index))) continue;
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
        if (!match.Success || match.Index + match.Length > citedLength || !SourceHandling.IsConcrete(match.Groups["noun"].Value))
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
            // A physical contact with personal storage can qualify a held
            // object without granting the container or placing it inside.
            // Keep transfers, purposes and further clauses out of custody.
            if (!SourceHandling.IsConcrete(item)) continue;
            var tail=sentence[(match.Index+match.Length)..];
            if (tail.Length!=0 && (StorageContact().Match(tail) is not { Success:true } contact ||
                !IncidentalActions.IsPersonalStorageName(contact.Groups["support"].Value.ToLowerInvariant()))) continue;
            var prefix = sentence[..match.Index].TrimEnd();
            yield return (prefix[(prefix.LastIndexOf(',') + 1)..].Trim(), item.ToLowerInvariant());
        }
    }

    [GeneratedRegex(@"^(?:" + Custody + ")$", Options)]
    private static partial Regex Holding();

    [GeneratedRegex(@"\A +against +(?:his|her|their|my|our) +(?<support>" + Word + "(?: +" + Word + @"){0,2})\z",Options,100)]
    private static partial Regex StorageContact();
}
