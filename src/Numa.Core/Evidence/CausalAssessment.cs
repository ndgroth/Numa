using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Numa.Core;

// The condition's onset is relative to the observation. The chapter in
// which the character discovers it may be much later. Feasibility concerns
// the conclusion at the original moment, not the act of thinking it.
public sealed record CausalAssessment(string Observation,string Conclusion,string Condition,
    string Mechanism,string Timing,string Feasibility,string Effect)
{
    // The opposing text may establish a fault without ever revealing the
    // real value or event. Never use the apparent reading to fill this gap.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Actual { get; init; }

    public static ImmutableArray<string> Mechanisms { get; } =
        ["instrument","appearance","document","identity","access","testimony","intent","other"];
    public static ImmutableArray<string> Timings { get; } = ["already","later","unknown"];
    public static ImmutableArray<string> Possibilities { get; } = ["possible","impossible","unknown"];
    public static ImmutableArray<string> Effects { get; } = ["confirms","contradicts","undermines","independent"];

    public bool SupportedBy(string original,string opposing) =>
        Mechanisms.Contains(Mechanism) && Timings.Contains(Timing) &&
        Possibilities.Contains(Feasibility) && Effects.Contains(Effect) &&
        Observation != Conclusion && PerspectiveEvidence.UniqueCue(original,Observation) &&
        PerspectiveEvidence.UniqueCue(original,Conclusion) && PerspectiveEvidence.UniqueCue(opposing,Condition) &&
        (Actual == null || PerspectiveEvidence.UniqueCue(opposing,Actual));

    // Opportunity, motive and testimony can conflict with a reconstruction
    // without proving what actually happened. A physical barrier or an
    // explicit account of the original state supplies the missing evidence.
    public bool CircumstantialConflict() =>
        Mechanism is "access" or "intent" or "testimony" && Feasibility == "possible" &&
        Effect == "contradicts" && Actual == null;

    // An assessment can disqualify an interpretation, never promote it.
    // In particular, possibility alone proves neither truth nor knowledge.
    public static (string Decision,bool? FactTrueThen) Resolve(string? kind,string decision,bool? factTrueThen,
        CausalAssessment? cause = null)
    {
        if (kind != "knows") return (decision,null);
        if (factTrueThen == false) return ("withheld",false);
        if (factTrueThen == null && decision != "withheld") decision = "uncertain";
        if (cause == null || cause.Timing == "later" || cause.Effect is "independent" or "confirms" ||
            cause.CircumstantialConflict()) return (decision,factTrueThen);

        if (cause.Timing == "already" && (cause.Feasibility == "impossible" || cause.Effect == "contradicts"))
            return ("withheld",false);

        // A faulty source might still happen to be correct. Undated adverse
        // evidence cannot establish when it stopped being reliable.
        return (decision == "withheld" ? "withheld" : "uncertain",null);
    }
}
