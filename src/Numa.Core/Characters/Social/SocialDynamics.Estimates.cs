namespace Numa.Core;

// An observer may be mistaken about a subject, including what that subject
// believes about a third person (AboutId). Estimates never establish facts.
public sealed record MentalEstimate(string SubjectId, string Topic, string Text)
{
    public string Aspect { get; init; } = "belief";
    public string? AboutId { get; init; }

    public bool IsValid(string observer, Func<string,bool> present) =>
        !string.IsNullOrWhiteSpace(SubjectId) && SubjectId != observer && present(SubjectId) &&
        (AboutId == null || AboutId != SubjectId && present(AboutId)) &&
        Aspect is "belief" or "knowledge" or "suspicion" or "desire" or "intention" or "heard" or "claim" &&
        Topic is { Length: > 0 and <= 100 } && Topic.Trim() == Topic && !Topic.Any(char.IsControl) &&
        Text is { Length: > 0 and <= 600 } && Text.Trim() == Text && !Text.Any(char.IsControl);
}

public static partial class SocialDynamics
{
    // Keep the new interpretation on the same timeline as its evidence.
    // A later contrary interpretation replaces it only for this observer.
    internal static SocialChange Infer(Scene scene, Reading state, string observer, MentalEstimate estimate) =>
        new(state.Revision, scene.Id, estimate.Topic, observer, estimate.SubjectId, "estimate")
            { Minute = state.Minute, Estimate = estimate };

    public static bool Expects(Reading state, string observer, MentalEstimate estimate)
    {
        var prior = state.SocialHistory.FindLast(change => change.ActorId == observer && change.Revision <= state.Revision &&
            change.Minute <= state.Minute &&
            change.Estimate is { } known && known.SubjectId == estimate.SubjectId &&
            known.AboutId == estimate.AboutId && known.Topic == estimate.Topic && known.Aspect == estimate.Aspect);
        // A report gives its listener evidence of a claim. Its speaker may
        // expect the recipient to have heard it without assuming agreement.
        if (estimate.AboutId == null && estimate.Aspect is "heard" or "claim")
        {
            var receipt = state.CharacterMemories.FindLast(m => m.CharacterId == observer && m.Revision <= state.Revision &&
                m.Topic == estimate.Topic && KnowledgeHistory.LearnedMinute(state,m) <= state.Minute && ReadingConcepts.Remembered(state,m) &&
                (estimate.Aspect == "claim" ? m.ReportedBy == estimate.SubjectId :
                    m.AddressedTo?.Contains(estimate.SubjectId) == true));
            if (receipt != null && (prior == null || receipt.Revision > prior.Revision))
                return StatementMeaning.Equivalent(receipt.Item, estimate.Text, receipt.PaidDaysPerWeek);
        }
        return prior?.Estimate is { } held && CharacterDeliberation.CurrentEstimate(state,prior) && (estimate.Aspect is "heard" or "claim"
            ? StatementMeaning.Equivalent(held.Text, estimate.Text, prior.Claim?.PaidDaysPerWeek)
            : held.Text == estimate.Text);
    }
}
