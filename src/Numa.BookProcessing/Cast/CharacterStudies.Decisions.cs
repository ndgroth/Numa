using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.BookStudio;

// Editorial records only. Finding refers to the original, ordered study.
// Retaining that order lets an editor inspect a rejected interpretation.
public sealed record CharacterChallenge(int Finding,StudioEvidence Counterexample,int CounterChapter,
    string Alternative,string Decision,string Reason)
{
    public string Anchor { get; init; } = "";
    public string? Support { get; init; }
    public string? Counter { get; init; }
    public bool? FactTrueThen { get; init; }
    // Omit absent evidence so version 4 studies retain their original digest.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CausalAssessment? Causality { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? PriorDecision { get; init; }
}

public sealed record CharacterDebate(int Version,int Considered,int Unverified,
    IReadOnlyList<CharacterChallenge> Challenges)
{
    public string EvidenceHash { get; init; } = "";
}

internal static partial class CharacterStudies
{
    internal static IEnumerable<CharacterFinding> UsableFindings(CharacterStudy? study) =>
        study == null ? [] : study.Findings.Where((_,index) => Usable(study,index));

    internal static CausalAssessment? ReviewedCause(CharacterStudy study,CharacterChallenge challenge) =>
        study is { Version:CausalVersion, Debate.Version:2 } && challenge.Causality != null &&
        challenge.Finding >= 0 && challenge.Finding < study.Findings.Count &&
        ValidChallenge(study.Findings[challenge.Finding],challenge) ? challenge.Causality : null;

    internal static bool Usable(CharacterStudy study,int index)
    {
        if (index < 0 || index >= study.Findings.Count) return false;
        if (study.Debate == null) return study.Version < DebateVersion;
        if (study.Debate.Challenges.Any(c => c.Finding == index &&
            (c.Decision is not ("upheld" or "changed") ||
                study.Version == CausalVersion && ReviewedCause(study,c) == null)))
            return false;

        // A withdrawal presupposes a particular earlier conviction. A later
        // independent statement can still stand even when its origin cannot.
        var finding = study.Findings[index];
        if (finding is not { Perspective.Kind:"retracts",Earlier:{ } earlier }) return true;
        var positions = study.Findings.Take(index).Index().Where(p => p.Item.Evidence == earlier &&
            p.Item.Perspective?.Kind is "knows" or "suspects" or "believes").ToArray();
        if (positions.Length == 0) return true;
        if (positions.Length > 1)
            positions = positions.Where(p => StoryEngine.MatchText(p.Item.Perspective!.Topic) ==
                StoryEngine.MatchText(finding.Perspective.Topic)).ToArray();
        return positions.Length == 1 && Usable(study,positions[0].Index);
    }

    private const string UnresolvedReason = "The challenge has no verified decision. Its interpretation remains private.";
    private static bool ShortReason(string? reason) => reason is { Length:>=12 and <=240 } &&
        reason == reason.Trim() && !reason.Any(char.IsControl) && reason.Any(char.IsLetter);

    private static bool ValidChallenge(CharacterFinding original,CharacterChallenge challenge)
    {
        if (challenge.Counterexample == null || challenge.CounterChapter == original.Chapter ||
            challenge.Counterexample == original.Evidence ||
            !ShortReason(challenge.Alternative) || !PerspectiveEvidence.UniqueCue(challenge.Counterexample.Quote,challenge.Anchor))
            return false;
        if (challenge.Decision == "unresolved")
            return challenge.Reason == UnresolvedReason && challenge.Support == null && challenge.Counter == null &&
                challenge.FactTrueThen == null && challenge.Causality == null && challenge.PriorDecision == null;
        if (challenge.PriorDecision != null && (challenge.Causality == null ||
            challenge.PriorDecision is not ("changed" or "upheld" or "uncertain") ||
            challenge.Decision == challenge.PriorDecision || challenge.Decision is not ("withheld" or "uncertain"))) return false;
        if (challenge.Causality is { } causal && (!causal.SupportedBy(original.Evidence.Quote,challenge.Counterexample.Quote) ||
            CausalAssessment.Resolve(original.Perspective?.Kind,challenge.Decision,challenge.FactTrueThen,causal) !=
                (challenge.Decision,challenge.FactTrueThen))) return false;
        if (original.Perspective?.Kind == "knows")
        {
            if (challenge.Decision is "upheld" or "changed" && challenge.FactTrueThen != true ||
                challenge.FactTrueThen == false && challenge.Decision != "withheld") return false;
        }
        else if (challenge.FactTrueThen != null) return false;
        return challenge.Decision is "upheld" or "withheld" or "uncertain" or "changed" &&
            (challenge.Decision != "changed" || challenge.CounterChapter > original.Chapter) &&
            ShortReason(challenge.Reason) && PerspectiveEvidence.UniqueCue(original.Evidence.Quote,challenge.Support) &&
            PerspectiveEvidence.UniqueCue(challenge.Counterexample.Quote,challenge.Counter);
    }

    // Bind decisions to their source revision, actor, finding order, evidence
    // and verdicts. Editing or moving a row requires a new editorial review.
    private static string EvidenceHash(CharacterStudy study,Timeline timeline,string hash,CharacterDebate debate) =>
        ManuscriptCast.Hash(new { hash,timeline.Actor.Id,timeline.Actor.Name,study.Findings,
            debate.Version,debate.Considered,debate.Unverified,debate.Challenges });

    private static bool ValidDebate(CharacterStudy study,CharacterDebate debate,Timeline timeline,
        IReadOnlySet<StudioEvidence> citations,string hash)
    {
        if (debate.Version != (study.Version == CausalVersion ? 2 : 1) || debate.Considered is < 1 or > DebateFindings ||
            debate.Unverified < 0 || debate.Unverified > debate.Considered || debate.Challenges == null ||
            debate.Challenges.Count > debate.Considered || debate.Challenges.Any(c => c == null) ||
            debate.Challenges.DistinctBy(c => c.Finding).Count() != debate.Challenges.Count ||
            debate.Challenges.Count(c => c.Decision == "unresolved") > debate.Unverified ||
            debate.Challenges.Count(c => c.Decision != "unresolved") > debate.Considered-debate.Unverified ||
            debate.EvidenceHash != EvidenceHash(study,timeline,hash,debate)) return false;
        var targets = Targets(study,timeline,citations);
        if (targets.Length != debate.Considered) return false;
        foreach (var challenge in debate.Challenges)
        {
            if (!targets.Contains(challenge.Finding) || challenge.Counterexample == null ||
                (challenge.Causality != null) != (debate.Version == 2 && challenge.Decision != "unresolved") ||
                !citations.Contains(challenge.Counterexample) ||
                !timeline.Direct.Any(o => o.Chapter == challenge.CounterChapter && o.Evidence == challenge.Counterexample) ||
                !ValidChallenge(study.Findings[challenge.Finding],challenge)) return false;
        }
        return true;
    }
}
