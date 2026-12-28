using System.Text.Json.Serialization;

namespace Numa.BookStudio;

// Private authoring evidence. Only the optional route and its validated
// actions are compiled. Reasons and prevented passages stay in Studio.
public sealed record HistoryFuture(int Version,string Fingerprint,PreparedTurn Continue,
    IReadOnlyList<FutureEncounter> Encounters,CitedEnding Ending,FutureReturn? Return,HistoryReaction? Reaction)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CitedEnding? PursuitEnding { get; init; }
}

public sealed record FutureEncounter(int Chapter,int Order,string Treatment,StudioEvidence Evidence,
    string Title,string Passage,PreparedTurn? Forward)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? PursuedPassage { get; init; }
}

public sealed record FutureReturn(int Chapter,int Order,StudioEvidence Evidence,PreparedTurn Action,string Reason);
