namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    // Only the reading in which the first pair formed an alliance can
    // support a report. A listener can hear it without changing their mind.
    private static bool ValidCircleCoverage(CircleCoverage comparison)
    {
        if (comparison.Readings is <0 or >2 ||
            comparison.Reports is <0 or >1 || comparison.Reports>comparison.Readings ||
            comparison.ReputationChanges<0 || comparison.ReputationChanges>comparison.Reports ||
            comparison.NewAlliances<0 || comparison.NewAlliances>comparison.ReputationChanges ||
            comparison.NewOutcomes<0 || comparison.NewOutcomes>comparison.Readings) return false;
        return comparison.Verified==CircleCoverage.Confirmed(comparison.Readings,comparison.Reports,
            comparison.ReputationChanges,comparison.NewAlliances,comparison.NewOutcomes);
    }

    private static IEnumerable<ReviewEntry> CircleEntries(AmbitionPlan opening,AmbitionPlan next,SocialCircle circle,
        CircleCoverage? comparison,Func<string,string> name)
    {
        const string title="Social circle";
        var helper=name(circle.HelperId);
        var witness=name(circle.WitnessId);
        var listener=name(circle.ListenerId);
        int[] sections=[opening.Chapter,opening.LaterChapter,next.Chapter,next.LaterChapter];
        if (comparison is {} played)
        {
            yield return new(title,"Character ambitions · Playtest comparison",Summary:
                played.Verified
                    ? $"In one reading, {witness} told {listener} how {helper} had helped. " +
                      $"{listener} and {helper} formed a new alliance. A different person took the later opportunity in the other reading."
                    : $"The playtest could not confirm the full sequence from {helper} helping {witness} to a new alliance with {listener}.")
            {
                Chapters=sections,
                Fields=[
                    F("Completed readings",Number(played.Readings)),
                    F("Reports received",Number(played.Reports)),
                    F($"Changes in how {listener} regards {helper}",Number(played.ReputationChanges)),
                    F("New alliances",Number(played.NewAlliances)),
                    F("Distinct winners at the later encounter",Number(played.NewOutcomes)),
                    F("What counts","The playtest varies who takes the first opportunity and keeps the reader’s later choice the same. " +
                        "A report, a change in reputation and a new alliance can all occur in one reading.")]
            };
        }

        yield return new(title,"Character ambitions · Private interpretation",Summary:
            $"If {helper} makes room for {witness} in section {opening.Chapter} and the two become allies, " +
            $"{witness} may tell {listener} about it in section {next.Chapter}." +
            (comparison==null ? " No current playtest has checked this connection." : ""))
        {
            Chapters=sections,
            PlannedPaths=[
                new($"{helper} and {witness}",[
                    F("Opportunity",opening.Resource),
                    F("Possible help",opening.First.Assist),
                    F("Before sharing",$"{witness} must have seen the help and be willing to report it.")],
                    $"First encounter · section {opening.Chapter}"),
                new($"{listener} and {helper}",[
                    F("Opportunity",next.Resource),
                    F("Possible response",next.First.Assist),
                    F("New alliance",$"{listener} can decide whether to trust the report. If {listener} offers support, {helper} can still decline.")],
                    $"Later encounter · section {next.Chapter}")],
            Fields=[
                F("Viewpoint",name(opening.Viewpoint)),
                F("Private interpretation",circle.Interpretation),
                F("Reputation",$"This comparison tracks how {listener} regards {helper}. Others need their own evidence.")],
            Evidence=[
                ..Cite([opening.Scarcity],"First opportunity"),
                ..Cite([circle.Report],$"Why {witness} might tell {listener}"),
                ..Cite([circle.Confidence!],$"Why {listener} might trust {witness}"),
                ..Cite([circle.SharedAim],$"Shared aim of {listener} and {helper}"),
                ..Cite([circle.Response],$"Why {listener} might help")]
        };
    }
}
