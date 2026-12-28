namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    // One plan can lead to different actions on separate playthroughs.
    // The total of the four action counts can exceed the number of plans.
    internal static bool ValidGoalCoverage(InitiativeStudy study,GoalRevisitCoverage report)
    {
        if (report.Version!=1 || report.Proposed!=study.Goals.Sum(g=>g.Revisits?.Count ?? 0) ||
            report.Reached<0 || report.Reached>report.Proposed || report.Applied<0 || report.Applied>report.Reached)
            return false;
        int[] outcomes=[report.Inquiries,report.Observations,report.Reports,report.Withheld];
        return outcomes.All(n=>n>=0 && n<=report.Applied) && outcomes.Sum()>=report.Applied;
    }

    private static IEnumerable<ReviewEntry> RevisitedGoals(InitiativeStudy study,IEnumerable<CastProfile> cast,
        GoalRevisitCoverage? coverage)
    {
        var plans=study.Goals.SelectMany(g=>(g.Revisits ?? []).Select(visit=>(Goal:g,Visit:visit)))
            .OrderBy(p=>p.Goal.Chapter).ThenBy(p=>p.Visit.Chapter).ToArray();
        if (plans.Length==0) yield break;
        const string heading="Goals across chapters";
        if (coverage is {} played)
        {
            yield return new(heading,"Playtest across the draft",Summary:
                $"The playtest reached {played.Reached} of {played.Proposed} later decisions after the earlier conversation. " +
                $"The character acted or chose to stay silent in {played.Applied} of them.")
            {
                Fields=[
                    F("Asked a contact",Number(played.Inquiries)),
                    F("Inspected the evidence",Number(played.Observations)),
                    F("Shared a report",Number(played.Reports)),
                    F("Kept information private",Number(played.Withheld)),
                    F("How to read these counts","Each count covers distinct plans. One plan can lead to different actions in separate readings.")]
            };
        }
        else
            yield return new(heading,"Private review",Summary:
                "These decisions are proposed. No current playtest confirms which later encounters were reached.")
                { Fields=[F("Proposed decisions",Number(plans.Length))] };

        var people=cast.DistinctBy(c=>c.Id).ToDictionary(c=>c.Id,c=>c.Name);
        string Name(string id) => people.GetValueOrDefault(id,"Unnamed character");
        foreach (var (goal,later) in plans)
        {
            var actor=Name(goal.ActorId);
            var first=Name(goal.SourceId);
            var contact=Name(later.ContactId);
            yield return new($"{actor} · {goal.Topic}",heading+" · Private proposal",Summary:
                $"In section {goal.Chapter}, {actor} must actually ask {first} before the goal can return in section {later.Chapter}.")
            {
                Chapters=[goal.Chapter,later.Chapter],
                Fields=[
                    F("Viewpoint",Name(goal.Viewpoint)),
                    F("Original objective",goal.Objective),
                    F("Earlier question",goal.Question),
                    F("Private purpose at the later encounter",later.Purpose),
                    F("When to reconsider",$"{StoryMinutes(later.Delay)} after entering section {later.Chapter}, " +
                        $"within {StoryMinutes(later.MaxAgeMinutes)} of the earlier conversation."),
                    F("If the question is open",$"{actor} can ask {contact} or inspect the evidence directly."),
                    F("Possible question",later.Question),
                    F("If the answer is known",$"{actor} may share a current account with {contact} if disclosure is allowed, or keep it private."),
                    F("What can change","Promises and competing loyalties can affect the decision. " +
                        "The reader keeps control of their own character and learns only what they can observe.")
                ],
                Evidence=[
                    new("Original goal",goal.Evidence.Quote,goal.Evidence.ParagraphId),
                    new("Earlier observation",goal.Observation.Quote,goal.Observation.ParagraphId),
                    new("Later encounter",later.Evidence.Quote,later.Evidence.ParagraphId),
                    new("Later inspection",later.Observation.Quote,later.Observation.ParagraphId)
                ]
            };
        }
    }
}
