namespace Numa.Intelligence;

public sealed record EvaluationCase(int Chapter,int Turn,string? Context,IReadOnlyList<EvaluationCandidate> Candidates);
public sealed record EvaluationCandidate(string Label,string Text)
{
    public SampleTiming? Measurement {get;init;}
}
public sealed record SampleTiming(int Milliseconds,int? InputTokens,int? OutputTokens,bool? Resident);
public sealed record WritingRound(int Version,string Task,string Language,string Length,string Context,
    IReadOnlyList<EvaluationCandidate> Candidates);
public sealed record EvaluationScores(int Voice,int Character,int Continuity,int Knowledge,int Consequences,int Quality)
{
    internal int Total()
    {
        int[] values=[Voice,Character,Continuity,Knowledge,Consequences,Quality];
        if (values.Any(v=>v is <1 or >5)) throw new ArgumentOutOfRangeException(nameof(values),"Score each measure from 1 to 5.");
        return values.Sum();
    }
}
public sealed record EvaluationStanding(string Label,int Samples,int Wins,int Ties,double Average);
public sealed record EvaluationDetail(string Label,string Task,string Language,int Samples,int Warnings,
    IReadOnlyList<double> Scores);

// Owned by one developer panel. Only the current round retains text.
// Feedback cannot alter a story, provider routing or another reader's session.
public sealed class BlindEvaluation
{
    public const int MaximumRounds=100, MaximumLabelLength=80, MaximumPassageLength=4000;
    private EvaluationCandidate[] candidates=[];
    private readonly Dictionary<string,EvaluationStanding> results=new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Label,string Task,string Language,EvaluationScores Score)> evidence=[];
    private string purpose="Prose",language="Other";
    public static IReadOnlyList<string> Tasks { get; }=Array.AsReadOnly(new[]
        {"Prose","Interpretation","Continuity","Character","Social","Direction","Journal","Review"});
    public IReadOnlyList<EvaluationDetail> Details=>evidence.GroupBy(v=>(v.Label,v.Task,v.Language))
        .Select(g=>new EvaluationDetail(g.Key.Label,g.Key.Task,g.Key.Language,g.Count(),
            g.Count(v=>v.Score.Knowledge<=2 || v.Score.Continuity<=2),
            [g.Average(v=>v.Score.Voice),g.Average(v=>v.Score.Character),g.Average(v=>v.Score.Continuity),
             g.Average(v=>v.Score.Knowledge),g.Average(v=>v.Score.Consequences),g.Average(v=>v.Score.Quality)]))
        .OrderBy(v=>v.Task).ThenBy(v=>v.Language).ThenBy(v=>v.Warnings).ThenByDescending(v=>v.Scores.Average()).ToArray();
    public IReadOnlyList<string> Passages { get; private set; }=[];
    public IReadOnlyList<EvaluationCandidate> Revealed { get; private set; }=[];
    public IReadOnlyList<EvaluationStanding> Standings=>results.Values.OrderByDescending(s=>s.Average)
        .ThenBy(s=>s.Label,StringComparer.Ordinal).ToArray();
    public bool CanVote=>candidates.Length>0 && Revealed.Count==0;
    public int Rounds { get; private set; }

    public void Start(IReadOnlyList<EvaluationCandidate> options,string task="Prose",string language="Other")
    {
        if (Rounds>=MaximumRounds) throw new ArgumentException("Clear the session before starting another 100 rounds.");
        if (!Tasks.Contains(task) || language is not ("English" or "French" or "Other") ||
            options is not {Count:2 or 3} || options.Any(x=>x==null ||
            string.IsNullOrWhiteSpace(x.Label) || x.Label.Length>MaximumLabelLength || x.Label.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(x.Text) || x.Text.Length>MaximumPassageLength) ||
            options.DistinctBy(x=>x.Label.Trim(),StringComparer.OrdinalIgnoreCase).Count()!=options.Count ||
            options.DistinctBy(x=>x.Text.Trim(),StringComparer.Ordinal).Count()!=options.Count)
            throw new ArgumentException("Supply two or three different passages with distinct labels.");
        candidates=options.Select(x=>x with {Label=x.Label.Trim(),Text=x.Text.Trim()}).ToArray();
        purpose=task;
        this.language=language;
        Random.Shared.Shuffle(candidates);
        Passages=candidates.Select(x=>x.Text).ToArray();
        Revealed=[];
    }

    public WritingRound LoadRound(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length>18000)
            throw new ArgumentException("Choose a single comparison.");
        var round=System.Text.Json.JsonSerializer.Deserialize<WritingRound>(json,new System.Text.Json.JsonSerializerOptions(
            System.Text.Json.JsonSerializerDefaults.Web)
        {
            AllowDuplicateProperties=false,MaxDepth=8,RespectRequiredConstructorParameters=true,RespectNullableAnnotations=true,
            UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
        });
        if (round is not {Version:1,Task:"Prose" or "Journal",Length:"short" or "long",
            Context.Length:>0 and <=600,Candidates.Count:2 or 3} || round.Candidates.Any(c=>
            c?.Measurement is not {Milliseconds:>=0 and <=180000} m ||
            m.InputTokens is <0 or >100000 || m.OutputTokens is <0 or >8192))
            throw new ArgumentException("Invalid comparison metadata.");
        Start(round.Candidates,round.Task,round.Language);
        return round;
    }

    public void Vote(int? winner,IReadOnlyList<EvaluationScores> scores)
    {
        if (!CanVote) throw new InvalidOperationException("Start a new comparison first.");
        if (winner<0 || winner>=candidates.Length || scores==null || scores.Count!=candidates.Length ||
            scores.Any(s=>s==null)) throw new ArgumentException("Score every passage and select a valid result.");
        var totals=scores.Select(s=>s.Total()).ToArray();
        for (int i=0;i<candidates.Length;i++)
        {
            var label=candidates[i].Label;
            var old=results.GetValueOrDefault(label) ?? new(label,0,0,0,0);
            evidence.Add((old.Label,purpose,language,scores[i]));
            results[label]=new(label,old.Samples+1,old.Wins+(winner==i ? 1 : 0),old.Ties+(winner==null ? 1 : 0),
                (old.Average*old.Samples+totals[i]/6d)/(old.Samples+1));
        }
        Rounds++;
        Revealed=Array.AsReadOnly(candidates);
    }

    public void DiscardRound()
    {
        candidates=[];
        Revealed=[];
        Passages=[];
    }

    public void Clear()
    {
        DiscardRound();
        Rounds=0;
        results.Clear();
        evidence.Clear();
    }
}

internal static class EvaluationAgent
{
    internal static EvaluationCase? Compare(int chapter,int turn,string original,string delivered)
    {
        if (turn<1 || original.Length is 0 or >4000 || delivered.Length is 0 or >4000 ||
            original.Trim()==delivered.Trim() || string.IsNullOrWhiteSpace(original) ||
            string.IsNullOrWhiteSpace(delivered)) return null;
        return new(chapter,turn,null,[new("Original",original),new("Saved reading",delivered)]);
    }
}
