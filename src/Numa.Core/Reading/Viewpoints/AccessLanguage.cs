using System.Text.RegularExpressions;

namespace Numa.Core;

// Compatibility for English passages that describe a restriction without a set
// of state assertions. Learn the subject from the text, never from internal IDs.
internal static partial class AccessLanguage
{
    internal static bool Conflicts(BookEdition book, Scene scene, Reading state, string candidate,
        string passage, string? approved)
    {
        if (!Opening().IsMatch(candidate)) return false;
        var conditions = SceneContinuity.VisibleConditions(book,scene,state)
            .Concat(FactVisibility.ForPrompt(book,scene,state).Where(f => f.Kind == "condition").Select(f => f.Label)).ToArray();
        var restricted = Subjects(conditions,Restriction());
        var current = Subjects(conditions,Opened());
        if (approved is not null) current.UnionWith(Subjects([approved],Opened()));
        foreach (var subject in Subjects([passage],Restriction()))
            if (!current.Any(name => SameSubject(name,subject))) restricted.Add(subject);
        if (restricted.Count == 0) return false;

        foreach (var subject in Subjects([candidate],Opened()))
        {
            if (restricted.Contains(subject)) return true;
            if (current.Contains(subject)) continue;
            if (restricted.Count == 1 && subject is "it" or "lock" or "latch" or "bolt") return true;
            // A short form is useful only when the context resolves it.
            if (restricted.Any(name => SameSubject(name,subject)) && !current.Any(name => SameSubject(name,subject))) return true;
        }
        return false;
    }

    private static bool SameSubject(string a, string b) =>
        a == b || a.EndsWith(" " + b,StringComparison.Ordinal) || b.EndsWith(" " + a,StringComparison.Ordinal);

    private static HashSet<string> Subjects(IEnumerable<string> descriptions, Regex pattern)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var clause in descriptions.SelectMany(PassageSafety.Assertions))
        foreach (Match match in pattern.Matches(clause))
            result.Add(match.Groups["subject"].Value.ToLowerInvariant());
        return result;
    }

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Restricted = @"\b(?:locked|bolted|padlocked|barred|sealed|latched|deadlocked)\b";
    private const string Article = @"(?:(?:the|a|an|this|that|my|his|her|their)\s+)?";
    private const string Subject = @"\b(?<subject>[\p{L}\p{M}\d-]+(?:\s+[\p{L}\p{M}\d-]+){0,3}?)\b";
    private const string Link = @"(?:is|was|were|are|stays?|stayed|remains?|remained|kept|stood|had been|has been)";
    private const string End = @"(?=$|[\p{P}]|\s+(?:in|on|by|and|at|beside|near|with|to|for|as|then|before|after|from|under|above|behind|against)\b)";
    private const string Open = @"\b(?:opens?|opened|opening|unlocks?|unlocked|unbolts?|unbolted|unlatched|unlatches)\b";

    [GeneratedRegex(Article + Subject + @"\s+" + Link + @"\s+(?:still |firmly |tightly |securely )?" +
        Restricted + "|" + Restricted + @"\s+" + Subject + End, Options)]
    private static partial Regex Restriction();

    [GeneratedRegex(Open + @"|\b(?:ajar|swung (?:inwards?|outwards?)|gave way)\b",Options)]
    private static partial Regex Opening();

    [GeneratedRegex(Open + @"\s+" + Article + Subject + End + "|" +
        Article + Subject + @"\s+(?:(?:" + Link + @"|swung|clicked|slid|sprang)\s+)?(?:wide |now |still )?(?:" +
        Open + @"(?!\s+(?:the|a|an|it)\b)|ajar|swung (?:inwards?|outwards?)|gave way)\b",Options)]
    private static partial Regex Opened();
}
