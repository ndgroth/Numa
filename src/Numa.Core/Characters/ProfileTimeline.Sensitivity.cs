namespace Numa.Core;

// A private estimate specific to this person, counterpart and kind of event.
// The model describes the force of a verified experience, never its cause.
public sealed record ProfileSensitivity(string ActorId, string? TargetId, string Trigger, int Revision,
    int Intensity, int Examples, int? RecoveryMinutes, string Reason);

public static partial class ProfileTimeline
{
    public static IReadOnlyList<ProfileSensitivity> Sensitivities(BookEdition book, Reading state, string actor,
        string? target = null)
    {
        if (!CanRecall(book, state, actor, target, out var here)) return [];
        return Experiences(book, state, here).Sensitivity.Where(s => s.ActorId == actor &&
                (target == null || target == s.TargetId) && RecallAllowed(here, state, actor, s.TargetId))
            .OrderByDescending(s => s.Revision).DistinctBy(s => (s.TargetId, s.Trigger)).Take(12).ToArray();
    }

    private sealed partial class PairHistory
    {
        internal void Weigh(Func<ProfileEpisode, int> intensity)
        {
            episodes.Sort((a, b) => a.Revision.CompareTo(b.Revision));
            for (int i = 0; i < episodes.Count; i++)
                episodes[i] = episodes[i] with { Strength = intensity(episodes[i]) };
        }
    }

    private sealed partial class Evolution
    {
        internal readonly List<ProfileSensitivity> Sensitivity = [];
        private readonly Dictionary<(Track, int), int?> earlierScores = [];
        private readonly IReadOnlyList<ProfileInfluence>? preferences;

        // A later editorial anchor, an unseen alternate, or a score edited
        // after the fact must never rewrite an earlier response.
        private int? PriorRating(Moment at, string actor, string? target, string trait)
        {
            var key = Current(actor, target, trait);
            if (preferences?.Contains(new(actor, target, true)) == true ||
                key.Owners != owners.At(actor, target, at.Scene.Chapter)) return null;
            var address = (actor, target, trait);
            if (!baseline.Contains(address) && !authors.Contains(address) && !Edits.ContainsKey(key)) return null;
            if (earlierScores.TryGetValue((key, at.Turn.Revision), out int? known)) return known;
            bool Before(ProfilePoint p) => Position(p) <= at.Time &&
                owners.At(actor, target, p.Chapter) == key.Owners &&
                (p.SceneId == null || FirstObserved.GetValueOrDefault(p.SceneId, int.MaxValue) < at.Turn.Revision) &&
                (p.EditRevision == null || p.EditRevision < at.Turn.Revision);
            var original = baseline[address].Where(Before).Where(p => p.ThroughChapter != null ||
                !p.Step || p.Chapter == at.Scene.Chapter || Chapters.Contains(p.Chapter))
                .GroupBy(Position).Select(g => g.Last()).OrderBy(Position).ToArray();
            var shared = AuthorBaseline(original, authors[address].Where(Before).ToArray());
            if (Edits.TryGetValue(key, out var changes))
            {
                var applicable = changes.Where(Before).ToArray();
                if (applicable.Length > 0) shared = shared is ChapterOverlay local ?
                    local.WithPrivate(applicable) : ApplyEdits(shared.ToDictionary(Position), applicable);
            }
            return earlierScores[(key, at.Turn.Revision)] = Evaluate(shared, at.Scene.Chapter, (int)(at.Time % MinutesPerChapter));
        }

        private int EmotionalWeight(Moment at, string actor, string trait)
        {
            var resource = PriorRating(at, actor, null, "resilience");
            var tendency = PriorRating(at, actor, null, trait == "anger" ? "quickTemper" : "anxiety");
            int resilience = (resource ?? 50) - 50;
            int rise = trait is "anger" or "fear" or "anxiety" ? Math.Max(0, (tendency ?? 50) - 50) : 0;
            return Math.Clamp((rise - resilience) / 12, -4, 5);
        }

        private void LearnSensitivity(Reading state, Dictionary<int, Moment> actual)
        {
            foreach (var ((actor, other), pair) in Encounters)
            {
                if (!UsesBaseline(state, actor, other)) continue;
                var earlier = new Dictionary<string, Queue<ProfileEpisode>>(StringComparer.Ordinal);
                pair.Weigh(episode =>
                {
                    if (!actual.TryGetValue(episode.Revision, out var at) || !SameScope(at)) return episode.Strength;
                    var (trigger, trait, directed) = episode.Kind switch
                    {
                        "rebuff" => ("Rejection", "pride", false),
                        "pressure" => ("Pressure", "authority", true),
                        "breach" when pair.BrokenAgreements.Contains(episode.Revision) => ("Broken commitment", "trust", true),
                        "breach" when pair.Signals.GetValueOrDefault(episode.Revision).Kind == IncidentKind.Betrayal =>
                            ("Betrayal", "trust", true),
                        "breach" => ("Personal slight", "pride", false),
                        "concern" => ("Uncertainty", "skepticism", false),
                        "support" or "repair" => ("Support", "emotionalInvestment", true),
                        "gratitude" => ("Recognition", "vanity", false),
                        _ => ("", "", false)
                    };
                    if (trigger.Length == 0) return episode.Strength;
                    if (!earlier.TryGetValue(trigger, out var seen)) earlier[trigger] = seen = new();
                    int? level = PriorRating(at, actor, directed ? other : null, trait);
                    int weight = ((level ?? 50) - 50) / 5;
                    if (episode.Witnesses.Count > 1 && trigger is "Rejection" or "Personal slight" or "Recognition")
                        weight += Math.Max(0, (PriorRating(at, actor, null, "vanity") ?? 50) - 50) / 6;
                    int pattern = seen.Sum(e => e.ResolvedAt < episode.Revision ? -2 : 2);
                    var score = Math.Clamp(episode.Strength + weight + Math.Clamp(pattern, -6, 6), 5, 95);
                    seen.Enqueue(episode);
                    if (seen.Count > 8) seen.Dequeue();
                    if (level != null || seen.Count > 1 || weight != 0)
                    {
                        string basis = level != null ? $"{ProfileCharacteristic.Find(trait)?.Label} at the time · {level}%." :
                            "Earlier verified encounters with this person.";
                        Sensitivity.Add(new(actor, other, trigger, episode.Revision, score, seen.Count, null, basis));
                    }
                    return score;
                });
            }
        }
    }
}
