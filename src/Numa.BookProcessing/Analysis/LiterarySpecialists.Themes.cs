using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class LiterarySpecialists
{
    private const int ThemeVersion=5;

    internal static async Task<StudioDraft> PrepareThemesAsync(StudioDraft draft,ImportedBook source,
        IStoryProvider provider,string cache,IProgress<StudioProgress>? progress,CancellationToken token,
        IReadOnlyList<string>? disciplines=null,string? semanticReference=null)
    {
        token.ThrowIfCancellationRequested();
        var selected=ThemeSelection(disciplines ?? ThemeAreas.Select(area=>area.Id).ToArray());
        var clean=draft with {ThemeStudy=null};
        if (selected.Length==0 || !Ready(draft,source)) return clean;
        var reference=semanticReference!=null && provider.Enabled
            ? await ReadReferenceAsync(semanticReference,progress,token) : null;
        var digest=reference==null ? null : ManuscriptCast.Hash(reference);
        if (draft.ThemeStudy is {Version:ThemeVersion} previous &&
            previous.Disciplines?.SequenceEqual(selected)==true && ThemesValid(draft,source) &&
            (previous.ReferenceHash==digest || !provider.Enabled || semanticReference!=null && reference==null)) return draft;
        List<ThemeTarget>? candidates=reference==null ? null : [];
        var targets=ThemeTargets(source,draft.Literary!.Observations,selected,token,candidates);
        if (reference!=null)
        {
            var ranked=await SemanticTargetsAsync(reference,targets,candidates!,selected,progress,token);
            if (ReferenceEquals(targets,ranked) && candidates!.Count>0) digest=null;
            targets=ranked;
        }
        var result=await ReviewTargetsAsync(clean,source,provider,cache,progress,token,selected,targets);
        if (digest==null || result.ThemeStudy==null) return result;
        var linked=result.ThemeStudy with { ReferenceHash=digest,Fingerprint="" };
        return result with { ThemeStudy=linked with { Fingerprint=ManuscriptCast.Hash(linked) } };
    }

    // Measure interpretation on externally selected passages separately from
    // retrieval. Both the import and this comparison use the same evidence checks.
    internal static async Task<StudioDraft> ReviewTargetsAsync(StudioDraft clean,ImportedBook source,
        IStoryProvider provider,string cache,IProgress<StudioProgress>? progress,CancellationToken token,
        IReadOnlyList<string> selected,IReadOnlyList<ThemeTarget> targets)
    {
        token.ThrowIfCancellationRequested();
        if (!Ready(clean,source) || targets.Count>PairsPerTheme*ThemeSelection(selected).Length ||
            targets.GroupBy(t=>t.Area).Any(g=>g.Count()>PairsPerTheme) ||
            targets.DistinctBy(t=>(t.Area,t.EarlierChapter,t.Chapter)).Count()!=targets.Count ||
            targets.Any(t=>!selected.Contains(t.Area) || t.EarlierChapter>=t.Chapter))
            throw new InvalidDataException("Choose bounded theme comparisons in manuscript order.");
        var pairs=ThemeFocus(source,targets,token);
        var (updated,study)=await ReadPairsAsync(clean,source,provider,cache,progress,token,pairs,selected);
        var result=updated with {ThemeStudy=study};
        // A private comparison cannot create a response tendency. Keep the existing
        // authored reactions, knowledge, choice eligibility and policy review intact.
        return ThemesValid(result,source) ? result : clean;
    }

    private static bool CrossCheckValid(SceneEvidenceIndex index,SpecialistContext context,int earlier,int later) =>
        context.Chapter>earlier && context.Chapter!=later &&
        context.Evidence is {ParagraphId:not null,Quote.Length:>=8 and <=240} &&
        index.Locate(context.Evidence,context.Chapter,out var p,out _) &&
        LiteraryCue.Anchored(p.Text,context.Evidence.Quote);

    internal static bool ThemesValid(StudioDraft draft,ImportedBook source)
    {
        if (draft.ThemeStudy is not {} study) return true;
        if (!Ready(draft,source) || study.Version is not (3 or 4 or ThemeVersion) || study.SourceHash!=source.Sha256 ||
            study.Disciplines is not {Count:>0} areas || areas.Count>ThemeAreas.Count ||
            !ThemeAreas.Select(t=>t.Id).Where(areas.Contains).SequenceEqual(areas) ||
            study.Readings<0 || study.Readings>areas.Count*PairsPerTheme ||
            study.Findings==null || study.Findings.Count>study.Readings ||
            study.Findings.Any(f=>f==null || !FindingValid(f,study.Version) || !AssessmentValid(f,study.Version) || !f.SourceOnly ||
                f.Viewpoint!=FullBookCompiler.BaselineId || f.Participant!=null || f.Tendency!=null ||
                f.EarlierOrder!=f.EarlierChapter || f.Order!=f.Chapter ||
                !Grounded(f.Area,Manuscript,f.Earlier.Quote,f.Later.Quote,f.Interpretation,f.Alternative)) ||
            study.Findings.DistinctBy(f=>(f.Area,f.EarlierChapter,f.Chapter)).Count()!=study.Findings.Count ||
            study.Recoveries!=study.Findings.Count(f=>f.Recovered) || study.Recoveries>RecoveryLimit ||
            study.Disputes!=study.Findings.Count(f=>f.Disputed) || !AssignmentsValid(study,source) ||
            study.Assignments!.GroupBy(a=>a.Area).Any(g=>g.Count()>PairsPerTheme) ||
            study.Fingerprint!=ManuscriptCast.Hash(study with {Fingerprint=""})) return false;
        var index=new SceneEvidenceIndex(source);
        var notes=draft.Literary!.Observations.ToLookup(n=>(n.Chapter,n.Evidence.ParagraphId));
        bool Cited(StudioEvidence evidence,int chapter,string? observer) =>
            evidence is {ParagraphId:not null,Quote.Length:>=8 and <=240} &&
            index.Locate(evidence,chapter,out var p,out _) && LiteraryCue.Anchored(p.Text,evidence.Quote) &&
            FullBookCompiler.Sentences(p.Text).Any(s=>s==evidence.Quote ||
                s.Length>240 && PassageIndex.Phrases(s).Contains(evidence.Quote)) &&
            SourceObserver(notes[(chapter,evidence.ParagraphId)],evidence)==observer;
        foreach (var assignment in study.Assignments!)
        {
            var pair=assignment.Pair!;
            if (pair.CrossCheck is {} other && (study.Version<5 ||
                !CrossCheckValid(index,other,assignment.EarlierChapter,assignment.Chapter))) return false;
            if (!Cited(pair.Earlier,assignment.EarlierChapter,pair.EarlierObserver) ||
                !Cited(pair.Later,assignment.Chapter,pair.LaterObserver) ||
                assignment.Outcome=="reviewed" && !study.Findings.Any(f=>f.Area==assignment.Area &&
                    f.EarlierChapter==assignment.EarlierChapter && f.Chapter==assignment.Chapter &&
                    f.Earlier==pair.Earlier && f.Later==pair.Later)) return false;
        }
        return true;
    }
}
