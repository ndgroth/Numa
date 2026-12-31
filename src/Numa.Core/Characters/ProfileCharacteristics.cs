using System.Collections.Frozen;
using System.Text;

namespace Numa.Core;

public enum ProfileLayer { Personality, Physical, Emotion, Relationship }

// The editor and passage reader share one vocabulary. A definition describes
// what to rate, never a starting score for a character or an edition.
public sealed record ProfileCharacteristic(string Key, string Label, string Group, string? Description, bool Directed = false)
{
    // The fifth layer, the situation, is read from the current encounter.
    // It never becomes an enduring trait on the character.
    public ProfileLayer Layer => Directed ? ProfileLayer.Relationship : Group switch
    {
        "Feelings" => ProfileLayer.Emotion,
        "Body" or "Appearance and expression" => ProfileLayer.Physical,
        _ => ProfileLayer.Personality
    };

    public static bool IsMomentary(string trait) => trait is
        "pain" or "energy" or "anger" or "fear" or "happiness" or
        "grief" or "excitement" or "shame" or "anxiety" or "relief" or "amusement" or "embarrassment" or "attention" or
        "hope" or "remorse";

    // A listener can hear a direct statement about these traits. A tone,
    // appearance or another participant's conduct cannot establish them.
    public bool DynamicRelationship => Group == "Relationship dynamics";
    public bool RequiresExplicitEvidence => DynamicRelationship || Group is "Body" or "Appearance and expression" or "Motives" ||
        Key is "promiscuity" or "attraction" or "domination" or "sadism" or "desireToInflictPain" or
            "deception" or "manipulation" or "revenge";

