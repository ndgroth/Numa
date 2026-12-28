namespace Numa.BookStudio;

internal static partial class LiterarySpecialists
{
    private const int RequestLimit=2;

    private static bool Within(string request,int earlier,int later,int chapter) => request switch
    {
        "before"=>chapter<earlier,
        "between"=>chapter>earlier && chapter<later,
        "after"=>chapter>later,
        _=>false
    };

    // The writer can identify a gap, never a file, model or free-form query.
    // Rank a passage retrieved from both sides ahead of a one-sided match.
    private sealed class EvidenceRequests(StudioDraft draft,ImportedBook source,CancellationToken token)
    {
        private ManuscriptIndex? index;
        private Dictionary<string,int>? chapters;
        private int requests;
        internal bool Exhausted => requests>=RequestLimit;

        internal SpecialistContext? Find(Focus focus,string request)
        {
            token.ThrowIfCancellationRequested();
            if (Exhausted) return null;
            requests++;
            index??=new(source,draft.Literary!,token,draft.Cast);
            chapters??=source.Chapters.SelectMany(c=>c.Paragraphs.Select(p=>(p.Id,c.Number)))
                .ToDictionary(p=>p.Id,p=>p.Number);
            var first=index.Related(focus.Earlier.Evidence,12).DistinctBy(e=>e.ParagraphId);
            var last=index.Related(focus.Later.Evidence,12).DistinctBy(e=>e.ParagraphId);
            return first.Concat(last).Where(e=>e.Quote.Length>=8 &&
                    e.ParagraphId!=focus.Pair?.CrossCheck?.Evidence.ParagraphId &&
                    Within(request,focus.Earlier.Chapter,focus.Later.Chapter,chapters[e.ParagraphId]) &&
                    e.Quote!=focus.Earlier.Evidence.Quote && e.Quote!=focus.Later.Evidence.Quote)
                .GroupBy(e=>e.ParagraphId).OrderByDescending(g=>g.Count())
                .Select(g=>new SpecialistContext(chapters[g.Key],g.First())).FirstOrDefault();
        }
    }

    private static bool AssignmentsValid(SpecialistStudy study,ImportedBook source)
    {
        if (study.Version==1) return study.Assignments==null;
        var themes=study.Disciplines;
        if (study.Assignments is not {} assignments || assignments.Count!=study.Readings ||
            assignments.Any(a=>a==null || (themes==null
                ? a.Pair!=null || !Areas.Any(role=>role.Id==a.Area)
                : a.Pair==null || !themes.Contains(a.Area))) ||
            assignments.DistinctBy(a=>(a.Area,a.Pair==null ? 0 : a.EarlierChapter,a.Pair==null ? 0 : a.Chapter)).Count()!=assignments.Count ||
            assignments.Count(a=>a.Request!=null && a.Outcome!="limit")>RequestLimit ||
            assignments.Count(a=>a.Outcome=="reviewed")!=study.Findings.Count) return false;
        var chapters=source.Chapters.ToDictionary(c=>c.Number);
        foreach (var a in assignments)
        {
            if (!chapters.ContainsKey(a.EarlierChapter) || !chapters.ContainsKey(a.Chapter) ||
                a.EarlierChapter>=a.Chapter ||
                a.Outcome is not ("reviewed" or "missing" or "limit" or "declined" or "unsupported" or "invalid" or "uncached") ||
                a.Request is not (null or "before" or "between" or "after") ||
                (a.Outcome is "limit" or "missing")!=(a.Request!=null && a.Context==null)) return false;
            if (a.Context is {} additional && (a.Request==null ||
                !Within(a.Request,a.EarlierChapter,a.Chapter,additional.Chapter) ||
                additional.Evidence is not {ParagraphId:not null,Quote.Length:>=8 and <=360} ||
                !chapters.TryGetValue(additional.Chapter,out var chapter) ||
                !chapter.Paragraphs.Any(p=>p.Id==additional.Evidence.ParagraphId &&
                    p.Text.Contains(additional.Evidence.Quote,StringComparison.Ordinal)))) return false;
            if (a.Outcome=="reviewed" && !study.Findings.Any(f=>f.Area==a.Area &&
                f.EarlierChapter==a.EarlierChapter && f.Chapter==a.Chapter && f.Supplemented==(a.Context!=null)))
                return false;
        }
        return true;
    }
}
