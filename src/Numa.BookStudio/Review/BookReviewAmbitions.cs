namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    // Alternative readings can count the same contest in several categories.
    // Each side can open one distinct later action.
    internal static bool ValidAmbitionCoverage(AmbitionStudy study,AmbitionCoverage report)
    {
        if (report.Version!=study.Version || report.Proposed!=study.Plans.Count ||
            report.Reached<0 || report.Reached>report.Proposed ||
            report.Verified<0 || report.Verified>report.Reached ||
            report.Consequences<0 || report.Consequences>2*report.Reached) return false;
        int[] outcomes=[report.Contested,report.Alliances,report.Withdrawals];
        if (outcomes.Any(n=>n<0 || n>report.Reached)) return false;
        if (study.Version==4)
        {
            if (report.Development!=null || report.Circle!=null || report.Segments is not {} saved ||
                !AmbitionReview.ValidNetworkCoverage(study,report)) return false;
            var linked=AmbitionReview.Segments(study);
            return saved.Count==linked.Count && linked.Index().All(pair=>
                pair.Item is {Version:>=1 and <=3} && saved[pair.Index] is {} child &&
                ValidAmbitionCoverage(pair.Item,child));
        }
        if (report.Segments!=null || report.Network!=null) return false;
        if (study.Circle!=null)
            return study.Version==3 && study.Plans.Count==2 && study.Development==null &&
                report.Development==null && report.Circle is {} circle && ValidCircleCoverage(circle);
        if (report.Circle!=null) return false;
        if (study.Development==null) return study.Version==1 && report.Development==null;
        if (study.Version!=2 || study.Plans.Count!=2 || report.Development is not {} comparison) return false;

        // These readings span both encounters. The individual encounter
        // probes above start separately and cannot establish a change.
        if (comparison.Readings is <0 or >2 ||
            comparison.ReturningFavors<0 || comparison.ReturningFavors>comparison.Readings ||
            comparison.NewOutcomes<Math.Min(1,comparison.Readings) || comparison.NewOutcomes>comparison.Readings ||
            comparison.ChangedDecisions is <0 or >2 ||
            comparison.Readings<2 && comparison.ChangedDecisions!=0) return false;
        return comparison.Verified==DevelopmentCoverage.Confirmed(comparison.Readings,comparison.ChangedDecisions,comparison.NewOutcomes);
    }

    private static IEnumerable<ReviewEntry> AmbitionEntries(AmbitionStudy study,IEnumerable<CastProfile> cast,
        AmbitionCoverage? coverage)
    {
        const string heading="Character ambitions";
        if (coverage is {} played)
        {
            var actions=played.Consequences==1 ? "one distinct later action" : $"{played.Consequences} distinct later actions";
            yield return new(heading,"Playtest across the draft",Summary:
                $"The playtest reached {played.Reached} of {played.Proposed} proposed encounters and verified {played.Verified}. " +
                $"The reader could take {actions} across these readings.")
            {
                Fields=[
                    F("Competition",Number(played.Contested)),
                    F("Alliances",Number(played.Alliances)),
                    F("Withdrawals",Number(played.Withdrawals)),
                    F("How to read these counts","Each encounter counts once per outcome. Different readings can show " +
                        "competition, support or withdrawal in the same encounter.")]
            };
        }
        else
            yield return new(heading,"Private review",Summary:
                "No current playtest confirms which encounters the reader reached or which later actions became available.")
                { Fields=[F("Proposed encounters",Number(study.Plans.Count))] };

        var castById=cast.DistinctBy(c=>c.Id).ToDictionary(c=>c.Id,c=>c.Name);
        string Name(string id)=>castById.GetValueOrDefault(id,"Unnamed character");
        if (study.Version==4) yield return NetworkPlaytest(study,coverage?.Network,Name);
        foreach (var (index,segment) in AmbitionReview.Segments(study).Index())
        {
            var measured=study.Version==4 ? coverage?.Segments?[index] : coverage;
            if (segment.Development is {} change && segment.Plans is [var earlier,var later])
                foreach (var entry in DevelopmentEntries(earlier,later,change,measured?.Development,Name))
                    yield return entry;
            if (segment.Circle is {} circle && segment.Plans is [var opening,var next])
                foreach (var entry in CircleEntries(opening,next,circle,measured?.Circle,Name))
                    yield return entry;
        }
        foreach (var plan in study.Plans.OrderBy(p=>p.Chapter).ThenBy(p=>p.Order))
        {
            var first=Name(plan.First.ActorId);
            var second=Name(plan.Second.ActorId);
            yield return new(plan.Resource,heading+" · Private proposal",Summary:
                $"In section {plan.Chapter}, {first} and {second} want the same opportunity. " +
                $"Only one can claim it. {Name(plan.Viewpoint)} can encourage either person, but each character decides independently.")
            {
                Chapters=[plan.Chapter,plan.LaterChapter],
                PlannedPaths=[Side(plan.First,second,plan.Delay),Side(plan.Second,first,plan.Delay+1)],
                Fields=[
                    F("Viewpoint",Name(plan.Viewpoint)),
                    F("Timing","The clock starts on entering the encounter. The characters can act while the reader is elsewhere."),
                    F("On returning",$"In section {plan.LaterChapter}, the reader needs to discover the visible result " +
                        "before taking the matching action. Each later action can be taken once.")],
                Evidence=[
                    new("Shared constraint",plan.Scarcity.Quote,plan.Scarcity.ParagraphId),
                    new($"Evidence for {first}",plan.First.Evidence.Quote,plan.First.Evidence.ParagraphId),
                    new($"Evidence for {second}",plan.Second.Evidence.Quote,plan.Second.Evidence.ParagraphId),
                    new("Return to the site",plan.Return.Quote,plan.Return.ParagraphId)]
            };

            ReviewedPath Side(AmbitionSide side,string other,int delay)=>new(Name(side.ActorId),
                [F("Private aim",side.Aim),
                 F("Reader encouragement",side.Encourage.Label),
                 F("What the reader does",side.Encourage.Passage),
                 F("Claim the opportunity",side.Claim),
                 F($"Support {other}",side.Assist),
                 F("Withdraw",side.Withdraw),
                 F($"Visible result in section {plan.LaterChapter}",side.Trace),
                 F("Later reader action",side.Followup.Label),
                 F("Result of the action",side.Followup.Passage)],
                $"Decision after {StoryMinutes(delay)}");
        }
    }

    private static ReviewEntry NetworkPlaytest(AmbitionStudy study,NetworkCoverage? coverage,Func<string,string> name)
    {
        var plans=study.Plans.OrderBy(p=>p.Chapter).ToArray();
        var sections=plans.SelectMany(p=>new[]{p.Chapter,p.LaterChapter}).Distinct().Order().ToArray();
        var routes=plans.Select(p=>p.Viewpoint).Distinct().Select(name);
        List<ReviewField> fields=[F("Viewpoints",Join(routes))];
        if (coverage is {} played)
        {
            fields.AddRange([
                F("Continuous readings",Number(played.Readings)),
                F("Encounters reached",Number(played.Encounters)),
                F("Section span",Number(played.ChapterSpan)),
                F("Reports received",Number(played.Reports)),
                F("Reputation gains",Number(played.ReputationGains)),
                F("Highest reputation",Number(played.PeakReputation)),
                F("How to read these counts","Each viewpoint follows its own continuous reading. " +
                    "The highest reputation measures one observer’s opinion of another character.")]);
        }
        return new("Social network","Character ambitions · Across the book",Summary:coverage switch
        {
            {Verified:true} => $"The playtest followed {plans.Length} encounters across sections {sections[0]}–{sections[^1]}, " +
                "keeping each viewpoint’s earlier decisions in the same reading.",
            null => "These encounters are proposals. No current playtest confirms their effects across the book.",
            _ => "The playtest could not verify the full sequence. The individual comparisons below can still show separate outcomes."
        })
        {
            Chapters=sections,Fields=fields,
            Evidence=plans.Select(p=>new ReviewCitation($"Section {p.Chapter} · {name(p.First.ActorId)} and {name(p.Second.ActorId)}",
                p.Scarcity.Quote,p.Scarcity.ParagraphId))
        };
    }

    private static IEnumerable<ReviewEntry> DevelopmentEntries(AmbitionPlan earlier,AmbitionPlan later,
        AmbitionDevelopment change,DevelopmentCoverage? comparison,Func<string,string> name)
    {
        const string title="Character development";
        int[] sections=[earlier.Chapter,earlier.LaterChapter,later.Chapter,later.LaterChapter];
        string pair=$"{name(change.First.ActorId)} and {name(change.Second.ActorId)}";
        if (comparison is {} played)
        {
            yield return new(title,"Character ambitions · Playtest comparison",Summary:
                played.Verified
                    ? $"The reader acted the same way when {pair} met again. " +
                      "The earlier result changed who took the later opportunity."
                    : $"The playtest could not confirm whether {pair} made different decisions after different earlier results.")
            {
                Chapters=sections,
                Fields=[
                    F("Completed readings",Number(played.Readings)),
                    F("Characters who acted differently",Number(played.ChangedDecisions)),
                    F("Readings with a returned favor",Number(played.ReturningFavors)),
                    F("Distinct winners at the later encounter",Number(played.NewOutcomes)),
                    F("What counts","Each completed reading follows the same pair through both encounters and checks " +
                        "that the reader can act on the later evidence. Comparing decisions requires two completed readings.")]
            };
        }

        yield return new(title,"Character ambitions · Private interpretation",Summary:
            $"{pair} face two decisions. What each experienced in section {earlier.Chapter} " +
            $"can influence their approach in section {later.Chapter}." +
            (comparison==null ? " No current playtest has checked this connection." : ""))
        {
            Chapters=sections,
            PlannedPaths=[PathFor(change.First,later.First),PathFor(change.Second,later.Second)],
            Fields=[
                F("Viewpoint",name(earlier.Viewpoint)),
                F($"First opportunity · section {earlier.Chapter}",earlier.Resource),
                F($"Next opportunity · section {later.Chapter}",later.Resource),
                F("Possible change","After succeeding, a character may help the other person. After missing out, " +
                    "they may pursue a new opportunity of their own. Encouragement can still affect that decision."),
                F("Loyalty","Returning a favor can strengthen loyalty. A helper who sees the other person " +
                    "take both opportunities and withdraws may become less loyal.")],
            Evidence=[..Sources(change.First,later.First),..Sources(change.Second,later.Second)]
        };

        // Priority can change between encounters. Follow the person across
        // the two passages even when the manuscript reverses their order.
        AmbitionSide Earlier(string actor)=>earlier.First.ActorId==actor ? earlier.First : earlier.Second;
        ReviewedPath PathFor(AmbitionChange person,AmbitionSide current)=>new(name(person.ActorId),
            [F($"Earlier aim · section {earlier.Chapter}",Earlier(person.ActorId).Aim),
             F($"Later aim · section {later.Chapter}",current.Aim),
             F("After success",person.AfterSuccess),F("After a setback",person.AfterSetback)],
            "Possible responses");

        IEnumerable<ReviewCitation> Sources(AmbitionChange person,AmbitionSide current)
        {
            var actor=name(person.ActorId);
            var prior=Earlier(person.ActorId).Evidence;
            yield return new($"Earlier aim for {actor}",prior.Quote,prior.ParagraphId);
            if (current.Evidence!=person.Evidence)
                yield return new($"Later aim for {actor}",current.Evidence.Quote,current.Evidence.ParagraphId);
            yield return new($"Later passage for {actor}",person.Evidence.Quote,person.Evidence.ParagraphId);
            if (person.SuccessEvidence is {} success)
                yield return new($"Response to success for {actor}",success.Quote,success.ParagraphId);
            if (person.SetbackEvidence is {} setback)
                yield return new($"Response to a setback for {actor}",setback.Quote,setback.ParagraphId);
        }
    }
}
