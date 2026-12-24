using System.Text.Json.Serialization;

namespace Numa.Core;

// The observer is always the role whose passage contains the citation.
// A target identifies the direction of a claim, never a second observer.
public sealed record PerspectiveEvidence(string Topic,string Kind,string Quote,string? TowardId = null)
{
    public const int Limit = 12;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EarlierSceneId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EarlierIndex { get; init; }

    public static bool Directed(string kind) => kind is "pretends" or "withholds" or "tells" or "estimates" or "heard";

    public static bool SupportsCue(string quote,string topic,string cue) =>
        cue is { Length:>=3 and <=120 } && cue == cue.Trim() && cue.Any(char.IsLetter) &&
        !topic.Contains(cue,StringComparison.OrdinalIgnoreCase) &&
        WorldStudy.FindPhrase(quote,cue,StringComparison.Ordinal) >= 0;

    // Revealing a detail changes what I have shown that listener. It
    // neither erases my own knowledge nor proves that the listener agreed.
    public static string Lane(string kind) => kind switch
    {
        "knows" or "suspects" or "believes" or "retracts" => "conviction",
        "pretends" or "withholds" or "tells" => "presentation",
        _ => kind
    };

    public static bool Valid(string kind,string topic,string quote) =>
        (Directed(kind) || kind is "knows" or "suspects" or "believes" or "intends" or "retracts") &&
        topic is { Length: >= 3 and <= 80 } && topic == topic.Trim() && !topic.Any(char.IsControl) &&
        topic.Any(char.IsLetter) && StoryEngine.MatchText(topic).Length > 0 &&
        quote is { Length: >= 8 and <= 240 } && quote == quote.Trim() && !quote.Any(char.IsControl) &&
        WorldStudy.FindPhrase(quote,topic,StringComparison.Ordinal) >= 0;
}

public sealed partial class Scene
{
    [JsonIgnore] public List<PerspectiveEvidence> Perspectives { get; init; } = [];

    [JsonInclude,JsonPropertyName("perspectives"),JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal List<PerspectiveEvidence>? PublishedPerspectives
    {
        get => Perspectives is { Count: > 0 } ? Perspectives : null;
        init => Perspectives = value ?? throw new System.Text.Json.JsonException("Expected viewpoint evidence.");
    }
}

// A decision may require an earlier, still current perspective, without
// exposing the name of the underlying subject on the choice itself.
public sealed record PerspectiveRequirement(string SceneId,[property:JsonRequired] int Index);

public sealed partial class StoryAction
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PerspectiveRequirement? PerspectiveRequires { get; init; }
}
