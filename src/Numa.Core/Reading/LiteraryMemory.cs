namespace Numa.Core;

// A citation makes two witnessed passages available for comparison. It is
// never a fact, a character belief or a prerequisite for a story action.
internal sealed record LiteraryPair(int Chapter, string Earlier, string Current, string Relation, int Importance,
    BehaviorReading? Behavior = null);
internal sealed record LiteraryCandidate(int Chapter, MemoryCandidate Memory, bool Commitment);

internal static partial class LiteraryMemory
{
    internal const int MaximumPairs = 3;
    private const int HistoryLimit = 4096;

    // The full journal retains the departure receipt even when the studio
    // has compacted its prose. Older saves have no proof and do not qualify.
    private static IEnumerable<(Scene Scene,int Revision)> Observed(BookEdition book,Reading state,Scene here)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = state.Turns.Count-1; i >= Math.Max(0,state.Turns.Count-HistoryLimit); i--)
        {
            var turn = state.Turns[i];
            if (!turn.ObservedPassage || turn.Revision != i+1 || turn.Revision > state.Revision ||
                !seen.Add(turn.FromSceneId) || book.FindScene(turn.FromSceneId) is not { } prior ||
                prior.Chapter >= here.Chapter || prior.ViewpointId != here.ViewpointId ||
                prior.HistoryScope != here.HistoryScope || prior.ReplyReturn != null) continue;
            yield return (prior,turn.Revision);
        }
    }

    private static bool Disclosed(BookEdition book,Reading state,Scene here,Scene prior,string quote) =>
        MemoryMatch.ValidQuote(prior.Passage,quote) &&
        PassageSafety.Allows(book,prior,state,quote,visiblePassage:prior.Passage) &&
        PassageSafety.Allows(book,here,state,quote,approvedOutcome:quote);

    internal static IReadOnlyList<LiteraryPair> Reviewed(BookEdition book,Reading state,Scene here)
    {
        if (here.LiteraryLinks.Count == 0) return [];
        var origins = here.LiteraryLinks.ToLookup(l => l.EarlierSceneId,StringComparer.Ordinal);
        var results = new List<LiteraryPair>();
        foreach (var (prior,_) in Observed(book,state,here))
        {
            foreach (var link in origins[prior.Id])
            {
                var old = prior.LiteraryCues[link.EarlierCue];
                var current = here.LiteraryCues[link.CurrentCue];
                if (!Disclosed(book,state,here,prior,old.Quote) ||
                    !PassageSafety.Allows(book,here,state,current.Quote)) continue;
                results.Add(new(prior.Chapter,old.Quote,current.Quote,link.Relation,old.Importance+current.Importance,
                    link.Behavior?.Visible(book,state,here,old.Quote,current.Quote)));
            }
            if (results.Count == here.LiteraryLinks.Count) break;
        }
        return results.OrderByDescending(c => c.Importance).ThenByDescending(c => c.Chapter)
            .DistinctBy(c => (c.Earlier,c.Current)).Take(MaximumPairs).ToArray();
    }

    private sealed record Detail(Scene Scene,int Revision,string Quote,int Weight,bool Commitment = false);

    // Current editions select significant observations at import. Older
    // editions can use the existing sentence index for a character passage.
    // Never reclassify a rejected or private editorial finding as evidence.
    private static IEnumerable<Detail> Details(BookEdition book,Scene prior,int revision)
    {
        if (book.FormatVersion >= BookEdition.LiteraryFormat)
        {
            foreach (var cue in prior.LiteraryCues.Where(c => c.Importance >= 2))
                yield return new(prior,revision,cue.Quote,cue.Importance,cue.Kind == "promise");
            yield break;
        }
        foreach (var lead in prior.Leads.OrderByDescending(l => l.Category != null).Take(LiteraryCue.SceneLimit))
            yield return new(prior,revision,lead.Words,lead.Category switch
            {
                "commitment" or "contradiction" => 3,
                "deduction" or "consequence" => 2,
                _ => 1
            },lead.Category == "commitment");
        if (prior.Leads.Count == 0 && MemoryMatch.ValidQuote(prior.Passage,prior.Passage))
            yield return new(prior,revision,prior.Passage,1);
    }

    private static HashSet<string> Terms(string text) => CharacterRecall.SignificantWords(text)
        .Where(w => w.Length >= 4 && !SceneObservation.FunctionWord(w)).ToHashSet(StringComparer.Ordinal);

    // Never reinterpret a saved or cancelled intention as an automatic
    // discovery, including when its quote is a shorter part of a sentence.
    private static Func<Detail,bool> Unmarked(Reading state,Scene here)
    {
        if (state.Directives.Count == 0) return _ => true;
        var marked = state.Directives.Where(d => d.ActorId == here.ViewpointId && d.Intention != null &&
                d.Revision > 0 && d.Revision <= state.Turns.Count)
            .ToLookup(d => state.Turns[d.Revision-1].SceneId,d => d.Intention!,StringComparer.Ordinal);
        return d => !marked[d.Scene.Id].Any(i =>
            i.Evidence.Contains(d.Quote,StringComparison.Ordinal) || d.Quote.Contains(i.Evidence,StringComparison.Ordinal) ||
            i.RecursIn(d.Quote));
    }

    // Keep the focus inside the actual citation. Prefer an uncommon term
    // shared by both passages, including adjacent identifying words. A long
    // setup with no repeated language still has its original excerpt.
    private static string Focus(string quote,IReadOnlyDictionary<string,int> frequency)
    {
        var terms = Terms(quote).Where(frequency.ContainsKey).OrderBy(t => frequency[t])
            .ThenByDescending(t => t.Length);
        foreach (var term in terms)
        {
            int at = WorldStudy.FindPhrase(quote,term,StringComparison.OrdinalIgnoreCase);
            if (at < 0 || term.Length > 100) continue;
            // Keep a compound name together, whichever of its words is
            // more distinctive. Never cut the next token in half.
            int start = at, end = at + term.Length;
            bool Part(char c) => char.IsLetterOrDigit(c) || c is '-' or '’' or '\'';
            if (at > 0 && quote[at-1] == ' ')
            {
                var previous = at-1;
                while (previous > 0 && Part(quote[previous-1])) previous--;
                if (previous < at-1 && frequency.ContainsKey(quote[previous..(at-1)].ToLowerInvariant()))
                    start = previous;
            }
            if (end < quote.Length && quote[end] == ' ')
            {
                var next = end+1;
                while (next < quote.Length && Part(quote[next])) next++;
                if (next > end+1 && frequency.ContainsKey(quote[(end+1)..next].ToLowerInvariant()))
                    end = next;
            }
            return end-start <= 100 ? quote[start..end] : quote.Substring(at,term.Length);
        }
        if (quote.Length <= 100) return quote;
        var cut = quote.LastIndexOf(' ',99);
        return quote[..(cut > 0 ? cut : char.IsLowSurrogate(quote[100]) ? 99 : 100)];
    }

    // Match against words from the observed route only. Frequent vocabulary
    // carries less weight. A pivotal setup can qualify even after a complete
    // change of wording. Ranking alone never produces a comparison.
    internal static IReadOnlyList<LiteraryCandidate> ForReview(BookEdition book,Reading state,Scene here)
    {
        if (!ReaderIntentions.Available(here,state) || ReaderIntentions.Freedom(state) != NarrativeFreedom.Free ||
            here.Passage.Length is < 8 or > MemoryMatch.PassageLimit || state.SceneId != here.Id) return [];
        var current = Terms(here.Passage);
        current.ExceptWith(Terms(here.ViewpointName ?? ""));
        var details = Observed(book,state,here).Take(96)
            .SelectMany(p => Details(book,p.Scene,p.Revision))
            .Where(Unmarked(state,here)).Where(d => !here.Passage.Contains(d.Quote,StringComparison.Ordinal))
            .DistinctBy(d => d.Quote,StringComparer.Ordinal)
            .Select(d => (Detail:d,Terms:Terms(d.Quote))).ToArray();
        if (details.Length == 0) return [];
        var frequency = details.SelectMany(d => d.Terms.Where(current.Contains).Select(word => (d.Detail.Revision,word)))
            .Distinct().Select(pair => pair.word)
            .CountBy(w => w,StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var ordered = details.Select(d => (d.Detail,Overlap:d.Terms.Sum(w =>
                frequency.TryGetValue(w,out int count) ? 1d/count : 0)))
            .Where(d => d.Overlap > 0 || d.Detail.Weight >= 2)
            .OrderByDescending(d => d.Overlap + (d.Detail.Weight-1)*0.45)
            .ThenByDescending(d => d.Detail.Revision)
            .DistinctBy(d => d.Detail.Revision).Take(16).ToArray();
        var results = new List<LiteraryCandidate>(MemoryMatch.CandidateLimit);
        // If a distinctive pair of terms recurs, avoid burying that signal
        // among passages sharing only a common word. Keep pivotal setups.
        var threshold = ordered.Length == 0 ? 0 : ordered.Max(d => d.Overlap) / 3;
        foreach (var (detail,overlap) in ordered)
        {
            if (detail.Weight < 3 && overlap < threshold && results.Count != 0) continue;
            if (!Disclosed(book,state,here,detail.Scene,detail.Quote)) continue;
            var cue = Focus(detail.Quote,frequency);
            results.Add(new(detail.Scene.Chapter,new(detail.Revision,cue,detail.Quote,null),detail.Commitment));
            if (results.Count == MemoryMatch.CandidateLimit) break;
        }
        return results;
    }
}
