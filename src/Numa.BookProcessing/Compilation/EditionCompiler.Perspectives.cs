using Numa.Core;

namespace Numa.BookStudio;

public static partial class EditionCompiler
{
    private sealed record PerspectiveSource(int Chapter,StudioEvidence Evidence,StudioEvidence? Earlier,
        PerspectiveEvidence Entry,bool Supplement=false);
    private sealed record PerspectiveCandidate(int Scene,int Offset,PerspectiveSource Finding,PerspectiveEvidence Entry)
    {
        internal bool Conflicts(PerspectiveCandidate other) =>
            !ReferenceEquals(this,other) && Offset < other.Offset + other.Entry.Quote.Length &&
            other.Offset < Offset + Entry.Quote.Length && Entry.TowardId == other.Entry.TowardId &&
            Entry.ParticipantId == other.Entry.ParticipantId &&
            PerspectiveEvidence.Lane(Entry.Kind) == PerspectiveEvidence.Lane(other.Entry.Kind) &&
            StoryEngine.MatchText(Entry.Topic) == StoryEngine.MatchText(other.Entry.Topic);
    }

    // Keep the intended impression, answers, gains and reviewer reasoning
    // private. The speaker cannot consult the listener's part of the study.
    private static IEnumerable<(string Actor,PerspectiveSource Source)> SocialSources(
        LiteraryReading reading,IReadOnlyDictionary<string,CastProfile> cast)
    {
        foreach (var episode in reading.Influence?.Episodes ?? [])
        {
            if (!cast.TryGetValue(episode.ActorId,out var owner) || !CharacterStudies.UsableFindings(owner.Study)
                .Any(f => f.Evidence == episode.Attempt.Evidence && f.Toward == episode.RecipientId &&
                    f.Perspective?.Topic == episode.Topic && f.Perspective.Kind is "pretends" or "withholds")) continue;
            foreach (var step in episode.Steps)
            {
                if (step.Witness != null) continue;
                var kind = (step.Kind,step.Value) switch
                {
                    ("awareness","suspects") => "suspects-exposure",
                    ("awareness","knows") => "knows-exposure",
                    ("trust","rose") => "trust-rises",
                    ("trust","fell") => "trust-falls",
                    ("adaptation","admits") => "tells",
                    _ => null
                };
                var citation = step.Citation;
                if (kind == null || !PerspectiveEvidence.Valid(kind,episode.Topic,citation.Evidence.Quote)) continue;
                bool speaker = step.ActorId == episode.ActorId;
                if (step.Kind == "trust" ? step.ActorId != episode.RecipientId : !speaker) continue;
                if (PerspectiveEvidence.Exposure(kind) && citation.Chapter <= episode.Attempt.Chapter) continue;
                yield return (step.ActorId,new(citation.Chapter,citation.Evidence,
                    PerspectiveEvidence.Exposure(kind) ? episode.Attempt.Evidence : null,
                    new(episode.Topic,kind,citation.Evidence.Quote,speaker ? episode.RecipientId : episode.ActorId),true));
            }
        }
    }

    private static IEnumerable<(string Actor,PerspectiveSource Source)> OutlookSources(LiteraryReading reading)
    {
        foreach (var arc in reading.Outlook?.Arcs ?? [])
        foreach (var point in arc.Points)
        {
            var kind = arc.Dimension+(point.Delta == 1 ? "-rises" : "-falls");
            yield return (arc.ActorId,new(point.Chapter,point.Evidence,null,
                new(arc.Topic,kind,point.Evidence.Quote,arc.TowardId),true));
        }
    }

