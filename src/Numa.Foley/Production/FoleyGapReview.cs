using Numa.Core;

namespace Numa.Foley;

public sealed record FoleySetting(string SceneId,int Chapter,string Setting,string? Profile);

public sealed record FoleyGap(string Source,string Layer,string? Context,string? Style,string? Material,int Seconds,
    int Uses,int Uncovered,int Conflicts,int CompatibleTakes,int UsedTakes,
    int Priority,double? EditorialAffinity,string Action,IReadOnlyList<int> Chapters);

public sealed record FoleyRepeat(string RecordingId,string Mode,int Uses,int Chapters,int FirstChapter,int? Seconds);

public sealed record FoleyGapReport(int Version,string BookId,string Edition,string Digest,
    int Placements,int AuthoredPlacements,int Stops,int Cues,int Covered,int Pending,int MappedScenes,
    int ReviewedExamples,int UnassignedExamples,bool PartialLibrary,bool Limited,int IssueGroups,
    IReadOnlyList<FoleyGap> Items)
{
    public IReadOnlyList<FoleyRepeat> FrequentAuthoredTakes { get; init; } = [];
    public string Summary => $"{Covered}/{Cues} cue requests covered, {AuthoredPlacements} authored placements, " +
        $"{MappedScenes} mapped scenes and {IssueGroups} sound groups to review." +
        (PartialLibrary ? " Verify the complete inventory before acting." : "") +
        (Limited ? " The scan reached its limit." : "") +
        (IssueGroups>Items.Count ? $" Showing the top {Items.Count} groups." : "");
}

// This is an editorial queue. A missing placement can be deliberate silence.
// The report contains sound classes and chapter numbers, never scene text,
// cast, recording prompts, search terms, coordinates or private place names.
internal static class FoleyGapReview
{
    private const int MaxSignatures=1024, MaxItems=96;
    private sealed record Demand(string Source,string Layer,string? Context,string? Style,string? Material,int Seconds);
    private sealed class Group
    {
        internal int Uses,Uncovered,Conflicts,Short,Examples;
        internal bool BroadOnly,LimitedTimes;
        internal readonly HashSet<string> Candidates=new(StringComparer.Ordinal);
        internal readonly HashSet<string> Used=new(StringComparer.Ordinal);
        internal readonly SortedSet<int> Chapters=[];
        internal readonly double[] Vector=new double[Features];

        internal void Visit(int chapter)
        {
            Uses++;
            if (Chapters.Count<8) Chapters.Add(chapter);
        }
    }

    // Fit two centroids from this edition's approved placements and unattached
    // requests. The latter are unlabelled examples, never editorial rejections.
    // Refit on every audit so a corrected sheet replaces the earlier signal.
    private const int Features=7;
    private sealed class Preference
    {
        private readonly double[] reviewed=new double[Features], unassigned=new double[Features];
        internal int Reviewed { get; private set; }
        internal int Unassigned { get; private set; }

        internal void Observe(Group group,FoleyNeed need,bool supported,bool located,int compatible,int frequency)
        {
            ReadOnlySpan<double> vector=[
                need.Loop ? 1 : 0, Math.Min(1,need.Seconds/12d), need.Voice!=null ? 1 : 0,
                need.Material!=null || need.Style!=null ? 1 : 0, located ? 1 : 0,
                Math.Min(1,compatible/4d), Math.Min(1,Math.Log2(1+frequency)/5)];
            var centre=supported ? reviewed : unassigned;
            if (supported) Reviewed++; else Unassigned++;
            group.Examples++;
            for (var i=0;i<Features;i++)
            {
                centre[i]+=vector[i];
                group.Vector[i]+=vector[i];
            }
        }

        internal double? Affinity(Group group)
        {
            if (group.Examples==0 || Reviewed<2 || Unassigned<2) return null;
            double yes=0,no=0;
            for (var i=0;i<Features;i++)
            {
                var x=group.Vector[i]/group.Examples;
                yes+=Math.Pow(x-reviewed[i]/Reviewed,2);
                no+=Math.Pow(x-unassigned[i]/Unassigned,2);
            }
            return yes+no<1e-8 ? null : Math.Round(no/(yes+no),3);
        }
    }

