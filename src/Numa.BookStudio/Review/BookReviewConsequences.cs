namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    private static IEnumerable<ReviewEntry> ConsequenceEntries(StudioDraft current, ConsequencePlanReview review)
    {
        yield return new("Consequence plans", "Private decision planning", Summary: review.Plans.Count == 0
            ? "No pair passed every check. The original route remains available."
            : "Compare the immediate results and later actions. Motivations and trade-offs are editorial interpretations.")
        {
            Fields = [F("Encounters considered", review.Considered.ToString()), F("Pairs proposed", review.Proposed.ToString()),
                F("Pairs approved", review.Approved.ToString()), F("Verified after reload", review.Plans.Count.ToString())]
        };
        if (review.Plans.Count == 0) yield break;

        string? Name(string id) => current.Cast.Find(c => c.Id == id)?.Name;
        foreach (var plan in review.Plans)
        {
            var steps = plan.Steps == 1 ? "one move" : $"{plan.Steps} moves";
            yield return new(Name(plan.Viewpoint) ?? "Character", "Consequence plans · Verified pair",
                Summary: $"After {steps}, each path opened a different action. Skipping the decision left both actions unavailable.")
            {
                PlannedPaths = [Branch(plan.First), Branch(plan.Second)],
                Fields = [F("Original route", plan.Compatibility),
                    F("Replay check", "After reload, each later action worked only on the path that earned it. Both paths could continue.")],
                Evidence = Sources(plan.First.Earlier, plan.Second.Earlier, "Opening")
                    .Concat(Sources(plan.First.Later, plan.Second.Later, "Later encounter"))
            };
        }

        ReviewedPath Branch(PlannedPath path)
        {
            List<ReviewField> fields = [F("Possible motivation", path.Motivation), F("What this choice gives up", path.Cost),
                F("Immediate result", path.Outcome)];
            if (path.WitnessId is { } id && path.Reaction is { Length: > 0 } reaction && Name(id) is { } witness)
            {
                fields.Add(F("Witness", witness));
                fields.Add(F("Later reaction", reaction));
            }
            fields.Add(F("Later action", path.LaterLabel));
            fields.Add(F("Result of the action", path.LaterOutcome));
            fields.Add(F("During replay", path.Suggested ? "Shown as a suggestion" : "Available beyond the suggestions"));
            return new(path.Label, fields);
        }

        static IEnumerable<ReviewCitation> Sources(StudioEvidence first, StudioEvidence second, string label) =>
            first == second ? Cite([first], label) : Cite([first], $"Choice 1 · {label}").Concat(Cite([second], $"Choice 2 · {label}"));
    }
}
