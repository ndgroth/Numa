using Numa.Core;

namespace Numa.BookStudio;

internal sealed record ProposedOccasion(int Chapter,string Effect,string Meaning);
internal sealed record ProposedAdaptation(string Cue,string Routine,IReadOnlyList<ProposedOccasion> Experiences,
    int FamiliarAfter,int SensitiveAfter,string SelfView,string Alternative,string Strategy,string Question)
{
    internal RoutineHistory? Bind(BookEdition book,ThemeAnnotation entry,IReadOnlyList<ThemeAnnotation> rows)
    {
        static bool Text(string? text,int max=360)=>text is {Length:>=6} && text.Length<=max &&
            text.Trim()==text && !text.Any(char.IsControl);
        if (!Text(Cue,200) || !Text(SelfView) || !Text(Alternative) || !Text(Strategy) || !Text(Question) ||
            string.Equals(SelfView,Alternative,StringComparison.OrdinalIgnoreCase) ||
            Experiences is not {Count:>=2 and <=5} || book.FindScene(entry.Site.SceneId) is not {} target ||
            !target.Passage.Contains(Cue,StringComparison.Ordinal)) return null;
        var evidence=new List<PersonalSignal>();
        foreach (var item in Experiences)
        {
            if (item==null || rows.Where(r=>r.Chapter==item.Chapter).Take(2).ToArray() is not [var prior]) return null;
            evidence.Add(new(prior.Site.SceneId,prior.Site.ActionId,prior.OutcomeCue,item.Effect,item.Meaning));
        }
        var history=new RoutineHistory(Routine,FamiliarAfter,SensitiveAfter,evidence);
        return history.Valid(book,target) ? history : null;
    }
}

internal sealed record AdaptationComparison(AdaptationReview Full,AdaptationReview Control,int OmittedChapter);

internal sealed partial class AgencyPlaytest
{
    internal AdaptationComparison? CompareAdaptation(ThemeAnnotation entry,IReadOnlyList<ThemeAnnotation> rows,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (entry.Adaptation is not {} proposal || !entry.Valid(book) ||
            proposal.Bind(book,entry,rows) is not {} rule) return null;
        var scene=book.FindScene(entry.Site.SceneId)!;
        AdaptationReview? Read(Reading state)=>SceneContinuity.Passage(scene,state).Contains(proposal.Cue,StringComparison.Ordinal)
            ? rule.Evaluate(book,scene,state) : null;
        var pair=CompareHistory(entry,rows,proposal.Experiences.Select(s=>s.Chapter),token,before=>Read(before)?.Phase);
        if (pair is not {} paths || Read(paths.Before) is not {} full || Read(paths.Control) is not {} control ||
            full.Phase==control.Phase || full.Experiences.Count!=proposal.Experiences.Count ||
            control.Experiences.Any(e=>e.Chapter==paths.Comparison.OmittedChapter)) return null;
        return new(full,control,paths.Comparison.OmittedChapter);
    }
}