    public static IReadOnlyList<ProfileCharacteristic> Defaults { get; } =
    [
        new("courage", "Courage", "Resolve", "Willingness to face danger, even while afraid."),
        new("determination", "Determination", "Resolve", "How firmly the character pursues a goal despite obstacles."),
        new("resilience", "Resilience", "Resolve", "Ability to recover after a setback or loss."),
        new("selfControl", "Self-control", "Resolve", "Ability to restrain an impulse or manage a reaction."),
        new("resourcefulness", "Resourcefulness", "Resolve", "Ability to find a way forward with what is available."),

        new("attention", "Attention", "Judgment", "How closely the character notices details at this moment."),
        new("deduction", "Deduction", "Judgment", "Ability to draw sound conclusions from clues."),
        new("curiosity", "Curiosity", "Judgment", "Desire to find out what is unknown."),
        new("skepticism", "Skepticism", "Judgment", "How readily the character questions a claim before accepting it."),
        new("imagination", "Imagination", "Judgment", "Ability to picture possibilities beyond what is present."),
        new("wisdom", "Wisdom", "Judgment", "How well the character weighs experience and consequences."),
        new("intelligence", "Intelligence", "Judgment", "Ability to understand and work through complex ideas."),
        new("carelessness", "Carelessness", "Judgment", "Tendency to overlook precautions or consequences."),
        new("recklessness", "Recklessness", "Judgment", "Willingness to take excessive risks despite recognising the danger."),

        new("ambition", "Ambition", "Motives", "Drive to achieve distinction, power or success."),
        new("greed", "Greed", "Motives", "How strongly the desire for more wealth or possessions outweighs other concerns."),
        new("duty", "Sense of duty", "Motives", "How strongly obligations guide the character's choices."),
        new("honour", "Honour", "Motives", "Commitment to a personal or social code, even at a cost."),
        new("pride", "Pride", "Motives", "How highly the character values their own worth or achievements."),
        new("vanity", "Vanity", "Motives", "How much the character wants others to admire them."),
        new("mischief", "Mischief", "Motives", "Inclination to play tricks or stir up trouble for amusement."),
        new("secrecy", "Secrecy", "Motives", "Tendency to keep plans, facts or feelings private."),
        new("honesty", "Honesty", "Motives", "Commitment to telling the truth."),

        new("quickTemper", "Quick temper", "Temperament", "How readily the character becomes angry."),
        new("patience", "Patience", "Temperament", "Ability to tolerate delay or difficulty."),
        new("confidence", "Confidence", "Temperament", "How much the character trusts their own abilities."),
        new("charisma", "Charisma", "Temperament", "Ability to draw people in through personal presence."),

        new("anger", "Anger", "Feelings", "How angry the character feels at this moment."),
        new("fear", "Fear", "Feelings", "Intensity of the character's response to a perceived threat."),
        new("anxiety", "Anxiety", "Feelings", "Worry about what might happen."),
        new("hope", "Hope", "Feelings", "Expectation that a desired outcome is still possible."),
        new("grief", "Grief", "Feelings", "Sorrow over a loss."),
        new("remorse", "Remorse", "Feelings", "Regret for harm the character believes they have caused."),

        new("strength", "Strength", "Body", "Physical force the character can exert."),
        new("endurance", "Endurance", "Body", "Ability to sustain physical effort over time."),
        new("energy", "Energy", "Body", "Physical energy available at this moment."),
        new("mobility", "Mobility", "Body", "How freely the character can move."),
        new("pain", "Pain", "Body", "Intensity of physical discomfort."),
        new("bodyFat", "Body fat", "Body", "Body composition as explicitly described in the text."),

        new("beauty", "Beauty", "Appearance and expression", "Aesthetic appeal as perceived or described in the passage."),
        new("femininity", "Femininity", "Appearance and expression", "How strongly the text characterises a person's expression or manner as feminine."),
        new("seductiveness", "Seductiveness", "Appearance and expression", "How strongly the text describes the character's manner as seductive."),
        new("promiscuity", "Promiscuity", "Conduct", "A pattern of sexual relationships explicitly established by the text."),

        new("affection", "Affection", "Bonds", "Warmth or fondness felt for this person.", true),
        new("respect", "Respect", "Bonds", "Esteem for this person's character, abilities or judgment.", true),
        new("trust", "Trust", "Bonds", "Willingness to rely on this person's word or actions.", true),
        new("loyalty", "Loyalty", "Bonds", "Commitment to standing by this person.", true),
        new("gratitude", "Gratitude", "Bonds", "Appreciation for something this person has done.", true),
        new("dependence", "Dependence", "Bonds", "How much the character needs this person's support.", true),
        new("attraction", "Attraction", "Bonds", "A romantic or physical pull the character feels toward this person.", true),

        new("emotionalDependence", "Emotional dependence", "Relationship dynamics", "How strongly this person's support or approval sustains the character.", true),
        new("powerImbalance", "Power imbalance", "Relationship dynamics", "The character's relative advantage. 50% is balanced. Lower values favor the other person.", true),
        new("perceivedAuthority", "Perceived authority", "Relationship dynamics", "How legitimate the character considers the other person's direction.", true),
        new("leverage", "Leverage", "Relationship dynamics", "How much practical influence the character can bring to bear on this person.", true),
        new("vulnerability", "Vulnerability", "Relationship dynamics", "Exposure to loss or harm in this relationship.", true),
        new("familiarity", "Familiarity", "Relationship dynamics", "How much direct experience the character has of this person.", true),
        new("predictability", "Predictability", "Relationship dynamics", "How consistently this character can anticipate the other person's conduct.", true),
        new("emotionalInvestment", "Emotional investment", "Relationship dynamics", "How much this relationship matters to the character.", true),
        new("intimidation", "Intimidation", "Relationship dynamics", "How inhibited the character feels around this person.", true),
        new("idealization", "Idealization", "Relationship dynamics", "How much the character discounts negative evidence about this person.", true),
        new("emotionalSafety", "Emotional safety", "Relationship dynamics", "How safe the character feels expressing disagreement or a need.", true),
        new("dependencyAwareness", "Awareness of dependence", "Relationship dynamics", "How clearly the character recognizes their reliance on this person.", true),

        new("compassion", "Compassion", "Care", "Concern for this person's suffering.", true),
        new("kindness", "Kindness", "Care", "Consideration shown in the way the character treats this person.", true),
        new("protectiveness", "Protectiveness", "Care", "Desire to shield this person from harm.", true),
        new("forgiveness", "Forgiveness", "Care", "Willingness to let go of a wrong this person has done.", true),

        new("prejudice", "Prejudice", "Conflict", "A judgment of this person formed before weighing the evidence.", true),
        new("suspicion", "Suspicion", "Conflict", "Doubt about this person's intentions or conduct.", true),
        new("contempt", "Contempt", "Conflict", "How far the character looks down on this person.", true),
        new("jealousy", "Jealousy", "Conflict", "Fear of losing attention or affection to a rival.", true),
        new("envy", "Envy", "Conflict", "Desire for something this person has.", true),
        new("rivalry", "Rivalry", "Conflict", "Drive to compete with or surpass this person.", true),
        new("resentment", "Resentment", "Conflict", "Bitterness over a perceived wrong by this person.", true),
        new("revenge", "Desire for revenge", "Conflict", "Desire to make this person pay for a perceived wrong.", true),

        new("deception", "Deception", "Influence", "Deliberate efforts to make this person believe something false.", true),
        new("manipulation", "Manipulation", "Influence", "Efforts to steer this person's choices through hidden pressure or influence.", true),
        new("authority", "Authority", "Influence", "Power to direct this person's actions.", true),
        new("coerciveness", "Coerciveness", "Influence", "Use of force or threats to secure this person's compliance.", true),
        new("submissiveness", "Submissiveness", "Influence", "Tendency to yield to this person's direction.", true),

        new("haughtiness", "Haughtiness", "Conduct", "How openly the character acts superior to this person.", true),
        new("sadism", "Sadism", "Conduct", "Pleasure the character takes in this person's suffering.", true),
        new("cruelty", "Cruelty", "Conduct", "Willingness to cause this person suffering.", true),
        new("lackOfCompassion", "Lack of compassion", "Conduct", "Indifference shown to this person's distress.", true),
        new("dismissiveness", "Dismissiveness", "Conduct", "Tendency to brush aside what this person says.", true),
        new("humiliation", "Deliberate humiliation", "Conduct", "Effort to embarrass or degrade this person.", true),
        new("disregard", "Disregard for wishes", "Conduct", "How far the character ignores this person's expressed wishes.", true),
        new("desireToInflictPain", "Desire to inflict pain", "Conduct", "Desire to cause this person physical pain.", true),
        new("domination", "Domination", "Influence", "How strongly the character seeks control over this person’s decisions or conduct. Authority alone does not establish this motive.", true)
    ];

