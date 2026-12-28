using Numa.Core;

namespace Numa.BookStudio;

internal sealed record ReturnComparison(int Chapter,string Earlier,string Control,string Outcome);

internal sealed partial class AgencyPlaytest
{
    // Match two histories at the same later decision. Replay its actual outcome
    // on both sides. The extra words are an unapproved proposal, shown separately.
    internal ReturnComparison? CompareReturn(ThemeAnnotation row,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (row.Revisit is not {} proposal || !row.Valid(book)) return null;
        var earlier=book.FindScene(proposal.Earlier.SceneId)!;
        var later=book.FindScene(row.Site.SceneId)!;
        var trigger=earlier.Actions.Single(a=>a.Id==proposal.Earlier.ActionId);
        var decision=later.Actions.Single(a=>a.Id==row.Site.ActionId);
        var change=new NarrativeReturn(new(earlier.Id,trigger.Id),decision.Id,proposal.Reflection,proposal.Techniques);
        foreach (var original in DecisionVisits(earlier,trigger,token).Take(4))
        {
            if (!SceneContinuity.Passage(earlier,original).Contains(proposal.Earlier.Quote,StringComparison.Ordinal)) continue;
            var options=ReadingControls.AfterInterventions(earlier,StoryEngine.Available(book,original));
            if (!Offered(options,trigger) || !VisibleLabel(book,earlier,original,trigger,true) ||
                Play(book,original,trigger) is not {} selected) continue;
            foreach (var control in options.Where(a=>a.Id!=trigger.Id && (Decision(a) || ReadingControls.Continue(a)) &&
                earlier.Actions.Any(c=>c.Id==a.Id) && Offered(options,a) && VisibleLabel(book,earlier,original,a,true))
                .OrderByDescending(ReadingControls.Continue).ThenByDescending(a=>a.To==trigger.To).Take(3))
            {
                token.ThrowIfCancellationRequested();
                if (Play(book,original,control) is not {} comparison) continue;
                var left=selected;
                var right=comparison;
                if (left.SceneId==earlier.Id && right.SceneId!=earlier.Id)
                {
                    if (Play(book,left,control) is not {} next) continue;
                    left=next;
                }
                if (right.SceneId==earlier.Id && left.SceneId!=earlier.Id)
                {
                    var path=options.FirstOrDefault(a=>a.Id!=trigger.Id && a.To==left.SceneId && ReadingControls.Continue(a));
                    if (path==null || Play(book,right,path) is not {} next) continue;
                    right=next;
                }
                var visited=new HashSet<string>();
                while (left.SceneId==right.SceneId && left.SceneId!=later.Id && visited.Count<128 && visited.Add(left.SceneId))
                {
                    token.ThrowIfCancellationRequested();
                    var here=book.FindScene(left.SceneId)!;
                    if (here.Ending || !SameRoute(earlier,here) ||
                        Forward(book,here,StoryEngine.Available(book,left),StoryEngine.Available(book,right),later.Id) is not {} forward ||
                        forward.Id==trigger.Id && here.Id==earlier.Id ||
                        Play(book,left,forward) is not {} l || Play(book,right,forward) is not {} r) break;
                    left=l;
                    right=r;
                }
                if (left.SceneId!=later.Id || right.SceneId!=later.Id) continue;
                left=EditionPlaytest.Restore(left);
                right=EditionPlaytest.Restore(right);
                if (!change.CanRehearse(book,later,row.Site.Quote,left) || change.CanRehearse(book,later,row.Site.Quote,right) ||
                    !SceneContinuity.Passage(later,right).Contains(row.Site.Quote,StringComparison.Ordinal) ||
                    ConfirmAction(book,later,left,decision,[],includeMenu:true) is not {} one ||
                    ConfirmAction(book,later,right,decision,[],includeMenu:true) is not {} two ||
                    one.Turns[^1].Passage!=two.Turns[^1].Passage ||
                    !one.Turns[^1].Passage.Contains(row.OutcomeCue,StringComparison.Ordinal)) continue;
                return new(earlier.Chapter,trigger.Label,control.Label,one.Turns[^1].Passage);
            }
        }
        return null;
    }
}
