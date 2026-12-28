using System.Text.Json.Serialization;

namespace Numa.Core;

// The observer is the role whose passage contains the citation. An
// action-linked companion may instead earn their own outlook change.
// A target identifies the direction of a claim, never a second observer.
public sealed record PerspectiveEvidence(string Topic,string Kind,string Quote,string? TowardId = null)
{
    public const int Limit = 12;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EarlierSceneId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EarlierIndex { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ExperienceKey { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ParticipantId { get; init; }

    private static readonly string[] Relational =
        ["affection","respect","dependence","suspicion","resentment","obligation","influence","rivalry",
         "admiration","authority","cooperation","opposition","desire"];
    public static IReadOnlyList<string> OutlookDimensions { get; } = Array.AsReadOnly<string>(
        ["confidence","fear","loyalty","boundary","risk","assertiveness","vulnerability","resolve","conflict",..Relational]);

    public static bool NeedsCounterpart(string kind) => Relational.Contains(Lane(kind),StringComparer.Ordinal);
    public static bool ExtendedOutlook(string kind) => Outlook(kind) &&
        (NeedsCounterpart(kind) || Lane(kind) is "vulnerability" or "resolve" or "conflict");

    private static readonly Dictionary<string,(string Dimension,int Delta)> Shifts =
        OutlookDimensions.SelectMany(d => new[] { (Key:d+"-rises",Value:(d,1)), (Key:d+"-falls",Value:(d,-1)) })
            .ToDictionary(p => p.Key,p => p.Value,StringComparer.Ordinal);

    public static bool Outlook(string kind) => kind != null && Shifts.ContainsKey(kind);
    public static int OutlookDelta(string kind) => Shifts.GetValueOrDefault(kind).Delta;

    public static bool Exposure(string kind) => kind is "suspects-exposure" or "knows-exposure";
    public static bool Social(string kind) => Exposure(kind) || kind is "trust-rises" or "trust-falls";
    public static bool Directed(string kind) => Social(kind) || kind is "pretends" or "withholds" or "tells" or "estimates" or "heard";

    public static bool ContainsCue(string quote,string? cue) =>
        cue is { Length:>=3 and <=120 } && cue == cue.Trim() && cue.Any(char.IsLetter) && !cue.Any(char.IsControl) &&
        WorldStudy.FindPhrase(quote,cue,StringComparison.Ordinal) >= 0;

    public static bool SupportsCue(string quote,string topic,string cue) =>
        ContainsCue(quote,cue) && !topic.Contains(cue,StringComparison.OrdinalIgnoreCase);

    public static bool UniqueCue(string quote,string? phrase) =>
        quote != null && phrase != null && ContainsCue(quote,phrase) &&
        quote.IndexOf(phrase,StringComparison.Ordinal) == quote.LastIndexOf(phrase,StringComparison.Ordinal);

    // Revealing a detail changes what I have shown that listener. It
    // neither erases my own knowledge nor proves that the listener agreed.
    public static string Lane(string kind) => kind switch
    {
        "knows" or "suspects" or "believes" or "retracts" => "conviction",
        "pretends" or "withholds" or "tells" => "presentation",
        "trust-rises" or "trust-falls" => "trust",
        "suspects-exposure" or "knows-exposure" => "exposure",
        _ when Shifts.TryGetValue(kind,out var change) => change.Dimension,
        _ => kind
    };

    public static bool Valid(string kind,string topic,string quote) =>
        (Directed(kind) || Outlook(kind) || kind is "knows" or "suspects" or "believes" or "intends" or "retracts") &&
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
