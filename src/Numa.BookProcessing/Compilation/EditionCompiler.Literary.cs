using Numa.Core;

namespace Numa.BookStudio;

public static partial class EditionCompiler
{
    private sealed class LiteraryBinding
    {
        internal List<LiteraryCue> Cues { get; } = [];
        internal List<LiteraryLink> Links { get; } = [];

        internal int Position(LiteraryCue cue)
        {
            int index = Cues.FindIndex(c => c.Quote == cue.Quote);
            return index < 0 ? Cues.Count : index;
        }
    }

    private sealed record Citation(string SceneId,int Order,LiteraryCue Cue);

    // A role excerpt can quote one sentence while citing multiple source
    // paragraphs. Never guess which occurrence or observer the scene meant.
    internal static IEnumerable<LiteraryObservation> UnambiguousSources(LiteraryReading reading) =>
        reading.Observations.Where(o => o.Basis == "source")
            .GroupBy(o => (o.Chapter,o.Evidence.Quote))
            .Where(g => !g.DistinctBy(o => (o.Evidence.ParagraphId,o.Kind,o.Observer)).Skip(1).Any())
            .Select(g => g.MaxBy(o => o.Importance)!);

    private static bool Cites(AdaptedScene episode,StudioEvidence evidence) =>
        episode.Evidence.Any(e => e.ParagraphId == evidence.ParagraphId &&
            e.Quote.Contains(evidence.Quote,StringComparison.Ordinal));

    // EditionCoherence has already checked source hash, chapter, paragraph,
    // order and quote. Bind the actual text this particular role can read.
    private static Dictionary<string,LiteraryBinding> LiteraryBindings(StudioDraft draft,IReadOnlyList<string> playable)
    {
        var result = new Dictionary<string,LiteraryBinding>(StringComparer.Ordinal);
        if (draft.Literary is not { Observations.Count: > 0 } reading) return result;
        LiteraryBinding ForScene(string id)
        {
            if (!result.TryGetValue(id,out var binding)) result.Add(id,binding = new());
            return binding;
        }

        var retained = RetainedDevelopments(draft,reading).ToArray();
        var endpoints = retained.SelectMany(pair => new[] { pair.Review.Earlier,pair.Review.Later }).ToHashSet();
        var observations = UnambiguousSources(reading)
            .Where(o => o.Importance >= 2 || endpoints.Contains(o.Evidence))
            .OrderByDescending(o => endpoints.Contains(o.Evidence)).ThenByDescending(o => o.Importance)
            .ToLookup(o => o.Chapter);
        var names = draft.Cast.Where(p => p.Id != FullBookCompiler.BaselineId)
            .SelectMany(p => p.Aliases.Append(p.Name).Select(name => (Key:StudioSource.Key(name),p.Id)))
            .Distinct().GroupBy(pair => pair.Key).Where(g => g.Key.Length > 0 && g.Count() == 1)
            .ToDictionary(g => g.Key,g => g.Single().Id,StringComparer.Ordinal);
        bool ForRole(string? name,string role) => name == null || names.GetValueOrDefault(StudioSource.Key(name)) == role;

        int links = 0;
        var routes = draft.Scenes.Where(s => draft.IncludesCompleteSource || playable.Contains(s.Viewpoint))
            .GroupBy(s => s.Viewpoint).OrderByDescending(g => g.Key == FullBookCompiler.BaselineId);
        foreach (var route in routes)
        {
            var narrator = draft.IncludesCompleteSource && route.Key == FullBookCompiler.BaselineId;
            var anchors = new Dictionary<StudioEvidence,Citation?>();
            var important = new List<Citation>();
            foreach (var (index,episode) in route.OrderBy(s => s.Order).Index())
            {
                if (episode.Chapter < 1) continue;
                var id = RouteSceneId(route.Key,index);
                int localCount = 0;
                foreach (var observation in observations[episode.Chapter])
                {
                    var evidence = observation.Evidence;
                    bool endpoint = endpoints.Contains(evidence);
                    if (!endpoint && localCount >= LiteraryCue.SceneLimit) break;
                    if (!narrator && (!ForRole(observation.Observer,route.Key) || !Cites(episode,evidence))) continue;
                    if (!LiteraryCue.Anchored(episode.Passage,evidence.Quote)) continue;
                    var citation = new Citation(id,index,new(evidence.Quote,observation.Kind,observation.Importance));
                    if (endpoint && !anchors.TryAdd(evidence,citation)) anchors[evidence] = null;
                    if (observation.Importance >= 2 && localCount++ < LiteraryCue.SceneLimit) important.Add(citation);
                }
            }

            // Allocate both ends together. A local detail with importance 1
            // qualifies only while its reviewed partner is on this same route.
            foreach (var (review,participant) in retained)
            {
                if (links == LiteraryLink.BookLimit) break;
                if (!narrator && !ForRole(participant,route.Key) ||
                    anchors.GetValueOrDefault(review.Earlier) is not { } earlier ||
                    anchors.GetValueOrDefault(review.Later) is not { } later || earlier.Order >= later.Order) continue;
                var previous = ForScene(earlier.SceneId);
                var current = ForScene(later.SceneId);
                int from = previous.Position(earlier.Cue), to = current.Position(later.Cue);
                if (from >= LiteraryCue.SceneLimit || to >= LiteraryCue.SceneLimit ||
                    current.Links.Count >= LiteraryLink.SceneLimit) continue;
                if (from == previous.Cues.Count) previous.Cues.Add(earlier.Cue);
                if (to == current.Cues.Count) current.Cues.Add(later.Cue);
                current.Links.Add(new(earlier.SceneId,from,to,review.Relation) { Behavior=review.Behavior });
                links++;
            }
            foreach (var item in important)
            {
                var memory = ForScene(item.SceneId);
                if (memory.Cues.Count < LiteraryCue.SceneLimit && memory.Position(item.Cue) == memory.Cues.Count)
                    memory.Cues.Add(item.Cue);
            }
        }
        return result;
    }

    private static IEnumerable<(DevelopmentReview Review,string? Participant)> RetainedDevelopments(
        StudioDraft draft,LiteraryReading reading)
    {
        // The editor can withdraw a thread or alter its endpoints after review.
        // An identifier by itself never transfers the original approval.
        var threads = draft.Threads.ToDictionary(t => t.Id,StringComparer.Ordinal);
        var withheld = reading.Reviews.Where(r => r.Decision == "withhold")
            .Select(r => (r.Earlier,r.Later)).ToHashSet();
        var notes = reading.Observations.ToLookup(o => o.Evidence,o => o.Summary);
        foreach (var review in reading.Reviews)
        {
            if (review.Decision is not ("accept" or "arc") || review.ThreadId == null ||
                !threads.TryGetValue(review.ThreadId,out var thread) || withheld.Contains((review.Earlier,review.Later))) continue;
            var bounds = StudioStoryThreads.ConnectionBounds(thread);
            if (review.Decision == "accept" && bounds == null || review.Decision == "arc" && thread.Connection != null)
                continue;
            var first = thread.Beats[bounds?.From ?? 0];
            var last = thread.Beats[bounds?.To ?? (thread.Beats.Count-1)];
            if (first.Chapter >= last.Chapter || first.Evidence != review.Earlier || last.Evidence != review.Later) continue;
            // Revalidate after an editor changes either endpoint or its notes.
            yield return (review.CheckBehavior(notes[review.Earlier].Concat(notes[review.Later])),thread.Connection?.Participant);
        }
    }
}
