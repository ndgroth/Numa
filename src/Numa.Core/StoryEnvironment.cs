using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Numa.Core;

// Public sensory information only. A condition belongs to a reading and is
// independent of the current role, chapter, inventory and authored edition.
public sealed record EnvironmentCondition(string Title, string Summary, string Onset,
    string? Ambient, string? Effect, int Revision)
{
    public string Kind { get; init; } = "other";

    [JsonIgnore]
    public bool IsValid => Revision > 0 && Valid(Title,80) && Valid(Summary,200) && Valid(Onset,420) &&
        KnownKind(Kind) &&
        (Ambient is null || StorySound.Ambiences.Contains(Ambient)) &&
        (Effect is null || StorySound.Effects.Contains(Effect));

    public static bool KnownKind(string? kind) => kind is "rain" or "storm" or "wind" or "fog" or "snow" or "dark" or "quiet" or "other";

    private static bool Valid(string? text,int max) => !string.IsNullOrWhiteSpace(text) && text.Length <= max &&
        text == text.Trim() && text.Any(char.IsLetter) && !text.Any(char.IsControl) &&
        text.IndexOfAny(['<','>','"','“','”','«','»']) < 0;
}

public static partial class StoryEnvironment
{
    public const string ActionId = "change-environment";

    public static bool Available(Scene scene) => !scene.Ending && scene.Id != "choose-viewpoint";

    public static EnvironmentCondition? At(Reading reading,int revision)
    {
        if (revision == reading.Revision) return reading.Environment;
        if (reading.MediaChanges is { } changes)
            return changes.LastOrDefault(change => change.ChangesEnvironment && change.Revision <= revision)?.Environment;
        for (var index=Math.Min(revision,reading.Turns.Count)-1;index>=0;index--)
            if (reading.Turns[index].ActionId == ActionId) return reading.Turns[index].Environment;
        return null;
    }

    internal static bool Exposed(string location) => Outdoors().IsMatch(location) && !Inside().IsMatch(location);

    public static bool Sheltered(string location) => !Outdoors().IsMatch(location) && Inside().IsMatch(location);

    [GeneratedRegex(@"\b(?:outdoors|outside|exterior|garden|yard|path|terrace|balcony|lane|road|street|beach|field|quay|gate|cour|jardin|rue)\b",RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Outdoors();
    [GeneratedRegex(@"\b(?:inside|indoors|interior|house|hall|entrance hall|corridor|stairs|office|kitchen|library|study|clinic|hospital|cabin|shop|salon|cellar|attic|tent|cave|car|train|hotel|cottage|cuisine|chambre|maison|couloir|[\p{L}]*room)\b",RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Inside();

    public static (StoryAction Action, Reading State) Change(BookEdition book, Reading state, EnvironmentCondition? condition)
    {
        if (condition != null && ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful)
            throw new InvalidOperationException("Choose Guided or Free to change the environment.");
        if (!book.ScenesById.TryGetValue(state.SceneId,out var scene) || !Available(scene) ||
            state.BookId != book.Id || state.Edition != book.Edition || state.Revision != state.Turns.Count)
            throw new InvalidOperationException("The environment cannot be changed here.");
        if (condition is null && state.Environment is null)
            throw new InvalidOperationException("This reading is already using the book’s environment.");
        if (condition != null && (!condition.IsValid || condition.Revision != state.Revision + 1))
            throw new InvalidOperationException("That environment change is unavailable.");
        var action = new StoryAction
        {
            Id = ActionId, Label = condition?.Title ?? "Restore book environment",
            Passage = condition?.Onset ?? Restore(book,scene,state.Environment!)
        };
        var next = StoryEngine.ApplyResolved(book,state with { Environment=condition },action);
        next.Turns[^1] = next.Turns[^1] with { Environment = condition };
        return (action, next);
    }

    private static string Restore(BookEdition book,Scene scene,EnvironmentCondition previous)
    {
        if (French(book)) return "Peu à peu, les conditions habituelles reviennent.";
        var past = Past(book,scene);
        return previous.Kind switch
        {
            "storm" when previous.Ambient == "rain" => past
                ? "The last roll of thunder faded. The rain dwindled to a few drops and stopped."
                : "The last roll of thunder fades. The rain dwindles to a few drops and stops.",
            "storm" => past ? "The last rumble of thunder died away." : "The last rumble of thunder dies away.",
            "rain" => past ? "The rain thinned to a few drops and stopped." : "The rain thins to a few drops and stops.",
            "wind" => past ? "The wind dropped." : "The wind drops.",
            "fog" => past ? "The fog lifted." : "The fog lifts.",
            "snow" => past ? "The last flakes drifted down." : "The last flakes drift down.",
            "dark" => past ? "The light returned." : "The light returns.",
            _ => past ? "The familiar surroundings settled back into their usual rhythm."
                      : "The familiar surroundings settle back into their usual rhythm."
        };
    }

    public static bool French(BookEdition book) => book.NarrativeStyle?.Voice?.Language.Trim().ToLowerInvariant() is
        "french" or "français" or "fr" or "fr-fr" or "fr-ca";

    public static bool Past(BookEdition book,Scene scene)
    {
        var tense = book.NarrativeStyle?.Tense ?? "";
        if (tense.Contains("past",StringComparison.OrdinalIgnoreCase)) return true;
        if (tense.Contains("present",StringComparison.OrdinalIgnoreCase)) return false;
        return PastWords().IsMatch(scene.Passage[..Math.Min(scene.Passage.Length,600)]);
    }

    [GeneratedRegex(@"\b(?:was|were|had|went|saw|could|stood|did|said|looked|asked|walked)\b",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PastWords();
}
