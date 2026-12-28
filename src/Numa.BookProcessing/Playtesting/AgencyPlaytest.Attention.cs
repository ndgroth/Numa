using Numa.Core;

namespace Numa.BookStudio;

// A private editorial hypothesis. No generic dictionary maps a noun to a motive.
internal sealed record ProposedAttention(string Cue,string Sense,string Pull,string Resistance,
    string First,string Alternative,string Response)
{
    public int? EarlierChapter { get; init; }
    public string? Changed { get; init; }

    internal AttentionMemory? Bind(IReadOnlyList<ThemeAnnotation> rows)
    {
        if (EarlierChapter==null || Changed==null ||
            rows.Where(r=>r.Chapter==EarlierChapter).Take(2).ToArray() is not [var prior]) return null;
        return new(new(prior.Site.SceneId,prior.Site.ActionId),prior.OutcomeCue,Changed);
    }

    internal bool Valid(BookEdition book,ThemeAnnotation entry,IReadOnlyList<ThemeAnnotation> rows)
    {
        static bool Text(string? value,int min=6,int max=400) => value!=null && value.Length>=min &&
            value.Length<=max && value.Trim()==value && !value.Any(char.IsControl);
        return book.FindScene(entry.Site.SceneId) is {} scene && Text(Cue,6,200) &&
            scene.Passage.Contains(Cue,StringComparison.Ordinal) && Text(Sense,2,40) &&
            Text(Pull,2,80) && Text(Resistance,2,80) && !Pull.Equals(Resistance,StringComparison.OrdinalIgnoreCase) &&
            Text(First) && Text(Alternative) && Text(Response) && First!=Alternative &&
            (EarlierChapter==null ? Changed==null : EarlierChapter>0 && EarlierChapter<entry.Chapter &&
                Text(Changed) && Changed!=First && Bind(rows)?.Valid(book,scene)==true);
    }
}

internal sealed record AttentionComparison(AttentionImpression First,AttentionImpression? Recalled,string? EarlierCue);

internal sealed partial class AgencyPlaytest
{
    internal AttentionComparison? CompareAttention(ThemeAnnotation entry,IReadOnlyList<ThemeAnnotation> rows,
        CancellationToken token,Action<string>? issue=null)
    {
        token.ThrowIfCancellationRequested();
        if (entry.Attention is not {} proposal || !entry.Valid(book) || !proposal.Valid(book,entry,rows)) return null;
        var scene=book.FindScene(entry.Site.SceneId)!;
        var memory=proposal.Bind(rows);
        AttentionImpression? Notice(Reading state)
        {
            var result=AttentionImpression.Rehearse(book,scene,state,proposal.Sense,proposal.Cue,proposal.First,memory);
            if (result==null && issue!=null)
            {
                var text=memory!=null && state.Turns.TakeLast(4096).Any(t=>t.ActionId==memory.Earlier.ActionId &&
                    t.FromSceneId==memory.Earlier.SceneId) ? memory.Changed : proposal.First;
                issue(!SceneContinuity.Passage(scene,state).Contains(proposal.Cue,StringComparison.Ordinal)
                    ? "The cue is absent on this visit." :
                    !WorldRules.CanSense(scene,scene.ViewpointId,proposal.Sense) ? "This sense is unavailable." :
                    PassageSafety.Check(book,scene,state,text) is {} problem ? $"First impression · {problem}" :
                    memory!=null && PassageSafety.Check(book,scene,state,memory.Cue) is {} old ?
                        $"Earlier citation · {old}" : "This moment cannot be shown here.");
            }
            return result;
        }
        if (memory!=null)
        {
            var pair=CompareHistory(entry,rows,[proposal.EarlierChapter!.Value],token,before=>Notice(before)?.Meaning);
            if (pair is not {} paths || Notice(paths.Before) is not {EarlierTurn:not null} changed ||
                Notice(paths.Control) is not {EarlierTurn:null} original) return null;
            return new(original,changed,memory.Cue);
        }
        var decision=scene.Actions.Single(a=>a.Id==entry.Site.ActionId);
        foreach (var before in DecisionVisits(scene,decision,token).Take(4))
        {
            token.ThrowIfCancellationRequested();
            var restored=EditionPlaytest.Restore(before);
            if (Notice(before) is {} first && first==Notice(restored) && ExpectationCue(scene,restored,entry) &&
                ConfirmAction(book,scene,restored,decision,[],includeMenu:true) is {} after &&
                after.Turns[^1].Passage.Contains(entry.OutcomeCue,StringComparison.Ordinal))
                return new(first,null,null);
        }
        return null;
    }
}
