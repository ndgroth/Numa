namespace Numa.BookStudio.Pages;

public sealed class CharacterAdaptationForm
{
    public bool Enabled { get; set; }
    public string? Routine { get; set; }
    public string? Significance { get; set; }
    public string? CopingPurpose { get; set; }
    public int FamiliarAfter { get; set; }=2;
    public int SensitiveAfter { get; set; }=2;
    public int? RecoveryMinutes { get; set; }
    public bool CopingRelieves { get; set; }
    public List<RoutineRow> Experiences { get; set; }=Enumerable.Range(0,Numa.Core.ObserverAdaptation.Limit)
        .Select(_=>new RoutineRow()).ToList();

    internal CharacterAdaptationPlan? Read(Func<int?,ResponseSite?>? choice,ResponsePathForm practised,
        ResponsePathForm cope,int order,string cue)
    {
        if (!Enabled) return null;
        if (Experiences.Count>Numa.Core.ObserverAdaptation.Limit)
            throw new InvalidDataException("Use at most eight routine observations.");
        var rows=new List<RoutineEvidence>();
        foreach (var item in Experiences)
        {
            if (item.Empty) continue;
            if (item.Site==null || choice?.Invoke(item.Site) is not {} site || string.IsNullOrWhiteSpace(item.Cue) ||
                string.IsNullOrWhiteSpace(item.Sense) || string.IsNullOrWhiteSpace(item.Effect))
                throw new InvalidDataException("Choose the observed action, channel, exact cue and effect. Leave unused rows empty.");
            rows.Add(new(site,item.Sense,item.Cue.Trim(),item.Effect));
        }
        return new(Routine?.Trim() ?? "",Significance?.Trim() ?? "",CopingPurpose?.Trim() ?? "",FamiliarAfter,
            SensitiveAfter,RecoveryMinutes,rows,practised.Path(order,cue),cope.Path(order,cue),CopingRelieves);
    }
}

public sealed class RoutineRow
{
    public int? Site { get; set; }
    public string? Cue { get; set; }
    public string? Sense { get; set; }
    public string? Effect { get; set; }
    internal bool Empty=>Site==null && string.IsNullOrWhiteSpace(Cue) &&
        string.IsNullOrWhiteSpace(Sense) && string.IsNullOrWhiteSpace(Effect);
}
