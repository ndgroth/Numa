using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

public static partial class ProfileAnalysis
{
    // Attributed speech can support a self-report of a present feeling or
    // symptom. It cannot characterize someone else or establish a disposition.
    private const string Feelings = "tired|weary|exhausted|in pain|in severe pain|in agony|pain-free|weak|frightened|" +
        "afraid|scared|terrified|horrified|angry|furious|enraged|anxious|worried|ashamed|excited|happy|delighted|relieved|" +
        "embarrassed|amused|irritated|annoyed|indignant|alarmed|nervous|apprehensive|uneasy|unhappy|miserable|" +
        "hopeful|remorseful|full of remorse|full of hope";
    private const string Degree = @"(?:(?<degree>slightly|a little|rather|very|extremely|perfectly|quite|deeply|so|much) )?";

    [GeneratedRegex(@"^(?:I am|I[’']m|I feel|I[’']ve been) " + Degree + @"(?<state>" + Feelings +
        @")(?<about> (?:of|with|at) [\p{L}’' -]+)?(?:, [\p{L}. -]{1,32})?[,!.]?$", Options, 100)]
    private static partial Regex FirstPerson();

    private static void AddReports(Scene scene, Roles roles, List<ProfilePoint> points, string? route)
    {
        foreach (var span in scene.Speech.Take(2048))
        {
            if (span.Length is < 6 or > 240 || span.Start < 0 || span.Start > scene.Passage.Length - span.Length) continue;
            var speech = scene.Passage.Substring(span.Start, span.Length);
            if (!SpeechAttribution.IsQuotedLine(speech)) continue;
            foreach (var line in FullBookCompiler.Sentences(speech[1..^1]))
            {
                var match = FirstPerson().Match(line);
                if (!match.Success || Affect(match) is not { } state || !state.Temporary) continue;
                // "Tired of waiting" is not a report of physical exhaustion.
                if (match.Groups["about"].Success && state.Trait is not ("fear" or "anxiety")) continue;
                if (roles.ForRole(span.CharacterId, scene.Chapter) is { } actor)
                {
                    if (points.Count >= PointLimit) return;
                    points.Add(new(actor, null, state.Trait, scene.Chapter, 0, state.Value, true,
                        "Self-report estimate · " + line, route, scene.Chapter));
                }
            }
        }
    }

    [GeneratedRegex(@"^(?<actor>" + Name + @")(?:, (?:however|meanwhile|too|in turn),)? " +
        @"(?:suddenly |now |already |still )?(?:felt|feels|was|is|became|grew|remained) (?:still |now |already )?" +
        Degree + @"(?<state>" + Feelings + @"|confident|grieving|jealous|resentful|suspicious)" +
        @"(?=$|[,;]| (?:because|when|as|at|that|by|in|to|of|with|about|for|and|but) )", Options, 100)]
    private static partial Regex Feeling();

    [GeneratedRegex(@"^(?:the (?<state>beautiful|handsome|haughty|charismatic|wise|cruel|kind) (?<actor>" + Name + @")(?=[,;]|$)|" +
        @"(?<actor>" + Name + @")[’']s (?<state>beautiful|handsome|angry|frightened) face\b|" +
        @"(?<actor>" + Name + @"), who (?:was|is) " + Degree + @"(?<state>beautiful|handsome|haughty|strong|wise|cruel|kind|angry)(?=,))",
        Options, 100)]
    private static partial Regex Attribute();

    [GeneratedRegex(Subject + @"(?<action>walked (?:past|on|across|along|down|up|out|into|back|through|around|away|to)|" +
        @"(?:went|walked|ran|came) (?:upstairs|downstairs|(?:up|down) the (?:steps|stairs|slope|hill))|" +
        @"climbed (?:the |a )?(?:stairs|ladder|hill)|limped|struggled to walk|could hardly stand|needed help to walk)\b",
        Options, 100)]
    private static partial Regex Movement();

    [GeneratedRegex(@"\b(?:if|unless|pretend(?:ed|ing)?|supposedly|apparently|allegedly|might|would|could have|as if|" +
        @"was said|it was said|according to|said|told|asked|claimed|reported|heard|rumou?red|dreamed|imagined|believed)\b", Options)]
    private static partial Regex Uncertain();