    internal static FoleyGapReport Assess(ISoundEdition edition,IReadOnlyList<FoleyNeed> needs,
        FoleyInventory inventory,FoleyLibraryIndex library,IReadOnlyList<FoleySetting> settings,
        IReadOnlyList<SoundPerformance> additions,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var clips=inventory.Clips.Where(c=>c.Approved).DistinctBy(c=>c.Id).ToDictionary(c=>c.Id,StringComparer.Ordinal);
        var scenes=edition.Book.Scenes.ToDictionary(s=>s.Id,StringComparer.Ordinal);
        var placed=inventory.Existing.Concat(additions).ToLookup(p=>p.SceneId,StringComparer.Ordinal);
        var proposed=additions.Select(p=>(p.SceneId,p.Key)).ToHashSet();
        var located=settings.Select(s=>s.SceneId).ToHashSet(StringComparer.Ordinal);
        var groups=new Dictionary<Demand,Group>();
        Group Get(Demand demand)
        {
            if (!groups.TryGetValue(demand,out var group)) groups.Add(demand,group=new());
            return group;
        }

        var model=new Preference();
        var selected=needs.Take(SoundPerformanceSheet.MaximumEvents).ToArray();
        int cues=0,covered=0,pending=0,signatures=0;
        foreach (var cluster in selected.GroupBy(n=>n.RecordingRequest()))
        {
            token.ThrowIfCancellationRequested();
            if (++signatures>MaxSignatures) break;
            var request=cluster.Key;
            var matches=library.CompatibleTakes(request);
            var context=FoleyLibraryIndex.ContextLabel(request);
            foreach (var need in cluster)
            {
                token.ThrowIfCancellationRequested();
                if (!scenes.TryGetValue(need.SceneId,out var scene)) continue;
                var cue=need.Key.Split(':',2)[0];
                if (edition.Book.SoundFile(cue,scene.Chapter)!=null) continue;
                var events=placed[need.SceneId];
                var current=events.FirstOrDefault(e=>e.Key==need.Key);
                // A custom editorial cue and a native action use different keys
                // at the same passage. Do not propose scoring the action twice.
                if (current==null && events.Any())
                {
                    var anchor=scene.PassageSounds?.FirstOrDefault(s=>$"{s.Cue}:{s.Start}"==need.Key) ??
                        new SoundPerformance(need.SceneId,need.Key,[]).AdditionalSound();
                    if (anchor!=null)
                        current=events.FirstOrDefault(e=>e.Parts[0].Mode==(need.Loop ? "loop" : "once") &&
                            e.AdditionalSound() is { } span && span.Start<anchor.Start+anchor.Length &&
                            anchor.Start<span.Start+span.Length);
                }
                if (current==null && inventory.Pending.Contains((need.SceneId,need.Key))) { pending++; continue; }
                var part=current?.Parts[0];
                if (part?.Mode=="stop") continue;
                var clip=part==null ? null : clips.GetValueOrDefault(part.RecordingId);
                var newlyProposed=proposed.Contains((need.SceneId,need.Key));
                var conflict=part!=null && !newlyProposed && (clip==null && !inventory.Truncated ||
                    clip is { CastSpecific:false } && part.Mode==null &&
                    !FoleyLibraryIndex.CompatibleContext(request.Source,request.Description,clip.Keywords,clip.Prompt));
                var group=Get(new(request.Source,need.Loop ? "loop" : "effect",context,need.Style,need.Material,need.Seconds));
                group.Visit(scene.Chapter);
                foreach (var match in matches) group.Candidates.Add(match.Id);
                cues++;
                if (part==null || conflict) group.Uncovered++;
                else
                {
                    covered++;
                    group.Used.Add(part.RecordingId);
                    if (clip?.Seconds is int length && length*2<need.Seconds) group.Short++;
                }
                if (conflict) group.Conflicts++;
                if (!inventory.Truncated && !newlyProposed && (part==null || clip!=null))
                    model.Observe(group,need,part!=null && !conflict,located.Contains(need.SceneId),matches.Count,cluster.Count());
            }
        }

        var tagged=clips.Values.Where(c=>!c.CastSpecific).Select(c=>(Clip:c,Tag:SoundscapeTag.Parse(c)))
            .Where(x=>x.Tag!=null).ToLookup(x=>(x.Tag!.Setting,x.Tag!.Layer));
        foreach (var site in settings.GroupBy(s=>(s.Setting,s.Profile)))
        {
            token.ThrowIfCancellationRequested();
            var name=site.Key.Profile ?? site.Key.Setting;
            foreach (var (layer,seconds) in new[] { ("bed",10), ("texture",5), ("detail",2) })
            {
                var specific=tagged[(name,layer)];
                var fallback=tagged[(site.Key.Setting,layer)];
                var takes=specific.Concat(fallback).DistinctBy(x=>x.Clip.Id).ToArray();
                var group=Get(new(name,layer,site.Key.Setting,null,null,seconds));
                foreach (var location in site) group.Visit(location.Chapter);
                group.BroadOnly=!specific.Any() && fallback.Any();
                if (takes.Length==0) group.Uncovered=group.Uses;
                else
                {
                    var times=takes.Select(x=>x.Tag!.Time).ToHashSet();
                    group.LimitedTimes=!times.Contains("any") && !times.IsSupersetOf(["morning","day","evening","night"]);
                    if (takes.All(x=>x.Clip.Seconds*2<seconds)) group.Short=group.Uses;
                    foreach (var take in takes) group.Candidates.Add(take.Clip.Id);
                }
            }
        }

        var items=new List<FoleyGap>();
        foreach (var (demand,group) in groups)
        {
            var mapped=demand.Layer is "bed" or "detail" or "texture";
            var variants=group.Candidates.Union(group.Used).Count();
            var action=group.Conflicts>0 ? "Review incompatible placements" :
                group.Uncovered>0 && inventory.Truncated ? "Verify the complete library" :
                group.Uncovered>0 && variants==0 ? "Review a missing take" :
                group.Uncovered>0 ? "Audition existing takes" :
                group.Short>0 ? "Check short recordings" :
                group.LimitedTimes ? "Check time-of-day coverage" :
                group.BroadOnly ? "Review the broader setting fallback" :
                group.Uses>=3 && variants<2 ? "Check repeated use of one take" :
                !mapped && group.Uses>=4 && group.Used.Count==1 ? "Audition alternate takes" : null;
            if (action==null) continue;
            var affinity=model.Affinity(group);
            var priority=(int)Math.Round(30d*group.Uncovered/group.Uses +
                Math.Min(20,Math.Log2(group.Uses+1)*4) + (variants==0 ? 15 : variants==1 ? 8 : 0) +
                (group.Conflicts>0 ? 15 : 0) + (group.Short>0 || group.LimitedTimes ? 8 : 0) +
                (affinity ?? .5)*12);
            items.Add(new(demand.Source,demand.Layer,demand.Context,demand.Style,demand.Material,demand.Seconds,group.Uses,
                group.Uncovered,group.Conflicts,group.Candidates.Count,group.Used.Count,priority,affinity,action,[..group.Chapters]));
        }
        var authored=inventory.Existing.Where(e=>e.Parts[0].Mode!=null).ToArray();
        // Include authored sounds even when no native cue describes the event.
        // A multi-part take at one anchor counts once. A stop is never a replay.
        var frequent=authored.Where(e=>e.Parts[0].Mode!="stop")
            .SelectMany(e=>e.Parts.DistinctBy(p=>p.RecordingId)
                .Select(p=>(p.RecordingId,p.Mode,Chapter:scenes[e.SceneId].Chapter)))
            .GroupBy(p=>(p.RecordingId,p.Mode)).Where(g=>g.Count()>=3)
            .OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key.RecordingId,StringComparer.Ordinal)
            .Take(16).Select(g=>new FoleyRepeat(g.Key.RecordingId,g.Key.Mode!,g.Count(),
                g.Select(p=>p.Chapter).Distinct().Count(),g.Min(p=>p.Chapter),clips.GetValueOrDefault(g.Key.RecordingId)?.Seconds))
            .ToArray();
        return new(1,edition.Book.Id,edition.Book.Edition,edition.Digest,inventory.Existing.Count+additions.Count,
            authored.Length,authored.Count(x=>x.Parts[0].Mode=="stop"),cues,covered,pending,located.Count,
            model.Reviewed,model.Unassigned,inventory.Truncated,signatures>MaxSignatures ||
            needs.Count>=SoundPerformanceSheet.MaximumEvents ||
            selected.GroupBy(n=>n.SceneId).Any(g=>g.Count()>=StorySound.MaximumPassageSounds),items.Count,
            items.OrderByDescending(g=>g.Priority).ThenBy(g=>g.Source,StringComparer.Ordinal)
                .ThenBy(g=>g.Layer,StringComparer.Ordinal).Take(MaxItems).ToArray()) { FrequentAuthoredTakes=frequent };
    }
}
