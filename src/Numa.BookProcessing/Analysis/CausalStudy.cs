namespace Numa.BookStudio;

// A private editorial comparison. The index is local to this viewpoint and
// source. Only checked pairs can enter the history planner.
public sealed record CausalStudy(int Version,string SourceHash,string Fingerprint,
    IReadOnlyList<CausalPerspective> Perspectives);

public sealed record CausalPerspective(string Viewpoint,IReadOnlyList<CausalPassage> Passages,
    IReadOnlyList<CausalFinding> Findings,int Rejected,int Unverified)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DiscoveryReview? Discovery { get; init; }
}

public sealed record DiscoveryReview(int Examined,int Proposed,int Confirmed);
public sealed record DiscoveredCause(string Method,string Proposal,string CauseQuote,string ResultQuote)
{
    // Permission to use a sentence that already opens this role's scene.
    // This never grants access to the surrounding paragraph.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ExcerptOrder { get; init; }
}
public sealed record CausalRebuttal(int ChosenFrom,string Evidence,string Reason);

public sealed record CausalPassage(int Index,int Chapter,int? Order,StudioEvidence Evidence,string Name,bool Observed);

// Private, independently tested propositions. A witness, a report and a
// mistaken inference can concern the same event without sharing knowledge.
public sealed record CausalParticipant(int Index,string Name,string Role,string Quote);
public sealed record CausalContext(string Relation,string EventOrder,string CauseQuote,string ResultQuote,
    IReadOnlyList<CausalParticipant> People);

public sealed record CausalFinding(int From,int To,string? Forward,string? Backward,
    string? Mechanism,string? Alternative,string Decision,string Reason)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CausalContext? Context { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? EffectQuote { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Specialist { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DiscoveredCause? Discovery { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CausalRebuttal? Rebuttal { get; init; }
}
