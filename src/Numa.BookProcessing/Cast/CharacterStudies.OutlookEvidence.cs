using Numa.Core;

namespace Numa.BookStudio;

internal static partial class CharacterStudies
{
    private static bool OutlookAspect(string aspect) =>
        aspect is "fear" or "boundary" or "loyalty" or "desire" or "attitude" or "change" or "conflict" or
            "insecurity" or "vulnerability" or "pressure" or "coping" or "contradiction" or "ambition";

    // A cast citation may be the only trace of a later experience. Only
    // offer an exact, single-person source to the two readers. This never
    // creates a personal observation in the general character study.
    private static ILookup<string,StudioEvidence> AdditionalOutlook(LiteraryReading reading,CastProfile[] cast)
    {
        var observed = reading.Observations.Where(o => o?.Evidence != null)
            .Select(o => o.Evidence.ParagraphId).ToHashSet();
        return cast.SelectMany(p => (p.CastObservations ?? []).Where(e => e?.ParagraphId != null &&
                e.Quote is { Length: >= 8 and <= 240 } && !observed.Contains(e.ParagraphId))
            .Select(e => (Person:p,Evidence:e)))
            .GroupBy(p => p.Evidence.ParagraphId).Where(g => g.Count() == 1).Select(g => g.First())
            .Where(p => BookProjectImporter.ContainsPhrase(p.Evidence.Quote,p.Person.Name))
            .ToLookup(p => p.Person.Id,p => p.Evidence);
    }

    private static string[][] OutlookTopics(Timeline timeline,OutlookPassage[] passages) =>
        SourceRecurrences.Topics(passages.Select(p => p.Evidence.Quote).ToArray(),
            passages.SelectMany(p => p.Others.Select(o => o.Name)).Append(timeline.Actor.Name).Concat(timeline.Actor.Aliases));

    private static IEnumerable<OutlookPassage> OutlookEvidence(Timeline timeline,CharacterStudy? study,
        IReadOnlySet<StudioEvidence> citations)
    {
        // A veto about a character's knowledge cannot establish or refute
        // a separate change of confidence. Preserve vetoes in this domain.
        var excluded = study?.Findings.Index().Where(p => OutlookAspect(p.Item.Aspect) &&
            (p.Item.Basis == "hypothesis" || !Usable(study,p.Index))).Select(p => p.Item.Evidence).ToHashSet() ?? [];
        var relevant = UsableFindings(study).Where(f => f.ActorObserved && f.Basis == "source" &&
            OutlookAspect(f.Aspect)).Select(f => f.Evidence).ToHashSet();
        foreach (var m in timeline.Witnessed)
        {
            var o = m.Observation;
            if (!citations.Contains(o.Evidence) || excluded.Contains(o.Evidence) ||
                o.Evidence.Quote.Length < 8 || o.Importance < 2) continue;
            bool flagged = relevant.Contains(o.Evidence);
            if (!flagged && o.Kind is not ("choice" or "motive" or "relationship" or "event" or "belief" or "revelation" or "routine"))
                continue;
            int weight = o.Importance + (flagged ? 6 : o.Kind is "motive" or "relationship" or "choice" ? 4 : 0);
            yield return new(o.Chapter,o.Evidence,m.Others,weight);
        }
        foreach (var passage in timeline.Additional) yield return passage;
    }

    private static OutlookPanel? SelectOutlook(Timeline timeline,CharacterStudy? study,
        IReadOnlySet<StudioEvidence> citations,IReadOnlySet<(string Actor,StudioEvidence Evidence)> declined)
    {
        if (timeline.Witnessed.Length == 0 || timeline.Witnessed.Length + timeline.Additional.Length < 2) return null;
        // Keep both ends of a long history and reserve space for turning
        // points rather than spending all the slots on repeated early events.
        var chapters = OutlookEvidence(timeline,study,citations)
            .Where(m => !declined.Contains((timeline.Actor.Id,m.Evidence)))
            .GroupBy(m => m.Chapter).Select(g => g.MaxBy(m => m.Weight)!).OrderBy(m => m.Chapter)
            .DistinctBy(m => m.Evidence.Quote).ToArray();
        if (chapters.Length < 2) return null;
        var selected = StudioSource.Sample(chapters,4).Concat(chapters.OrderByDescending(m => m.Weight))
            .DistinctBy(m => m.Chapter).Take(OutlookSources).OrderBy(m => m.Chapter).ToArray();
        if (!selected.Any(m => m.Weight > 3) &&
            (selected.Length < 3 || !OutlookTopics(timeline,selected).Any(t => t.Length != 0))) return null;
        return new(timeline,selected,selected.Sum(m => m.Weight));
    }

