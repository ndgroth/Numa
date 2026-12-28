using Numa.Core;

namespace Numa.BookStudio;

// Compare the author's dimensions within one direction and period. Never
// project a missing value onto an author's "unknown" or "none shown" scale.
internal sealed class TraitComparison
{
    internal string First { get; }
    internal string Second { get; }
    internal string[] Rows { get; }
    internal string[] Columns { get; }
    internal int Count { get; }
    internal int Excluded { get; }
    internal string? Row { get; }
    internal string? Column { get; }
    private readonly Dictionary<(string,string),int> counts;
    internal int At(string row,string column) => counts.GetValueOrDefault((row,column));

    internal TraitComparison(IEnumerable<ThemeReview.Period> periods,string first,string second,string? row,string? column)
    {
        First=first;
        Second=second;
        var pairs=new List<(string A,string B)>();
        foreach (var period in periods)
        {
            var record=period.Record;
            if (record.SubjectId==null || record.ActorId==record.SubjectId || record.ConflictingRegisterEntry!=null ||
                record.CitedChapters.Count==0 || !record.Levels.TryGetValue(first,out var a) ||
                !record.Levels.TryGetValue(second,out var b)) {Excluded++;continue;}
            pairs.Add((a,b));
        }
        Count=pairs.Count;
        counts=pairs.CountBy(p=>p).ToDictionary();
        static string[] Values(IEnumerable<string> values) => values.Distinct(StringComparer.Ordinal)
            .OrderByDescending(ResponseReview.Strength).ThenBy(v=>v,StringComparer.Ordinal).Take(16).ToArray();
        Rows=Values(pairs.Select(p=>p.A));
        Columns=Values(pairs.Select(p=>p.B));
        if (row!=null && column!=null && At(row,column)>0) (Row,Column)=(row,column);
    }

    internal bool Includes(CastRelationship r) => r.SubjectId!=null && r.ActorId!=r.SubjectId &&
        r.ConflictingRegisterEntry==null && r.CitedChapters.Count>0 &&
        r.Levels.TryGetValue(First,out var a) && r.Levels.TryGetValue(Second,out var b) &&
        (Row==null || Row==a && Column==b);
}
