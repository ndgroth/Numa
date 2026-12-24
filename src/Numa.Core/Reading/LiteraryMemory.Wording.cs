namespace Numa.Core;

internal static partial class LiteraryMemory
{
    // Earlier publications can support a modest comparison without inferring
    // identity or causation. Both words must appear close together in a single
    // sentence on each visit and form a phrase on at least one of them.
    internal static LiteraryPair? RepeatedWords(BookEdition book,Reading state,Scene here)
    {
        if (book.FormatVersion >= BookEdition.LiteraryFormat || !ReaderIntentions.Available(here,state) ||
            here.Chapter <= 1 || here.Passage.Length > MemoryMatch.PassageLimit) return null;
        var current = Details(book,here,0).Select(d => (d.Quote,Words:Terms(d.Quote))).ToArray();
        if (current.Length == 0) return null;
        var unmarked = Unmarked(state,here);
        var vocabulary = current.SelectMany(c => c.Words).ToHashSet(StringComparer.Ordinal);
        vocabulary.ExceptWith(Terms(here.ViewpointName ?? ""));
        if (vocabulary.Count < 2) return null;
        LiteraryPair? found = null;
        foreach (var (prior,revision) in Observed(book,state,here).Take(96))
        {
            if (prior.Leads.Count != 0 && !prior.Leads.Any(l => l.Terms.Overlaps(vocabulary))) continue;
            foreach (var detail in Details(book,prior,revision))
            {
                if (!unmarked(detail) || !MemoryMatch.ValidQuote(prior.Passage,detail.Quote)) continue;
                var shared = Terms(detail.Quote);
                shared.IntersectWith(vocabulary);
                if (prior.Leads.FirstOrDefault(l => l.Words == detail.Quote) is { } lead)
                    shared.IntersectWith(lead.Terms);
                if (shared.Count < 2) continue;
                foreach (var (quote,words) in current)
                {
                    if (quote == detail.Quote || !DistinctivePair(detail.Quote,quote,shared,words) ||
                        !Disclosed(book,state,here,prior,detail.Quote)) continue;
                    // Repeated stock language and competing references are
                    // poor evidence for selecting one particular earlier visit.
                    if (found != null) return null;
                    found = new(prior.Chapter,detail.Quote,quote,"wording",0);
                }
            }
        }
        return found != null && PassageSafety.Allows(book,here,state,found.Current) ? found : null;
    }

    private static bool DistinctivePair(string earlier,string current,HashSet<string> shared,HashSet<string> words)
    {
        // Require literal lower-case words, not names, numbers or stems.
        static int Position(string text,string word) => WorldStudy.FindPhrase(text,word,StringComparison.Ordinal);
        static int Gap(int a,int b,string first,string second) => a < b ? b-a-first.Length : a-b-second.Length;
        var matches = shared.Where(w => words.Contains(w) && w.All(char.IsLetter))
            .Select(w => (Word:w, Then:Position(earlier,w), Now:Position(current,w)))
            .Where(m => m.Then >= 0 && m.Now >= 0).Take(12).ToArray();
        foreach (var (i,a) in matches.Index())
        for (int j = i+1; j < matches.Length; j++)
        {
            var b = matches[j];
            if (a.Word.Length+b.Word.Length < 10 && matches.Length < 3) continue;
            int first = Gap(a.Then,b.Then,a.Word,b.Word);
            int last = Gap(a.Now,b.Now,a.Word,b.Word);
            if (Math.Min(first,last) == 1 && Math.Max(first,last) <= 48) return true;
        }
        return false;
    }
}
