using Numa.BookStudio;
using System.Text.RegularExpressions;
using static Numa.Checks.HistoryComparisonChecks;

namespace Numa.Checks;

internal static class LongHistoryComparisonChecks
{
    internal static Task RunAsync(StudioDraft draft,ImportedBook source,string directory,EditionPlaytestReport report) =>
        RenderAsync(draft,source,directory,report,true);

    internal static async Task FollowAsync(AlternativeHistory path,string start,ViewPage view,
        Func<string,string,Task<string>> choose)
    {
        const string advance="Advance through single choices";
        var route=path.Continuation!;
        var plan=route.Reconstruction!;
        var branch=route.Encounters.Single(c=>c.Choice!=null);
        var decision=branch.Choice!;
        var investigation=route.Encounters.Single(c=>c.Investigate!=null);
        var current=$"data-current-section=\"{decision.ConsequenceChapter}\"";
        static int Rows(string html) => Regex.Count(html,"data-history-section=");
        static string Outline(string html)
        {
            var start=html.IndexOf("id=\"outline\"",StringComparison.Ordinal);
            return html[start..];
        }

        var opening=await view(start);
        Check.That(plan.Chapters.Count>100 && Rows(opening)==10 &&
            !Outline(opening).Contains(decision.Consequence) && opening.Contains("outlinePage=2"),
            "the first private outline page limits the number of sections rendered");
        var last=await view(start+"&outlinePage=2147483647");
        Check.That(Rows(last)==(plan.Chapters.Count-1)%10+1 && Outline(last).Contains(route.Encounters[^1].Passage),
            "deep section plans clamp to their last populated page");
        var filtered=await view(start+"&filter=linked");
        Check.That(Rows(filtered)==2 && filtered.Contains(decision.Decision.Label) &&
            filtered.Contains(decision.Followup.Label),"filter a distant decision and its response together");
        var inspected=await view(start+"&section="+decision.ConsequenceChapter);
        Check.That(Rows(inspected)==1 && Outline(inspected).Contains(decision.Consequence) &&
            inspected.Contains("section="+branch.Chapter),"the later consequence links to the originating decision");
        await view(start+"&outlinePage=0",400);
        await view(start+"&filter=invalid",400);
        await view(start+"&advance=true",409);

        var prepared=await choose(opening,path.Story.Prepare.Label);
        var committed=await choose(prepared,path.Story.Commit.Label);
        var pursuit=await choose(committed,path.Story.Pursue.Label);
        Check.That(!Choices(pursuit).ContainsKey(advance),"automatic progress stops at the optional investigation");
        var examined=await choose(pursuit,investigation.Investigate!.Label);
        var hinge=await choose(examined,investigation.Forward.Label);
        var fork=await choose(hinge,route.CarryOn!.Label);
        Check.That(!Choices(fork).ContainsKey(advance) && Choices(fork).ContainsKey(decision.Decision.Label),
            "the decision cannot be bypassed by automatic progress");
        async Task<string> Advance(string html)
        {
            for (var i=0;i<20 && Choices(html).ContainsKey(advance);i++)
                html=await choose(html,advance);
            return html;
        }
        var firstAdvance=await choose(await choose(fork,decision.Decision.Label),advance);
        Check.That(firstAdvance.Contains("Followed 24 single choices") && !firstAdvance.Contains(current),
            "each request advances at most 24 steps");
        var reached=await Advance(firstAdvance);
        Check.That(reached.Contains(current) && reached.Contains(decision.Consequence) &&
            Choices(reached).ContainsKey(decision.Followup.Label) && reached.Contains("movesPage=") &&
            reached.Contains("originalPage="),"the receipt unlocks a later passage and response with both traces paged");
        var answer=await choose(reached,decision.Followup.Label);
        Check.That(!Choices(answer).ContainsKey(decision.Followup.Label) &&
            Choices(await choose(answer,"Undo last move")).ContainsKey(decision.Followup.Label),
            "the response is one-use and undo restores its eligibility");
        var final=await Advance(answer);
        Check.That(Choices(final).ContainsKey(route.Recall!.Label) && Choices(final).ContainsKey(route.Settle!.Label),
            "the closing alternatives still depend on the earlier investigation");
        var ending=await choose(final,route.Recall.Label);
        Check.That(ending.Contains(route.Recall.Passage),"the 100-section branch reaches an earned ending");
        var control=await Advance(await choose(fork,branch.Forward.Label));
        Check.That(!Choices(control).ContainsKey(decision.Followup.Label) && !control.Contains(decision.Consequence) &&
            Choices(control).ContainsKey(route.Settle!.Label),"a sibling branch cannot reuse a cached decision or payoff");
        Console.WriteLine("Passed long Studio comparison, filtered source plans, bounded traversal and earned responses.");
    }
}
