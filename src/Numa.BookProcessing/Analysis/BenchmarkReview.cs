namespace Numa.BookStudio;

public sealed record ImprovementRound(int Proposed,int Kept,int Before,int After,string Outcome);

internal sealed record BenchmarkRow(BenchmarkMeasure Subject,BenchmarkMeasure? Reference,
    decimal? Difference,string Status,int Priority);

public sealed partial record BenchmarkReview(int Version,string SourceHash,string Fingerprint,
    EditionBenchmark Before,EditionBenchmark? Reference,IReadOnlyList<string> Priorities,int Revisited,int Repairs)
{
    internal const int MaximumPriorities=3;
    public int WorldAdditions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Reverted {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ExchangeAdditions {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Preserved {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ImprovementRound>? Rounds { get; init; }

    internal static IReadOnlyList<BenchmarkRow> Compare(EditionBenchmark subject,EditionBenchmark? reference)
    {
        if (!subject.Valid() || reference!=null && !reference.Valid()) return [];
        decimal? Rate(BenchmarkMeasure? row) => row is {Total:>0} ? 100m*row.Passed/row.Total : null;
        var rows=subject.Measures.Select(m=>
        {
            var other=reference?.Measures.SingleOrDefault(r=>r.Area==m.Area);
            var value=Rate(m);
            decimal? difference=value-Rate(other);
            string status=value==null ? "Unmeasured" : reference==null ? "No reference" :
                difference==null ? "Reference unmeasured" : difference<0 ? "Below reference" :
                difference>0 ? "Above reference" : "At reference";
            return new BenchmarkRow(m,other,difference,status,0);
        }).ToArray();
        // Keep missing denominators separate from genuine shortfalls. When
        // a reference cannot be measured, use the book's own remaining gaps.
        var order=rows.Where(r=>r.Difference<0 || r.Difference==null && r.Subject.Passed<r.Subject.Total)
            .OrderByDescending(r=>r.Difference.HasValue)
            .ThenByDescending(r=>r.Difference is decimal d ? -d : 100m-Rate(r.Subject))
            .ThenBy(r=>r.Subject.Sample)
            .Take(MaximumPriorities).Select((r,i)=>(r.Subject.Area,Rank:i+1))
            .ToDictionary(p=>p.Area,p=>p.Rank);
        return rows.Select(r=>r with { Priority=order.GetValueOrDefault(r.Subject.Area) }).ToArray();
    }

    private static string[] Prioritize(EditionBenchmark draft,EditionBenchmark? reference) =>
        Compare(draft,reference).Where(r=>r.Priority>0).OrderBy(r=>r.Priority).Select(r=>r.Subject.Area).ToArray();

    internal static bool Valid(StudioDraft draft,ImportedBook source)
    {
        if (draft.BenchmarkReview is not {Version:1,Before:{} before,Priorities:{Count:<=MaximumPriorities}} review ||
            !draft.IncludesCompleteSource || review.SourceHash!=source.Sha256 ||
            draft.Literary?.SourceHash!=source.Sha256 || !before.Valid() ||
            review.Reference!=null && !review.Reference.Valid() ||
            !review.Priorities.SequenceEqual(Prioritize(before,review.Reference)) ||
            review.Preserved<0 || review.Preserved>before.Played || review.WorldAdditions<0 || !review.ValidRounds() || review.Revisited!=(draft.Direction?.Targets.Count??0) ||
            review.ExchangeAdditions is <0 or >3 || review.Repairs!=review.WorldAdditions+review.ExchangeAdditions+(draft.DecisionReview?.Verified.Count??0) ||
            !LiteraryDirection.Valid(draft,source) || !LiterarySpecialists.Valid(draft,source) ||
            draft.DecisionReview?.Matches(draft)==false) return false;
        return review.Fingerprint==review.Stamp(draft);
    }

    private bool ValidRounds()
    {
        if (Rounds==null) return WorldAdditions<=3;
        if (Rounds.Count>3) return false;
        var measure=Before.Measures.Single(m=>m.Area=="World completeness");
        int current=measure.Passed;
        foreach (var round in Rounds)
        {
            if (round==null || round.Before!=current || round.Proposed is <0 or >3 ||
                round.Kept!=0 && round.Kept!=round.Proposed ||
                round.After!=current+round.Kept || round.After>measure.Total ||
                !StudioSource.Short(round.Outcome,140)) return false;
            current=round.After;
        }
        return current-measure.Passed==WorldAdditions;
    }

    private string Stamp(StudioDraft draft)
    {
        var original=ManuscriptCast.Hash(new
        {
            Version,SourceHash,Before,Reference,Priorities,Revisited,Repairs,WorldAdditions,
            direction=draft.Direction?.Fingerprint,choices=draft.DecisionReview?.Fingerprint,
            scenes=draft.Scenes.Where(s=>s.Viewpoint!=FullBookCompiler.BaselineId)
                .Select(s=>new {s.Viewpoint,s.Order,s.Chapter,s.Location,s.PlaceId,s.Passage,s.Choices,s.Details})
        });
        var reviewed=draft.Specialists==null ? original : ManuscriptCast.Hash(new {original,draft.Specialists.Fingerprint});
        if (Rounds!=null) reviewed=ManuscriptCast.Hash(new {reviewed,Rounds});
        if (ExchangeAdditions>0) reviewed=ManuscriptCast.Hash(new {reviewed,ExchangeAdditions});
        return Reverted || Preserved>0 ? ManuscriptCast.Hash(new {reviewed,Reverted,Preserved}) : reviewed;
    }
}