    // The editor and cast imports turn multiword labels into camel-case keys.
    // Keep "Desire for revenge", "desireForRevenge" and "revenge" on one track.
    private static readonly FrozenDictionary<string, ProfileCharacteristic> ByKey = Defaults
        .SelectMany(t => new[] { t.Key, Compact(t.Label) }.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => KeyValuePair.Create(name, t)))
        .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static string Compact(string name) => name.Replace(" ", "").Replace("-", "");

    // The original key is an edition's specific interpretation. Keep it
    // on its evidence and save records while exposing one shared dimension.
    public const string LegacyDomination = "femdom";
    public static string CatalogKey(string key) =>
        key is LegacyDomination or "femdomInterest" ? "domination" : key;

    public static ProfileCharacteristic? Find(string name)
    {
        var key = Compact(name);
        return ByKey.GetValueOrDefault(key.Equals("femdomInterest", StringComparison.OrdinalIgnoreCase) ||
            key.Equals(LegacyDomination, StringComparison.OrdinalIgnoreCase) ? "domination" : key);
    }

    public static IEnumerable<ProfileCharacteristic> For(string? target) =>
        Defaults.Where(t => t.Directed == (target != null));

    public static bool ValidKey(string key) => key is { Length: > 0 and <= 48 } &&
        char.IsAsciiLetterLower(key[0]) && key.All(char.IsAsciiLetterOrDigit);

    public static ProfileCharacteristic Custom(string key)
    {
        var text = new StringBuilder().Append(char.ToUpperInvariant(key[0]));
        for (var i = 1; i < key.Length; i++)
        {
            if (char.IsUpper(key[i]) && char.IsLower(key[i - 1])) text.Append(' ');
            text.Append(char.ToLowerInvariant(key[i]));
        }
        return new(key, text.ToString(), "Other", null);
    }
}