    [GeneratedRegex(Subject + @"(?:(?<amused>laughed(?: again| aloud| merrily| with (?:them|him|her))?|burst out laughing|" +
        @"gave a (?:short |little )?laugh|(?:was|is) (?:already )?laughing)(?=$|[,;]| and )|" +
        @"(?<patient>listened (?:patiently|until [\p{L}’' -]{1,48} (?:had )?finished)|waited patiently)\b|" +
        @"(?<impatient>(?:listened|waited|replied|responded) with (?:\w+ )?impatience)\b|" +
        @"(?<fear>trembled (?:in|with|from) (?:fear|terror)|shook with fear)\b|" +
        @"(?<pain>winced (?:with|in|from) pain|cried out in pain|doubled over in pain)\b|" +
        @"(?<memory>knows? (?:the |a )?[\p{L}’' -]{1,48} well enough to (?:draw|recite|repeat|describe)|" +
        @"(?:recited|drew|repeated) [\p{L}’' -]{1,48} from memory)\b|" +
        @"(?<organised>(?:has |had )?labell?ed (?:all |each |the )|(?:made|makes|started|starts) a (?:list|schedule|checklist) of |" +
        @"(?:recorded|wrote down|checked|noted|keeps?|kept|copied) (?:the |a |his |her |their )?(?:dates?|records?|schedule|accounts?|ledger|receipts?)\b|" +
        @"(?:kept|keeps) (?:the |a )?[\p{L}'’ -]{1,30} records\b))", Options, 100)]
    private static partial Regex Conduct();

    [GeneratedRegex(Subject + @"(?:(?<familiar>knows? the (?:signal|gesture|sign) (?<target>" + Name + @") (?:gives|makes|uses))|" +
        @"(?<authority>(?:ordered|orders|commanded|commands|instructed|instructs) (?<target>" + Name + @") to )|" +
        @"(?<contempt>(?:looked|looks|smiled|smiles) contemptuously at (?<target>" + Name + @")(?=[,;]|$))|" +
        @"(?<affection>(?:hugged|embraced|kissed) (?<target>" + Name + @") (?:tenderly|affectionately|fondly|lovingly)))", Options, 100)]
    private static partial Regex DirectedConduct();

    private static (Match Match, Finding Finding, bool Exact)? Observation(string text)
    {
        if (Uncertain().IsMatch(text)) return null;
        var match = Feeling().Match(text);
        if (!match.Success) match = Attribute().Match(text);
        if (match.Success && Affect(match) is { } state)
        {
            if (state.Trait is "energy" or "strength" && text[match.Length..].StartsWith(" of ", StringComparison.OrdinalIgnoreCase))
                return null;
            return (match, state, false);
        }
        var directed = DirectedConduct().Match(text);
        if (directed.Success)
        {
            string key = directed.Groups["familiar"].Success ? "familiarity" : directed.Groups["authority"].Success
                ? "authority" : directed.Groups["contempt"].Success ? "contempt" : "affection";
            return (directed, new(key, 75, Local: true), false);
        }
        var behaviour = Conduct().Match(text);
        if (behaviour.Success)
        {
            Finding signal = behaviour.Groups["amused"].Success ? new("amusement", 50) :
                behaviour.Groups["fear"].Success ? new("fear", 75) :
                behaviour.Groups["pain"].Success ? new("pain", 75) :
                behaviour.Groups["patient"].Success ? new("patience", 75, Local: true) :
                behaviour.Groups["impatient"].Success ? new("patience", 25, Local: true) :
                behaviour.Groups["memory"].Success ? new("memory", 75, Local: true) :
                new("organisation", 75, Local: true);
            return (behaviour, signal, false);
        }
        var movement = Movement().Match(text);
        if (!movement.Success) return null;
        // A witnessed movement describes a task at this point. It gives no
        // evidence of physical strength, endurance, pain, or the cause.
        var act = movement.Groups["action"].Value.ToLowerInvariant();
        int mobility = act switch
        {
            "limped" or "struggled to walk" or "could hardly stand" or "needed help to walk" => 25,
            _ when text.Contains("holding on to ", StringComparison.OrdinalIgnoreCase) => 25,
            _ when act.StartsWith("walked ", StringComparison.Ordinal) => 50,
            _ => 75
        };
        return (movement, new("mobility", mobility, Local: true), false);
    }

    private static Finding? Affect(Match match)
    {
        if (State(match.Groups["state"].Value.ToLowerInvariant()) is not { } feeling) return null;
        var degree = match.Groups["degree"].Value.ToLowerInvariant();
        if (degree.Length == 0) return feeling;
        int change = degree is "slightly" or "a little" or "rather" ? -25 : 15;
        return feeling with { Value = Math.Clamp(feeling.Value + (feeling.Trait is "energy" or "strength" &&
            feeling.Value <= 50 ? -change : change), 0, 100) };
    }
}
