namespace Numa.BookStudio;

// Private projections of a plan that survived the three-route rehearsal.
// Only the two chosen actions and their earned callbacks are compiled.
public sealed record PlannedPath(string Label,string Motivation,string Cost,string Outcome,StudioEvidence Earlier,
    string LaterLabel,string LaterOutcome,StudioEvidence Later,string? WitnessId,string? Reaction,bool Suggested);

public sealed record ConsequencePlan(string Viewpoint,int Order,int LaterOrder,string Compatibility,
    PlannedPath First,PlannedPath Second,int Steps)
{
    public string EvidenceHash { get; init; } = "";
    public string? SkipLabel { get; init; }
    internal static string Fingerprint(AdaptedScene opening,AdaptedScene later) =>
        EarnedDecision.Fingerprint(opening,later);
}

public sealed record ConsequencePlanReview(int Version,string SourceHash,int Considered,int Proposed,int Approved,
    IReadOnlyList<ConsequencePlan> Plans)
{
    public bool Matches(StudioDraft draft)
    {
        if (Version != 1 || SourceHash != draft.Literary?.SourceHash || Considered is < 0 or > 3 ||
            Proposed < 0 || Proposed > Considered || Approved < 0 || Approved > Proposed ||
            Plans == null || Plans.Count > Approved) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var plan in Plans)
        {
            if (plan == null || plan.Steps is < 1 or > 16 || !StudioSource.Short(plan.Compatibility,300) ||
                plan.First == null || plan.Second == null || !seen.Add(plan.Viewpoint) ||
                plan.First.Label == plan.Second.Label || plan.First.LaterLabel == plan.Second.LaterLabel ||
                draft.Scenes.Find(s => s.Viewpoint == plan.Viewpoint && s.Order == plan.Order) is not {} start ||
                draft.Scenes.Find(s => s.Viewpoint == plan.Viewpoint && s.Order == plan.LaterOrder) is not {} later ||
                start.Chapter >= later.Chapter || start.Order >= later.Order ||
                plan.SkipLabel != null && !start.Choices.Any(c => c.Label == plan.SkipLabel &&
                    c.Label != plan.First.Label && c.Label != plan.Second.Label) ||
                plan.EvidenceHash != ConsequencePlan.Fingerprint(start,later)) return false;
            foreach (var path in new[] { plan.First,plan.Second })
            {
                if (!StudioSource.Short(path.Motivation,240) || !StudioSource.Short(path.Cost,240) ||
                    path.Earlier == null || path.Later == null || !start.Evidence.Contains(path.Earlier) ||
                    !later.Evidence.Any(e => e.ParagraphId == path.Later.ParagraphId &&
                        e.Quote.Contains(path.Later.Quote,StringComparison.Ordinal)) ||
                    !start.Choices.Any(c => c.Label == path.Label && c.Outcome == path.Outcome &&
                        c.ChoiceEvidence == path.Earlier && c.CallbackLabel == path.LaterLabel &&
                        c.CallbackOutcome == path.LaterOutcome && c.CallbackTarget == new SceneCallbackTarget(later.Order,path.Later) &&
                        c.EmotionalReaction?.Effect.CharacterId == path.WitnessId &&
                        c.EmotionalReaction?.Effect.LaterBehavior == path.Reaction)) return false;
            }
        }
        return true;
    }
}
