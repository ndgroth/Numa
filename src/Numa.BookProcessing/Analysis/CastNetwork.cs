namespace Numa.BookStudio;

// Private projections of this revision only. A shared paragraph is an
// index entry, never evidence of a relationship, knowledge or allegiance.
internal sealed record CastNetworkReport(int Chapters,int Paragraphs,int Roles,int RecurringRoles,
    int PairCount,int DirectedPairCount,int GroupCount,int Gaps,int SkippedCrowds,
    IReadOnlyList<NetworkPerson> People,IReadOnlyList<NetworkPair> Pairs,
    IReadOnlyList<NetworkGroup> Groups,IReadOnlyList<NetworkPriority> Priorities)
{
    internal GroupStudy? ReviewedGroups { get; init; }
}

internal sealed record NetworkMoment(int Chapter,StudioEvidence Evidence,string Kind,string? From=null,
    string? To=null,string? Interpretation=null);
internal sealed record NetworkPerson(string RoleId,string Name,int Chapters,int Paragraphs,int FirstChapter,
    int LastChapter,int ReviewedChapters,int Partners,IReadOnlyList<NetworkMoment> Moments);
internal sealed record NetworkPair(string First,string Second,int Chapters,int Paragraphs,IReadOnlyList<NetworkMoment> Moments);
internal sealed record NetworkGroup(IReadOnlyList<string> Names,int Chapters,int Paragraphs,IReadOnlyList<NetworkMoment> Moments);
internal sealed record NetworkPriority(string RoleId,string Name,int Chapter,StudioEvidence Evidence,string Reason);

internal static partial class CastNetwork
{
    // Keep only small samples of each timeline. Encounter frequency and
    // review counts continue to accrue after the display sample fills up.
    private sealed class Timeline
    {
        internal int Chapters { get; private set; }
        internal int Paragraphs { get; private set; }
        internal NetworkMoment First { get; private set; }=null!;
        internal NetworkMoment Last { get; private set; }=null!;
        private readonly List<NetworkMoment> readings=[];
        internal bool Directed { get; private set; }

        internal void Visit(NetworkMoment mention)
        {
            if (Paragraphs==0 || Last.Chapter!=mention.Chapter) Chapters++;
            if (Paragraphs++==0) First=mention;
            Last=mention;
        }

        internal void Review(NetworkMoment moment)
        {
            if (readings.Contains(moment)) return;
            bool directed=moment.From!=null && moment.To!=null;
            if (readings.Count==6)
            {
                // Preserve both the oldest and newest testimony. A new
                // incidental note must not displace the only direction.
                int remove=readings.FindIndex(1,m=>m.To==null);
                if (remove<0)
                {
                    if (!directed) return;
                    remove=1;
                }
                readings.RemoveAt(remove);
            }
            Directed|=directed;
            readings.Add(moment);
        }

        internal IReadOnlyList<NetworkMoment> Sample(IEnumerable<NetworkMoment>? between=null) =>
            readings.Prepend(First).Append(Last).Concat(between ?? []).Distinct()
                .Take(8).OrderBy(m=>m.Chapter).ToArray();
    }

    private sealed class Person(string id,string name,int index)
    {
        internal string RoleId => id;
        internal string Name => name;
        internal int Index => index;
        internal int Partners;
        internal Timeline History { get; }=new();
        private readonly Dictionary<int,NetworkMoment> sections=[];
        private int reviewed;
        private int lastReview;
        private NetworkMoment? firstGap,lastGap;
        internal int Reviewed => reviewed;

        internal void Record(NetworkMoment mention,bool examined,int section)
        {
            History.Visit(mention);
            sections.TryAdd(section,mention);
            if (examined && lastReview!=mention.Chapter)
            {
                lastReview=mention.Chapter;
                reviewed++;
                if (firstGap?.Chapter==lastReview) firstGap=null;
                if (lastGap?.Chapter==lastReview) lastGap=null;
            }
            if (lastReview==mention.Chapter) return;
            firstGap??=mention;
            lastGap=mention;
        }

        internal string? Gap => History.Chapters<2 || firstGap==null ? null :
            reviewed==0 ? "No reviewed character findings" :
            firstGap.Chapter==History.First.Chapter ? "Opening appearance needs review" :
            lastGap?.Chapter==History.Last.Chapter ? "Last appearance needs review" :
            reviewed<Math.Min(6,(History.Chapters+1)/2) ? "Sparse review between appearances" : null;

        internal IEnumerable<NetworkPriority> Focus()
        {
            if (Gap is not {} reason) yield break;
            foreach (var m in new[]{firstGap,lastGap}.OfType<NetworkMoment>().DistinctBy(m=>m.Chapter))
                yield return new(id,name,m.Chapter,m.Evidence,reason);
        }

        internal NetworkPerson Row() => new(id,name,History.Chapters,History.Paragraphs,
            History.First.Chapter,History.Last.Chapter,Reviewed,Partners,History.Sample(sections.Values));
    }

    private sealed record Pair(Person Left,Person Right,Timeline History);
    private sealed record Group(Person[] People,Timeline History);
    private static readonly CastNetworkReport Empty=new(0,0,0,0,0,0,0,0,0,[],[],[],[]);

    internal static CastNetworkReport Build(StudioDraft draft,ImportedBook source,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if (!draft.IncludesCompleteSource || draft.Cast is not {Count:>0} ||
            draft.Cast.Any(p=>p?.Id==null || p.Name==null || p.Aliases==null || p.Aliases.Contains(null!)) ||
            draft.Cast.DistinctBy(p=>p.Id).Count()!=draft.Cast.Count) return Empty;
        var groups=draft.Groups!=null && GroupReview.Valid(draft,source) ? draft.Groups : null;
        var index=new Index(draft,source,groups);
        var notes=Notes(draft,source,token).ToLookup(n=>n.Source.ParagraphId,StringComparer.Ordinal);
        foreach (var chapter in source.Chapters)
        {
            token.ThrowIfCancellationRequested();
            index.Begin(chapter.Number);
            foreach (var p in chapter.Paragraphs)
            {
                token.ThrowIfCancellationRequested();
                index.Visit(chapter.Number,p,notes[p.Id],token);
            }
        }
        return index.Report(source.Chapters.Count) with {ReviewedGroups=groups};
    }
}
