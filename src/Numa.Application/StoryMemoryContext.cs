using Numa.Core;

namespace Numa.Web.Services;

public interface IStoryMemoryRanker
{
    Task<IReadOnlyList<int>> RankAsync(string request, IReadOnlyList<string> candidates, int limit,
        CancellationToken cancellationToken = default);
}

public sealed partial class StoryWriter
{
    private async Task<string[]> RecallAsync(BookEdition book, Scene scene, Reading state, string? request,
        string? listener = null, bool inCurrentEncounter = true, int? beforeRevision = null, int limit = 8)
    {
        var salience = listener == null ? new MemorySalience(state, scene.ViewpointId,
            book.Calendar?.MinutesPerDay ?? 1440, beforeRevision) : null;
        var eligible = CharacterRecall.Candidates(scene, state, listener, beforeRevision)
            .Where(m => m.Revision <= state.Revision &&
                (salience == null || CharacterRecall.IsAccount(m) || salience.Strength(m) > 0));
        var accounts = listener == null ? eligible.Where(m => CharacterRecall.IsAccount(m) && KnowledgeHistory.Current(state,m))
            .TakeLast(128).Reverse().ToArray() : [];
        string Describe(CharacterMemory memory)
        {
            var text = KnowledgeHistory.Describe(state, memory);
            if (KnowledgeHistory.Stale(state, memory)) return text;
            if (!CharacterRecall.IsAccount(memory)) return text;
            return CharacterRecall.AccountConfidence(memory, accounts, state) switch
            {
                KnowledgeConfidence.Disputed => "Accounts disagree. " + text,
                KnowledgeConfidence.Unknown => "",
                _ => text
            };
        }
        bool Disclosed(string text) => text.Length > 0 && PassageSafety.Allows(book, scene, state, text);
        var current = CharacterRecall.Rank(scene, state, request, listener, inCurrentEncounter, beforeRevision, salience)
            .Where(hit => hit.Memory.Revision <= state.Revision).OrderBy(hit => hit.Index)
            .Select(hit => Describe(hit.Memory)).Where(Disclosed).ToArray();
        if (listener == null && beforeRevision == null && inCurrentEncounter &&
            request != null && CharacterRecall.TrySubject(request, out var subject))
        {
            var episodes = EpisodeMemory.Find(book, state, subject)
                .Select(episode => episode.Describe(StoryEnvironment.French(book))).Where(Disclosed);
            current = episodes.Concat(current).Distinct(StringComparer.Ordinal).Take(limit).ToArray();
        }
        if (memoryRanker is null || string.IsNullOrWhiteSpace(request)) return current.Take(limit).ToArray();

        // A shared exchange can only refer back to both participants' speech or
        // signals. A single viewpoint can also recall what the edition says it learned.
        var facts = listener is null && beforeRevision is null
            ? FactVisibility.ForPrompt(book, scene, state).Where(fact => fact.Kind is "knowledge" or "memory" || fact.Relationship is not null)
                .Select(fact => $"Established knowledge: {fact.Label}").TakeLast(48)
            : [];
        var candidates = current.Concat(facts)
            .Concat(eligible.TakeLast(128).Reverse().Select(Describe))
            .Where(Disclosed).Select(text => Clip(text, 500))
            .Distinct(StringComparer.Ordinal).Take(128).ToArray();
        if (candidates.Length <= 1) return candidates;

        var ranks = await memoryRanker.RankAsync(Clip(request, 600), candidates, Math.Min(4, limit));
        if (ranks.Count == 0) return current.Take(limit).ToArray();
        return ranks.Where(index => index >= 0 && index < candidates.Length).Take(4).Select(index => candidates[index])
            .Concat(current.Select(text => Clip(text, 500))).Distinct(StringComparer.Ordinal).Take(limit).ToArray();
    }
}
