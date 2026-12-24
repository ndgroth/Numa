using Numa.Core;

namespace Numa.BookStudio;

public static partial class EditionCompiler
{
    private sealed record PerspectiveCandidate(int Scene,int Offset,CharacterFinding Finding,PerspectiveEvidence Entry)
    {
        internal bool Conflicts(PerspectiveCandidate other) =>
            !ReferenceEquals(this,other) && Offset < other.Offset + other.Entry.Quote.Length &&
            other.Offset < Offset + Entry.Quote.Length && Entry.TowardId == other.Entry.TowardId &&
            PerspectiveEvidence.Lane(Entry.Kind) == PerspectiveEvidence.Lane(other.Entry.Kind) &&
            StoryEngine.MatchText(Entry.Topic) == StoryEngine.MatchText(other.Entry.Topic);
    }

    // Locate approved quotations before optional rewrites, then bind again at
    // publication after CharacterStudies.Problems has rechecked the source.
    internal static IReadOnlyDictionary<string,List<PerspectiveEvidence>> PerspectiveBindings(StudioDraft draft,
        IReadOnlyList<string> playable,IReadOnlyDictionary<string,CastProfile> cast)
    {
        var result = new Dictionary<string,List<PerspectiveEvidence>>(StringComparer.Ordinal);
        bool Reviewed(string actor) => actor != FullBookCompiler.BaselineId &&
            cast[actor].Study is { Version: CharacterStudies.PerspectiveVersion } &&
            (draft.IncludesCompleteSource || playable.Contains(actor));
        if (draft.Literary is not { } reading || !cast.Keys.Any(Reviewed)) return result;
        var observed = UnambiguousSources(reading).Select(o => o.Evidence).ToHashSet();
        foreach (var route in draft.Scenes.Where(s => Reviewed(s.Viewpoint)).GroupBy(s => s.Viewpoint))
        {
            var episodes = route.OrderBy(s => s.Order).Index().ToLookup(pair => pair.Item.Chapter);
            var findings = cast[route.Key].Study!.Findings;
            var candidates = new List<PerspectiveCandidate>();
            foreach (var finding in findings)
            {
                if (finding.Perspective is not { } perspective || !finding.ActorObserved ||
                    finding.Basis != "source" || !observed.Contains(finding.Evidence)) continue;
                var quote = finding.Evidence.Quote;
                var matches = episodes[finding.Chapter].Where(pair =>
                    Cites(pair.Item,finding.Evidence) && LiteraryCue.Anchored(pair.Item.Passage,quote)).Take(2).ToArray();
                if (matches.Length != 1) continue;
                var (index,episode) = matches[0];
                if (finding.Toward is { } peer && (peer == route.Key || !episode.Present.Contains(peer) ||
                    !cast.TryGetValue(peer,out var person) || string.IsNullOrWhiteSpace(person.Name) ||
                    episode.World?.Reality?.Rule.Identities.Any(i => i.ObserverId == route.Key &&
                        i.SubjectId == peer && i.Mode != "recognized") == true)) continue;
                candidates.Add(new(index,episode.Passage.IndexOf(quote,StringComparison.Ordinal),finding,
                    new(perspective.Topic,perspective.Kind,quote,finding.Toward)));
            }

            var anchors = new Dictionary<StudioEvidence,(string Id,int Index)>();
            foreach (var group in candidates.GroupBy(c => c.Scene).OrderBy(g => g.Key))
            {
                var id = RouteSceneId(route.Key,group.Key);
                var rows = new List<PerspectiveEvidence>();
                foreach (var item in group.Where(c => !group.Any(c.Conflicts))
                    .OrderBy(c => c.Offset).Take(PerspectiveEvidence.Limit))
                {
                    var entry = item.Entry;
                    if (item.Finding.Earlier is { } prior && anchors.TryGetValue(prior,out var origin))
                        entry = entry with { EarlierSceneId=origin.Id, EarlierIndex=origin.Index };
                    // The study links to a moment, not a row number. Never
                    // choose between two approved readings of the same words.
                    var evidence = item.Finding.Evidence;
                    if (findings.Count(f => f.Evidence == evidence && f.Perspective != null) == 1)
                        anchors.Add(evidence,(id,rows.Count));
                    rows.Add(entry);
                }
                if (rows.Count > 0) result.Add(id,rows);
            }
        }
        return result;
    }
}
