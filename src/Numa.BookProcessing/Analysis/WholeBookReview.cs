namespace Numa.BookStudio;

// Editorial only. The reader never receives these interpretations, alternative
// readings, or a later citation as evidence about an earlier character.
public sealed record WholeBookFinding(string Category,string Interpretation,string Alternative,
    string Decision,string Reason,StudioEvidence Earlier,StudioEvidence Later,StudioEvidence? Challenge,bool Revised)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EditorialEvidence? Verification { get; init; }
}

public sealed record WholeBookReview(int Version,string SourceHash,int Chapters,int RepresentedChapters,
    int EvidenceCount,int Proposals,int Rejected,int Unverified,IReadOnlyList<WholeBookFinding> Findings)
{
    public IReadOnlyList<StudioEvidence> Evidence { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WholeBookHierarchy? Hierarchy { get; init; }
}

public static partial class WholeBookAnalysis
{
    internal static readonly string[] Categories =
        ["theme","motif","foreshadowing","subtext","reliability","ambiguity","conflict","intent"];
    private const int Limit = 36;
    private const int QuoteLimit = 360;
    private const int PerPass = 4;
    private sealed record Entry(int Index,int Chapter,string Text);
    private sealed record Passage(int Chapter,StudioEvidence Evidence);

    internal static int SelectedChapters(ImportedBook source,LiteraryReading reading,string depth,CancellationToken token) =>
        Select(source,reading,token,WholeBookHierarchy.Normalize(depth)).SelectMany(p=>p).DistinctBy(p=>p.Chapter).Count();

    // Divide the evidence budget between chronological coverage and close
    // readings. A chapter with many observations cannot crowd out the ending.
    private static Passage[][] Select(ImportedBook source,LiteraryReading reading,CancellationToken token,string depth)
    {
        var priority = reading.Observations.Where(o => o.Basis != "proposal")
            .GroupBy(o => o.Evidence.ParagraphId,StringComparer.Ordinal)
            .ToDictionary(g => g.Key,g => g.OrderByDescending(o => o.Importance).First(),StringComparer.Ordinal);
        var focus = (reading.Assessment?.Findings ?? []).Where(f => f.Importance == 3)
            .SelectMany(f => new[] { f.Earlier,f.Evidence }).OfType<StudioEvidence>()
            .Select(f => f.ParagraphId).ToHashSet(StringComparer.Ordinal);
        var representatives = new List<(int Order,int Score)>();
        int order = 0;
        var additional = new List<(int Order,int Score)>();
        foreach (var chapter in source.Chapters)
        {
            token.ThrowIfCancellationRequested();
            var best = (-1,-1);
            foreach (var paragraph in chapter.Paragraphs)
            {
                var score = (priority.GetValueOrDefault(paragraph.Id)?.Importance ?? 0) +
                    (focus.Contains(paragraph.Id) ? 4 : 0);
                if (score > best.Item2) best = (order,score);
                if (score > 0) additional.Add((order,score));
                order++;
            }
            if (best.Item1 >= 0) representatives.Add(best);
        }
        var chosen = StudioSource.Sample(representatives,24)
            .Concat(representatives.OrderByDescending(p => p.Score))
            .Concat(additional.OrderByDescending(p => p.Score)).Select(p => p.Order)
            .Concat(Enumerable.Range(0,order)).Distinct().Take(Limit).ToHashSet();
        var result = new List<Passage>();
        var missing = new List<Passage>();
        var representativesByOrder=representatives.Select(r=>r.Order).ToHashSet();
        var positions=new Dictionary<string,(int Order,int Chapter)>(StringComparer.Ordinal);
        order = 0;
        foreach (var chapter in source.Chapters)
        {
            token.ThrowIfCancellationRequested();
            foreach (var p in chapter.Paragraphs)
            {
                var number = order++;
                positions.Add(p.Id,(number,chapter.Number));
                if (!chosen.Contains(number) && !representativesByOrder.Contains(number)) continue;
                var text=ManuscriptIndex.Excerpt(p.Text,priority.GetValueOrDefault(p.Id)?.Evidence.Quote);
                if (!string.IsNullOrWhiteSpace(text))
                    (chosen.Contains(number) ? result : missing).Add(new(chapter.Number,new(p.Id,text)));
            }
        }
        var panels=new List<Passage[]> { result.ToArray() };
        if (missing.Count==0) return panels.ToArray();
        // The global selection is shared with older checkpoints. Additional
        // sequences reserve space for distant echoes and possible objections.
        var index=new ManuscriptIndex(source,reading,token);
        var canonical=result.Concat(missing).ToDictionary(p=>p.Evidence.ParagraphId);
        foreach (var group in StudioSource.Sample(missing,(WholeBookHierarchy.Budget(depth)-1)*30).Chunk(30))
        {
            token.ThrowIfCancellationRequested();
            var panel=group.ToDictionary(p=>p.Evidence.ParagraphId);
            foreach (var e in StudioSource.Sample(group,8).SelectMany(p=>index.Related(p.Evidence,2))
                .Concat(result.Take(1).Concat(result.TakeLast(1)).Select(p=>p.Evidence)))
            {
                var id=e.ParagraphId;
                if (!canonical.TryGetValue(id,out var passage))
                    canonical.Add(id,passage=new(positions[id].Chapter,e));
                panel.TryAdd(id,passage);
                if (panel.Count==Limit) break;
            }
            panels.Add(panel.Values.OrderBy(p=>positions[p.Evidence.ParagraphId].Order).ToArray());
        }
        return panels.ToArray();
    }

    private static bool DistinctReadings(string? interpretation,string? alternative) =>
        StudioSource.Short(interpretation,360) && StudioSource.Short(alternative,300) &&
        StudioSource.Key(interpretation!) != StudioSource.Key(alternative!);

    public static bool Valid(WholeBookReview review,ImportedBook source)
    {
        int panels=review.Hierarchy?.Sequences?.Count??1;
        if (panels is <1 or >16 || review.Version is not (1 or 2) || review.SourceHash != source.Sha256 || review.Chapters != source.Chapters.Count ||
            review.Evidence is not { Count: >= 1 } || review.Evidence.Count>Limit*panels ||
            review.Evidence.Count==1 && review.Hierarchy==null || review.Evidence.Count != review.EvidenceCount ||
            review.Findings==null || review.Proposals < review.Findings.Count ||
            review.Proposals > 2*PerPass*panels || review.Unverified<0 || review.Unverified>7*panels ||
            review.Rejected<0 || review.Rejected>192*panels)
            return false;
        var order = new Dictionary<StudioEvidence,int>();
        var chapters = new HashSet<int>();
        foreach (var ch in source.Chapters)
        foreach (var paragraph in ch.Paragraphs)
        {
            if (order.Count == review.EvidenceCount) break;
            var evidence = review.Evidence[order.Count];
            if (evidence == null || !StudioSource.Short(evidence.Quote,QuoteLimit)) return false;
            if (paragraph.Id != evidence.ParagraphId) continue;
            if (!paragraph.Text.Contains(evidence.Quote,StringComparison.Ordinal) ||
                !order.TryAdd(evidence,order.Count)) return false;
            chapters.Add(ch.Number);
        }
        if (order.Count != review.EvidenceCount || chapters.Count != review.RepresentedChapters) return false;
        var used = new HashSet<(string,int,int)>();
        foreach (var row in review.Findings)
        {
            if (row == null || !Categories.Contains(row.Category) ||
                !DistinctReadings(row.Interpretation,row.Alternative) || !StudioSource.Short(row.Reason,360) ||
                row.Decision is not ("supported" or "ambiguous" or "withheld") ||
                row.Category is "intent" or "ambiguity" && row.Decision == "supported" ||
                row.Earlier == null || row.Later == null || !order.TryGetValue(row.Earlier,out var earlier) ||
                !order.TryGetValue(row.Later,out var later) || earlier >= later ||
                row.Challenge != null && (!order.ContainsKey(row.Challenge) ||
                    row.Challenge == row.Earlier || row.Challenge == row.Later) ||
                !used.Add((row.Category,earlier,later))) return false;
            if (row.Verification is { } check && (review.Version == 1 ||
                !EditorialEvidenceChecks.Valid(check,row.Earlier.Quote,row.Later.Quote,row.Alternative))) return false;
            if (review.Version == 2 && row.Decision != "withheld" && !Verified(row)) return false;
        }
        return review.Hierarchy?.Valid(review,source)??true;
    }

    private static bool Verified(WholeBookFinding row) =>
        row.Verification is { Passed:true } proof &&
        EditorialEvidenceChecks.HasSourceFigures(row.Interpretation+" "+row.Alternative,row.Earlier.Quote,row.Later.Quote,proof);
}
