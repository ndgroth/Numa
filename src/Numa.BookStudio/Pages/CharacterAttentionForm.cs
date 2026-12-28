namespace Numa.BookStudio.Pages;

public sealed class CharacterAttentionForm
{
    public bool Enabled { get; set; }
    public string? Meaning { get; set; }
    public string? Concern { get; set; }
    public int Threshold { get; set; }=2;
    public int RetentionMinutes { get; set; }=60;
    public string? HideFrom { get; set; }
    public string? WitnessCue { get; set; }
    public List<SensoryRow> Details { get; set; }=Enumerable.Range(0,Numa.Core.ObserverAttention.Limit)
        .Select(_=>new SensoryRow()).ToList();

    internal CharacterAttentionPlan? Read(Func<int?,ResponseSite?>? choice,ResponsePathForm attend,
        ResponsePathForm redirect,int returnOrder,string cue)
    {
        if (!Enabled) return null;
        if (Details.Count>Numa.Core.ObserverAttention.Limit)
            throw new InvalidDataException("Use at most eight sensory details.");
        var submitted=new Dictionary<int,int>();
        var evidence=new List<AttentionEvidence>();
        foreach (var (index,row) in Details.Index())
        {
            if (row.Empty) continue;
            if (row.Site==null || choice?.Invoke(row.Site) is not {} site || string.IsNullOrWhiteSpace(row.Cue) ||
                string.IsNullOrWhiteSpace(row.Sense) || row.EarlierRow is int n && !submitted.ContainsKey(n))
                throw new InvalidDataException("Cite an action and a sensory detail. Adaptation must refer to an earlier filled row.");
            evidence.Add(new(site,row.Sense,row.Cue.Trim(),row.Pull,row.Avoidance,
                row.EarlierRow is int earlier ? submitted[earlier] : null,
                string.IsNullOrWhiteSpace(row.Adaptation) ? null : row.Adaptation));
            submitted.Add(index+1,evidence.Count);
        }
        return new(Meaning?.Trim() ?? "",Concern?.Trim() ?? "",Threshold,RetentionMinutes,evidence,
            attend.Path(returnOrder,cue),redirect.Path(returnOrder,cue),
            string.IsNullOrWhiteSpace(HideFrom) ? null : HideFrom,
            string.IsNullOrWhiteSpace(WitnessCue) ? null : WitnessCue.Trim());
    }
}

public sealed class SensoryRow
{
    public int? Site { get; set; }
    public string? Cue { get; set; }
    public string? Sense { get; set; }
    public int Pull { get; set; }
    public int Avoidance { get; set; }
    public int? EarlierRow { get; set; }
    public string? Adaptation { get; set; }
    internal bool Empty=>Site==null && string.IsNullOrWhiteSpace(Cue) && string.IsNullOrWhiteSpace(Sense) &&
        Pull==0 && Avoidance==0 && EarlierRow==null && string.IsNullOrWhiteSpace(Adaptation);
}