    // The writer can select a longer phrase in one passage and the
    // underlying subject in another. Offer a common literal subject for
    // independent review only when exactly one proposed subject fits all.
    private static void ResolveSharedTopics(Dictionary<int,ObservationShift> proposals)
    {
        foreach (var group in proposals.GroupBy(p => (p.Value.Dimension,p.Value.Toward)))
        {
            var topics = group.Select(p => p.Value.Topic).Distinct().ToArray();
            if (topics.Length < 2) continue;
            var common = topics.Where(t => group.All(p => PerspectiveEvidence.UniqueCue(p.Value.Point.Evidence.Quote,t)
                && PerspectiveEvidence.SupportsCue(p.Value.Point.Evidence.Quote,t,p.Value.Point.Cue))).ToArray();
            if (common is not [var subject]) continue;
            foreach (var (number,shift) in group) proposals[number] = shift with { Topic=subject };
        }
    }

    private static ObservationShift? BindShift(string actor,string? toward,OutlookPassage source,string topic,string kind,string cue)
    {
        if (!PerspectiveEvidence.Outlook(kind) || toward==null && PerspectiveEvidence.NeedsCounterpart(kind) ||
            !PerspectiveEvidence.Valid(kind,topic,source.Evidence.Quote) ||
            !PerspectiveEvidence.UniqueCue(source.Evidence.Quote,cue) ||
            !PerspectiveEvidence.SupportsCue(source.Evidence.Quote,topic,cue) ||
            toward != null && !source.Others.Any(p => p.Id == toward &&
                BookProjectImporter.ContainsPhrase(source.Evidence.Quote,p.Name))) return null;
        return new(actor,toward,topic,PerspectiveEvidence.Lane(kind),
            new(source.Chapter,source.Evidence,cue,PerspectiveEvidence.OutlookDelta(kind)));
    }

    private static OutlookArc[] Arcs(IEnumerable<ObservationShift> shifts) =>
        shifts.GroupBy(p => (p.Actor,p.Toward,p.Topic,p.Dimension))
            .Where(g => g.Select(p => p.Point.Chapter).Distinct().Count() >= 2)
            .Select(g => new OutlookArc(g.Key.Actor,g.Key.Toward,g.Key.Topic,g.Key.Dimension,
                g.Select(p => p.Point).OrderBy(p => p.Chapter).ToArray())).ToArray();

    private static string OutlookHash(string sourceHash,OutlookStudy study) =>
        ManuscriptCast.Hash(new { sourceHash,study.Version,study.Considered,study.Incomplete,study.Arcs });

    private static bool ValidOutlook(OutlookStudy study,string hash,IReadOnlyDictionary<string,Timeline> timelines,
        IReadOnlySet<StudioEvidence> citations)
    {
        if (study.Version != 1 || study.Considered is < 1 or > OutlookActors ||
            study.Incomplete < 0 || study.Incomplete > study.Considered ||
            study.Arcs == null || study.Arcs.Count > (study.Considered-study.Incomplete)*OutlookSources/2 ||
            study.Arcs.Any(a => a == null || a.ActorId == null || a.Points is not { Count: >= 2 and <= OutlookSources }) ||
            study.Arcs.DistinctBy(a => (a.ActorId,a.TowardId,a.Dimension,a.Topic)).Count() != study.Arcs.Count ||
            study.Arcs.DistinctBy(a => a.ActorId).Count() > study.Considered-study.Incomplete ||
            study.EvidenceHash != OutlookHash(hash,study)) return false;
        foreach (var group in study.Arcs.GroupBy(a => a.ActorId))
        {
            if (!timelines.TryGetValue(group.Key,out var actor)) return false;
            var direct = OutlookEvidence(actor,actor.Actor.Study,citations).ToDictionary(m => m.Evidence);
            var chapters = new HashSet<int>();
            var words = new HashSet<string>(StringComparer.Ordinal);
            foreach (var arc in group)
            {
                int previous = 0;
                foreach (var point in arc.Points)
                {
                    if (point?.Evidence == null || point.Chapter <= previous || !chapters.Add(point.Chapter) ||
                        chapters.Count > OutlookSources || !words.Add(point.Evidence.Quote) ||
                        !direct.TryGetValue(point.Evidence,out var moment)) return false;
                    var kind = arc.Dimension+(point.Delta == 1 ? "-rises" : "-falls");
                    if (BindShift(arc.ActorId,arc.TowardId,moment,arc.Topic,kind,point.Cue)?.Point != point) return false;
                    previous = point.Chapter;
                }
            }
        }
        return true;
    }
}
