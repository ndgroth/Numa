using System.Text.RegularExpressions;

namespace Numa.Core;

// The same literal relation identifies the named actor, target and support
// during import and when loading an edition. A mention by itself grants nothing.
public sealed partial record SourceHandling(string Actor, string Verb, string Item, string Surface, bool OwnSupport)
{
    public const string Verbs = "rested|rests|set|sets|placed|places|balanced|balances|stood|stands|steadied|steadies";
    private const string Word = @"[\p{L}\d]+(?:[’'-][\p{L}\d]+)*";
    private const string Name = Word + "(?: " + Word + "){0,4}";

    [GeneratedRegex(@"\A(?<actor>" + Name + ") (?<verb>" + Verbs + @") (?:the|an?|their|his|her|my) " +
        @"(?<item>" + Name + @") (?:on|upon|onto) (?<determiner>its|the|an?) (?<surface>" + Name + @")[.!]\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex Placement();

    [GeneratedRegex(@"\b(?:not|no|never|nobody|none|cannot|might|would|could|if|unless|imagine|imagined|pretended|suppose|dreamed|said|thought|reported|without|or|and|but|that|when|while|after|before|until|then|behind|beyond|with|under|through|only|as|inside|locked|guarded|hidden|inaccessible|unreachable)\b|n['’]t\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex Qualified();

    // A physical verb can also take a time, person, body part or idiom.
    // Decline uncertain boundaries instead of cutting a phrase down to fit.
    [GeneratedRegex(@"\b(?:the|a|an|and|or|of|that|who|whose|which|until|without|not|no|he|she|they|we|it|I|" +
        @"was|were|is|are|has|had|will|could|would|out|up|down|away|open|shut|still|here|there|upstairs|downstairs|" +
        @"now|then|today|yesterday|tomorrow|morning|evening|afternoon|night|time|day|moment|minute|hour|year|" +
        @"absence|breath|silence|hands?|arms?|head|face|eyes|gaze|voice|man|woman|child|boy|girl|person|people|thing|" +
        @"thoughts?|mind|idea|dream|truth|future|past|hope|fear|doubt|anger|love|grudge|secret|memory|promise|belief|" +
        @"question|answer|opinion|conversation|meeting|chance|opportunity|decision|plan|look|step|turn|way|place|" +
        @"power|attention|responsibility|burden|pain|news|refusal|weight|ground)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Uncertain();

    public static bool IsConcrete(string noun) =>
        noun.Length is >= 2 and <= 60 && noun.Any(char.IsLetter) && !Uncertain().IsMatch(noun);

    public static SourceHandling? Read(string sentence)
    {
        if (sentence.Length is < 12 or > 240 || Qualified().IsMatch(sentence)) return null;
        var match = Placement().Match(sentence);
        if (!match.Success) return null;
        var actor = match.Groups["actor"].Value;
        var item = match.Groups["item"].Value;
        var surface = match.Groups["surface"].Value;
        if (!IsConcrete(item) || !IsConcrete(surface) ||
            item.Equals(surface, StringComparison.OrdinalIgnoreCase)) return null;
        return new(actor, match.Groups["verb"].Value, item, surface,
            match.Groups["determiner"].Value.Equals("its", StringComparison.OrdinalIgnoreCase));
    }
}
