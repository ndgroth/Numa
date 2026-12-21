namespace Numa.BookStudio;

// Replay commands contain the stable input seen by the reader. A generated
// inventory GUID or a copy of the character's private state would not replay.
public sealed record VirtualStep(string SceneId, string Kind, string Input, string? Target = null,
    int? Offset = null, string? Mode = null)
{
    public string? Receipt { get; init; }
}

public sealed record VirtualFailure(string Code, string Message, string SceneId, int Turn);

public sealed record VirtualCompletion(string SceneId, int Revision, string Reason, int Budget);

public sealed record VirtualPath(string Id, string Strategy, string? Scenario, string StartScene, string Status,
    string Mode, string? Note, IReadOnlyList<VirtualStep> Steps, VirtualFailure? Failure)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LongRunReport? Evaluation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AlternativeTotals? Alternatives { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public VirtualCompletion? Completion { get; init; }
}

public sealed record VirtualPairProgress(int SharedSteps, string Stop, string LeftScene, string RightScene);

public sealed record VirtualPair(string Left, string Right, string Comparison, VirtualFailure? Failure)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BranchCheckpoint[]? Checkpoints { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ChoiceImpact? Impact { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public VirtualPairProgress? Progress { get; init; }
}

public sealed record VirtualSampleReport(int Readers, int Commands, int Endings, int ScenesReached, int Failures,
    IReadOnlyDictionary<string,int> ByFailure, VirtualReaderReport VirtualReaders);

public sealed record VirtualReaderReport(string BookId, string Edition, string Digest,
    IReadOnlyList<VirtualPath> Paths, IReadOnlyList<VirtualPair> Pairs)
{
    public int Version { get; init; } = 1;
}
