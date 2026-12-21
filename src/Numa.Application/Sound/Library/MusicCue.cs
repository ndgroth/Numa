using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

// The orchestra receives numeric choices, never the name of an arc or character.
public sealed partial record MusicCue(int Motif,int Colour,string Mood,double Tension)
{
    public int Variation { get; init; }
    public int Movement { get; init; }
    public string? LeadMood { get; init; }
    public double LeadTension { get; init; }

    private static int Seed(string book,string key) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{book}\0{key}"))[0];

    internal static MusicCue? For(SoundFrame frame,string book,MusicDirection? direction,string? arc)
    {
        if (frame.AtRest || frame.KeepExpositionQuiet || frame.EnvironmentKind == "quiet" ||
            frame.Baseline == StorySound.Silence) return null;
        var words = SoundDirector.AudibleText(frame.Arrival ? frame.Passage : frame.Outcome ?? frame.Passage);
        var danger = frame.Changes.Any(c=>c.Urgent==true);
        var tense = Suspense().IsMatch(words) || frame.EnvironmentKind == "storm";
        // A laugh or a smile needn't mean relief. Respect the written mood,
        // allowing immediate danger and changes in weather to increase pressure.
        var relieved = direction is null && Relief().IsMatch(words);
        var lead = direction?.Mood=="urgent" ? "urgent" : tense ? "uneasy" :
            direction?.Mood ?? (Mourning().IsMatch(words) ? "wistful" : relieved ? "warm" : "still");
        var tension = direction?.Tension ?? .2;
        if (tense) tension = Math.Max(.64,tension);
        else if (frame.EnvironmentKind is "dark" or "fog") tension = Math.Max(.42,tension);
        else if (lead == "warm" && relieved) tension *= .45;
        // Use the committed, visible result to vary the accompaniment, never a
        // proposed choice, private state or the rest of the source section.
        return new(Seed(book,direction?.Theme ?? arc ?? "main"),Seed(book,frame.Location),
            danger ? "urgent" : lead,danger ? Math.Max(.88,tension) : tension)
        {
            Movement = Seed(book,FormattableString.Invariant($"chapter/{frame.Chapter}")),
            LeadMood = danger ? lead : null, LeadTension = tension,
            Variation = frame.Outcome is { Length: >0 } outcome ? 1 + Seed(book,outcome) % 16 : 0
        };
    }

    [GeneratedRegex(@"\b(?:alarm(?! (?:clock|stopped|was silent))|(?<!no )danger(?! (?:had )?passed)|screamed|fled|sprinted|gave chase|alarme|hurla|s'enfuit)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    internal static partial Regex Urgency();
    [GeneratedRegex(@"\b(?:trembled|held (?:his|her|their) breath|crept|shuddered|afraid|trembla|frissonna|peur)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Suspense();
    [GeneratedRegex(@"\b(?:felt relief|sighed with relief|rejoiced|soupira de soulagement)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Relief();
    [GeneratedRegex(@"\b(?:grief|wept|mourned|farewell|tears|deuil|pleura|adieu)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Mourning();
}