    // A common quotation can bind an authored practice or disposition.
    // A repeated word, key or similar choice label alone establishes nothing.
    private static PerspectiveEvidence? WithExperience(AdaptedScene scene,PerspectiveSource source)
    {
        var entry = source.Entry;
        if (scene.World is not { } world || entry.TowardId != null || !PerspectiveEvidence.Outlook(entry.Kind))
            return entry.ParticipantId == null ? entry : null;
        string kind = PerspectiveEvidence.Lane(entry.Kind);
        var owner = entry.ParticipantId ?? scene.Viewpoint;
        var keys = (world.Development ?? []).Where(t => kind == "confidence" && t.Rule.Kind == kind &&
                t.Basis == "source" && t.Evidence == source.Evidence &&
                (t.Rule.ActorId ?? scene.Viewpoint) == owner && t.Rule.Experiences.Count != 0)
            .Select(t => t.Rule.Key).Concat(world.Reality is { Basis:"source" } reality && reality.Evidence == source.Evidence
                ? reality.Rule.Dispositions.Where(d => d.Kind == kind && d.ActorId == owner &&
                    d.Experiences.Count != 0).Select(d => d.Key) : []).Take(2).ToArray();
        return keys.Length switch
        {
            0 => entry.ParticipantId == null ? entry : null,
            1 => entry with { ExperienceKey=keys[0] },
            _ => null
        };
    }

    // Locate approved quotations before optional rewrites, then bind again at
    // publication after CharacterStudies.Problems has rechecked the source.
    internal static IReadOnlyDictionary<string,List<PerspectiveEvidence>> PerspectiveBindings(StudioDraft draft,
        IReadOnlyList<string> playable,IReadOnlyDictionary<string,CastProfile> cast) =>
        PerspectiveBindings(draft,playable,cast,out _);

