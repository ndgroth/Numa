using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Numa.Web.Services;
using Numa.Core;

namespace Numa.BookStudio;

public static partial class ProfileAnalysis
{
    // Use the same keys for the score, the editor and an explicit measurement.
    // Older manuscripts can also give a general rating for a social quality.
    private static string? MeasurementKey(string words, bool directed)
    {
        var key = words.ToLowerInvariant() switch
        {
            "energy level" => "energy", "pain level" => "pain", "stamina" => "endurance",
            var name => Key(name)
        };
        if (key is "relief" or "happiness") return key;
        if (ProfileCharacteristic.Find(key) is not { } trait) return null;
        if (trait.Directed == directed) return trait.Key;
        return trait.Key is "anger" or "fear" or "authority" or "submissiveness" or "coerciveness" or
            "contempt" or "cruelty" or "sadism" or "haughtiness" or "dismissiveness" or "trust" or "respect" or
            "kindness" or "affection" or "loyalty" or "jealousy" or "resentment" or "suspicion" ? trait.Key : null;
    }

    private static string? Disposition(string state) => state switch
    {
        "brave" or "courageous" => "courage", "determined" or "resolute" => "determination",
        "resilient" => "resilience", "self-controlled" => "selfControl", "resourceful" => "resourcefulness",
        "skilled at deduction" or "skilled in deduction" => "deduction",
        "curious" or "inquisitive" => "curiosity", "skeptical" or "sceptical" => "skepticism",
        "imaginative" => "imagination", "mischievous" => "mischief", "ambitious" => "ambition",
        "greedy" or "avaricious" => "greed", "reckless" or "foolhardy" => "recklessness",
        "dutiful" or "conscientious about duty" => "duty", "honourable" or "honorable" => "honour",
        "proud" => "pride", "vain" => "vanity", "secretive" => "secrecy",
        "remorseful" or "full of remorse" or "remorse" => "remorse", "hopeful" or "full of hope" => "hope",
        _ => null
    };

    // A named encounter supplies evidence for that chapter and direction only.
    // A bare adjective or the presence of a second person supplies no target.
    private static readonly FrozenDictionary<string, string> Attitudes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["was grateful to"] = "gratitude", ["is grateful to"] = "gratitude", ["felt grateful to"] = "gratitude",
            ["depended on"] = "dependence", ["depends on"] = "dependence",
            ["was attracted to"] = "attraction", ["is attracted to"] = "attraction",
            ["felt compassion for"] = "compassion", ["showed compassion for"] = "compassion",
            ["was protective of"] = "protectiveness", ["is protective of"] = "protectiveness",
            ["wanted to protect"] = "protectiveness", ["wants to protect"] = "protectiveness",
            ["forgave"] = "forgiveness", ["forgives"] = "forgiveness",
            ["was prejudiced against"] = "prejudice", ["is prejudiced against"] = "prejudice",
            ["envied"] = "envy", ["envies"] = "envy",
            ["competed with"] = "rivalry", ["competes with"] = "rivalry",
            ["sought revenge on"] = "revenge", ["wanted revenge on"] = "revenge",
            ["sought revenge against"] = "revenge", ["seeks revenge on"] = "revenge",
            ["deceived"] = "deception", ["deceives"] = "deception", ["lied to"] = "deception",
            ["manipulated"] = "manipulation", ["manipulates"] = "manipulation"
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly Regex NamedAttitude = new(Subject + "(?<phrase>" +
        string.Join('|', Attitudes.Keys.Select(Regex.Escape)) + ") (?<target>" + Name + ")$",
        Options, TimeSpan.FromMilliseconds(100));
}
