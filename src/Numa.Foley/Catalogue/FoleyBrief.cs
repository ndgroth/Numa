namespace Numa.Foley;

public sealed record FoleyLayer(string Name, SoundClip Clip);

public sealed partial class SoundCatalogue
{
    private sealed record LayerRequest(string[] Candidates, IReadOnlyList<SoundSearchTerm> Terms, bool Setting);

    public Task<IReadOnlyList<FoleyLayer>> SuggestAsync(string prompt, bool semantic, CancellationToken token) =>
        SuggestAsync(prompt, semantic, SoundSearch.Vocabulary, token);

    internal async Task<IReadOnlyList<FoleyLayer>> SuggestAsync(string prompt, bool semantic,
        SoundVocabulary vocabulary, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 1000 || prompt.Contains('\0'))
            throw new InvalidOperationException("Describe the sounds in up to 1,000 characters.");
        var clauses = new List<List<SoundSearchTerm>>();
        var terms = SoundSearch.Parse(prompt, vocabulary, clauses);
        var excluded = terms.Where(t => t.Excluded).Select(t => t.Alternatives[0]).ToHashSet(StringComparer.Ordinal);
        var groups = new List<(string Source, SoundClip[] Clips)>();
        // Allow several literal lookups for unfamiliar descriptions while bounding
        // the total number of indexed queries and the optional semantic shortlist.
        var remaining = 12;
        foreach (var request in Requests(clauses, excluded, vocabulary))
        {
            if (groups.Count == 4 || remaining == 0) break;
            foreach (var word in request.Candidates)
            {
                if (remaining == 0) break;
                var literal = request.Terms.First(t => !t.Excluded && t.Alternatives[0] == word).Word;
                if (literal.Length > 100) continue;
                var relevant = request.Terms.Where(t => !t.Excluded && t.Alternatives[0] != word).ToArray();
                var constraints = relevant.Where(t => vocabulary.Constraints.Contains(t.Alternatives[0]))
                    .Select(t => t.Word).Distinct().Take(3).ToArray();
                var narrow = string.Join(' ', constraints.Prepend(literal));
                IReadOnlyList<SoundClip> clips = [];
                if (constraints.Length > 0 && narrow.Length <= 100)
                {
                    remaining--;
                    clips = await store.ListClipsAsync(narrow, true, 0, 24, token);
                }
                if (clips.Count == 0 && remaining > 0)
                {
                    remaining--;
                    clips = await store.ListClipsAsync(literal, true, 0, 24, token);
                }
                var ranked = clips.Where(c => c.Approved && (!request.Setting || c.Loop == true))
                    .Select(clip => (Clip: clip, Score: MatchScore(word, relevant, excluded, clip, vocabulary)))
                    .Where(item => item.Score >= 0).OrderByDescending(item => item.Score).Take(4).ToArray();
                if (ranked.Length == 0) continue;
                groups.Add((word, ranked.Where(item => item.Score >= ranked[0].Score - 2)
                    .Select(item => item.Clip).ToArray()));
                break;
            }
        }

        var pool = groups.SelectMany(g => g.Clips).DistinctBy(c => c.Id).ToArray();
        var order = semantic ? await RankAsync(prompt, pool, token) : pool;
        var result = new List<FoleyLayer>();
        var used = new HashSet<string>();
        foreach (var (source, clips) in groups)
        {
            var choice = (semantic ? order : clips).FirstOrDefault(c => !used.Contains(c.Id) && clips.Contains(c));
            if (choice is null) continue;
            used.Add(choice.Id);
            result.Add(new(vocabulary.Sources.GetValueOrDefault(source, source), choice));
        }
        return result;
    }

    private static IEnumerable<LayerRequest> Requests(List<List<SoundSearchTerm>> clauses,
        IReadOnlySet<string> excluded, SoundVocabulary vocabulary)
    {
        var requests = new List<LayerRequest>();
        foreach (var clause in clauses)
        {
            var roots = clause.Where(t => !t.Excluded).Select(t => t.Alternatives[0]).Distinct()
                .Where(s => !excluded.Contains(s)).ToArray();
            var known = roots.Where(vocabulary.Sources.ContainsKey).ToArray();
            // The same material or pace can qualify two independent performances.
            // Suppress redundant source names only within their own clause.
            if (known.All(vocabulary.Settings.Contains))
            {
                var novel = roots.Where(s => !vocabulary.Sources.ContainsKey(s) &&
                    !vocabulary.Constraints.Contains(s) && !vocabulary.Modifiers.Contains(s))
                    .Take(4).ToArray();
                if (novel.Length > 0) requests.Add(new(novel, clause, false));
            }
            foreach (var source in known)
            {
                if (known.Any(other => vocabulary.Supersedes.TryGetValue(other, out var suppressed) &&
                    suppressed.Contains(source))) continue;
                requests.Add(new([source], clause, vocabulary.Settings.Contains(source)));
            }
        }
        return requests.OrderBy(request => request.Setting);
    }

    private static int MatchScore(string source, IReadOnlyList<SoundSearchTerm> terms,
        IReadOnlySet<string> excluded, SoundClip clip, SoundVocabulary vocabulary)
    {
        var audible = SoundSearch.Parse(clip.Keywords + ". " + clip.Prompt, vocabulary, null)
            .Where(t => !t.Excluded).ToArray();
        var words = audible.Select(t => t.Word).ToHashSet(StringComparer.Ordinal);
        var roots = audible.Select(t => t.Alternatives[0]).ToHashSet(StringComparer.Ordinal);
        if (!roots.Contains(source) || roots.Overlaps(excluded)) return -1;
        var labels = SoundSearch.Parse(clip.Keywords, vocabulary, null).Where(t => !t.Excluded).ToArray();
        var score = labels.Any(t => t.Alternatives[0] == source) ? 12 : 0;
        if (clip.Loop == true && vocabulary.PreferredLoops.Contains(source)) score += 3;
        foreach (var term in terms)
        {
            if (!roots.Contains(term.Alternatives[0])) continue;
            score += words.Contains(term.Word) ? 4 : 1;
            if (labels.Any(t => t.Word == term.Word)) score += 3;
        }
        return score;
    }
}
