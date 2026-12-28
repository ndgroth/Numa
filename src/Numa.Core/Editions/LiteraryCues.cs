using System.Text.Json.Serialization;

namespace Numa.Core;

// A cue is a citation, never a character's belief or the private interpretation
// of a passage. The position in the scene's list identifies it within the edition.
public sealed record LiteraryCue(string Quote, string Kind, int Importance)
{
    public const int SceneLimit = 8;

    public static IReadOnlyList<string> Kinds { get; } = Array.AsReadOnly<string>([
        "event","choice","promise","clue","revelation","belief","motive",
        "relationship","routine","constraint","place","object","institution"]);

    public static bool SupportedKind(string? kind) => kind != null && Kinds.Contains(kind,StringComparer.Ordinal);

    public static bool Anchored(string passage,string quote) =>
        MemoryMatch.ValidQuote(passage,quote) &&
        passage.IndexOf(quote,StringComparison.Ordinal) == passage.LastIndexOf(quote,StringComparison.Ordinal);
}

// Only the later scene points back to an earlier one. Nothing at the
// opening reveals whether, where or how the detail will return.
public sealed record LiteraryLink(string EarlierSceneId, [property:JsonRequired] int EarlierCue,
    [property:JsonRequired] int CurrentCue, string Relation)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BehaviorReading? Behavior { get; init; }

    public const int SceneLimit = 8;
    public const int BookLimit = 512;

    public static bool SupportedRelation(string? relation) => relation is "confirmation" or
        "reinterpretation" or "disclosure" or "contradiction" or "consequence" or "change";
}

public sealed partial class Scene
{
    // Do not write empty format 31 properties into earlier packages. Those
    // readers deliberately reject unknown fields.
    [JsonIgnore] public List<LiteraryCue> LiteraryCues { get; init; } = [];
    [JsonIgnore] public List<LiteraryLink> LiteraryLinks { get; init; } = [];

    [JsonInclude,JsonPropertyName("literaryCues"),JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal List<LiteraryCue>? PublishedCues
    {
        get => LiteraryCues is { Count: > 0 } ? LiteraryCues : null;
        init => LiteraryCues = value ?? throw new System.Text.Json.JsonException("Expected literary cues.");
    }

    [JsonInclude,JsonPropertyName("literaryLinks"),JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal List<LiteraryLink>? PublishedLinks
    {
        get => LiteraryLinks is { Count: > 0 } ? LiteraryLinks : null;
        init => LiteraryLinks = value ?? throw new System.Text.Json.JsonException("Expected literary links.");
    }
}
