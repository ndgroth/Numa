namespace Numa.BookStudio;

internal static partial class CharacterStudies
{
    private const int DebateActors = 4;
    private const int DebateFindings = 6;
    private const int DebatePassages = 20;
    private sealed record Inquiry(Timeline Timeline,CharacterStudy Study,int[] Targets);
    private sealed record Passage(int Source,int Chapter,string Quote);

    private static int[] Targets(CharacterStudy study,Timeline timeline,IReadOnlySet<StudioEvidence> citations)
    {
        if (timeline.Direct.Where(o => citations.Contains(o.Evidence))
            .DistinctBy(o => o.Chapter).Take(2).Count() < 2) return [];
        return study.Findings.Index().Where(p => p.Item is { ActorObserved:true, Basis:not "hypothesis" } f &&
                (f.Perspective != null || f.Aim != null || f.Basis == "inference") &&
                citations.Contains(f.Evidence) &&
                timeline.Direct.Any(o => o.Evidence == f.Evidence))
            .OrderByDescending(p => Priority(p.Item))
            .Take(DebateFindings).Select(p => p.Index).Order().ToArray();
    }

    private static int Priority(CharacterFinding finding) =>
        (finding.Aim != null ? 3 : 0) + (finding.Earlier != null ? 2 : 0) +
        (finding.Perspective?.Kind switch
        {
            "knows" or "estimates" or "pretends" or "withholds" => 5,
            "believes" or "suspects" or "tells" or "heard" => 4,
            _ => finding.Basis == "inference" ? 3 : 2
        });

    // Search all of this character's directly witnessed source observations,
    // including material outside the initial 24-moment study. Shared words
    // nominate passages for review and cannot themselves overturn a finding.
    private static Passage[] OpposingPassages(Inquiry inquiry,IReadOnlySet<StudioEvidence> citations,
        CancellationToken token)
    {
        var history = inquiry.Timeline.Direct.Where(o => citations.Contains(o.Evidence)).ToArray();
        var selected = new HashSet<StudioEvidence>();
        var subjects = inquiry.Targets.Select(i => inquiry.Study.Findings[i]).ToArray();
        foreach (var finding in subjects) selected.Add(finding.Evidence);
        var names = Terms(inquiry.Timeline.Actor.Name);
        var terms = history.Select(o => Terms(o.Evidence.Quote)).ToArray();
        var frequency = terms.SelectMany(s => s).CountBy(s => s).ToDictionary();
        foreach (var finding in subjects)
        {
            token.ThrowIfCancellationRequested();
            var words = Terms(finding.Evidence.Quote);
            words.ExceptWith(names);
            string? topic = finding.Perspective?.Topic;
            var related = history.Index().Where(p => p.Item.Chapter != finding.Chapter)
                .Select(p => (Observation:p.Item,
                    Score:(p.Item.Evidence == finding.Earlier ? 4 : 0) +
                        (topic != null && p.Item.Evidence.Quote.Contains(topic,StringComparison.OrdinalIgnoreCase) ? 2 : 0) +
                        terms[p.Index].Where(words.Contains).Sum(w => 1d/frequency[w])))
                .OrderByDescending(p => p.Score).ThenByDescending(p => p.Observation.Importance)
                .ThenByDescending(p => Math.Abs((long)p.Observation.Chapter-finding.Chapter)).Take(2);
            foreach (var pair in related) selected.Add(pair.Observation.Evidence);
        }
        // Keep the opening and closing observations available even for a
        // change of vocabulary, then distribute spare room across the arc.
        selected.Add(history[0].Evidence);
        selected.Add(history[^1].Evidence);
        foreach (var observation in StudioSource.Sample(history,DebatePassages).Concat(history))
        {
            if (selected.Count >= DebatePassages) break;
            selected.Add(observation.Evidence);
        }
        return history.Where(o => selected.Contains(o.Evidence)).Select((o,i) =>
            new Passage(i+1,o.Chapter,o.Evidence.Quote)).ToArray();

        static HashSet<string> Terms(string value) => StudioSource.Key(value)
            .Split(' ',StringSplitOptions.RemoveEmptyEntries).Where(word => word.Length is >=3 and <=72)
            .Take(40).ToHashSet(StringComparer.Ordinal);
    }
}