    private static IReadOnlyDictionary<string,List<PerspectiveEvidence>> PerspectiveBindings(StudioDraft draft,
        IReadOnlyList<string> playable,IReadOnlyDictionary<string,CastProfile> cast,out bool usesInfluence)
    {
        usesInfluence = false;
        var result = new Dictionary<string,List<PerspectiveEvidence>>(StringComparer.Ordinal);
        if (draft.Literary is not { } reading) return result;
        var outlook = OutlookSources(reading).ToArray();
        var social = SocialSources(reading,cast).Concat(outlook)
            .ToLookup(r => r.Actor,r => r.Source,StringComparer.Ordinal);
        var companions = outlook.Where(p => p.Source.Entry.TowardId == null &&
                PerspectiveEvidence.Lane(p.Source.Entry.Kind) is "confidence" or "fear" or "boundary")
            .ToLookup(p => p.Actor,p => p.Source with { Entry=p.Source.Entry with { ParticipantId=p.Actor } },
                StringComparer.Ordinal);
        var linkedRoutes = companions.Count == 0 ? new HashSet<string>() : draft.Scenes
            .Where(s => (s.World?.Development != null || s.World?.Reality != null) && s.Present.Any(companions.Contains))
            .Select(s => s.Viewpoint).ToHashSet(StringComparer.Ordinal);
        bool Reviewed(string actor) => actor != FullBookCompiler.BaselineId &&
            (cast[actor].Study is { Version: >= CharacterStudies.PerspectiveVersion and <= CharacterStudies.CausalVersion } ||
                social.Contains(actor) || linkedRoutes.Contains(actor)) &&
            (draft.IncludesCompleteSource || playable.Contains(actor));
        if (!cast.Keys.Any(Reviewed)) return result;
        var observed = UnambiguousSources(reading).Select(o => o.Evidence).ToHashSet();
        foreach (var route in draft.Scenes.Where(s => Reviewed(s.Viewpoint)).GroupBy(s => s.Viewpoint))
        {
            var episodes = route.OrderBy(s => s.Order).Index().ToLookup(pair => pair.Item.Chapter);
            var study = cast[route.Key].Study;
            var guests = route.Where(s => s.World?.Development != null || s.World?.Reality != null)
                .SelectMany(s => s.Present).Where(id => id != route.Key).Distinct().SelectMany(id => companions[id]);
            var findings = CharacterStudies.UsableFindings(study)
                .Where(f => f.ActorObserved && f.Basis == "source" && f.Perspective != null)
                .Select(f => new PerspectiveSource(f.Chapter,f.Evidence,f.Earlier,
                    new(f.Perspective!.Topic,f.Perspective.Kind,f.Evidence.Quote,f.Toward)))
                .Concat(social[route.Key]).Concat(guests).DistinctBy(f => (f.Evidence,f.Entry)).ToArray();
            var candidates = new List<PerspectiveCandidate>();
            foreach (var finding in findings)
            {
                if (!observed.Contains(finding.Evidence) && !(PerspectiveEvidence.Outlook(finding.Entry.Kind) &&
                    cast[finding.Entry.ParticipantId ?? route.Key].CastObservations.Contains(finding.Evidence))) continue;
                var quote = finding.Evidence.Quote;
                var matches = episodes[finding.Chapter].Where(pair =>
                    Cites(pair.Item,finding.Evidence) && LiteraryCue.Anchored(pair.Item.Passage,quote)).Take(2).ToArray();
                if (matches.Length != 1) continue;
                var (index,episode) = matches[0];
                if ((finding.Entry.TowardId ?? finding.Entry.ParticipantId) is { } peer &&
                    (peer == route.Key || !episode.Present.Contains(peer) ||
                    !cast.TryGetValue(peer,out var person) || string.IsNullOrWhiteSpace(person.Name) ||
                    finding.Entry.ParticipantId != null && (!quote.Contains(person.Name,StringComparison.Ordinal) ||
                        !BookProjectImporter.ContainsPhrase(quote,person.Name)) ||
                    episode.World?.Reality?.Rule.Identities.Any(i => i.ObserverId == route.Key &&
                        i.SubjectId == peer && i.Mode != "recognized") == true)) continue;
                if (WithExperience(episode,finding) is { } entry)
                    candidates.Add(new(index,episode.Passage.IndexOf(quote,StringComparison.Ordinal),finding,entry));
            }

            var anchors = new Dictionary<StudioEvidence,(string Id,int Index,PerspectiveEvidence Entry)>();
            foreach (var group in candidates.GroupBy(c => c.Scene).OrderBy(g => g.Key))
            {
                var id = RouteSceneId(route.Key,group.Key);
                var rows = new List<PerspectiveEvidence>();
                // Supplementary observations cannot displace an approved
                // character reading of the same words or use up its space.
                foreach (var item in group.Where(c => !group.Any(other =>
                    (c.Finding.Supplement || !other.Finding.Supplement) && c.Conflicts(other)))
                    .OrderBy(c => c.Finding.Supplement).ThenBy(c => c.Offset).Take(PerspectiveEvidence.Limit)
                    .OrderBy(c => PerspectiveEvidence.Outlook(c.Entry.Kind))
                    .ThenBy(c => c.Entry.ExperienceKey != null).ThenBy(c => c.Offset))
                {
                    var entry = item.Entry;
                    if (item.Finding.Earlier is { } prior && anchors.TryGetValue(prior,out var origin))
                    {
                        if (PerspectiveEvidence.Exposure(entry.Kind) &&
                            (origin.Entry.Kind is not ("pretends" or "withholds") ||
                             origin.Entry.TowardId != entry.TowardId || origin.Entry.Topic != entry.Topic)) continue;
                        entry = entry with { EarlierSceneId=origin.Id, EarlierIndex=origin.Index };
                    }
                    else if (PerspectiveEvidence.Exposure(entry.Kind)) continue;
                    // The study links to a moment, not a row number. Never
                    // choose between two approved readings of the same words.
                    var evidence = item.Finding.Evidence;
                    if (!item.Finding.Supplement &&
                        study?.Findings.Count(f => f.Evidence == evidence && f.Perspective != null) == 1)
                        anchors.Add(evidence,(id,rows.Count,entry));
                    // A listener can challenge a cover in play even when
                    // the source leaves their reaction unresolved.
                    usesInfluence |= PerspectiveEvidence.Social(entry.Kind) ||
                        entry.Kind is "pretends" or "withholds" && reading.Influence?.Episodes.Any(e =>
                            e.ActorId == route.Key && e.RecipientId == entry.TowardId && e.Topic == entry.Topic &&
                            e.Attempt.Evidence == evidence) == true;
                    rows.Add(entry);
                }
                if (rows.Count > 0) result.Add(id,rows);
            }
        }
        return result;
    }
}
