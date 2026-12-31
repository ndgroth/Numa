namespace Numa.Intelligence;

internal sealed record EditorialSample(int Chapter,string Scene,QualitySample Passage);

internal static class LongFormEditor
{
    // One representative per chapter in the broadest sample. A long scene
    // should not look like a book-wide pattern simply because it has many turns.
    internal static IReadOnlyList<LiteraryFinding> Review(IReadOnlyList<EditorialSample> history,int chapter,string scene)
    {
        var findings=new List<LiteraryFinding>();
        var ordered=history.DistinctBy(s=>s.Passage.Revision).OrderBy(s=>s.Passage.Revision).ToArray();
        void Assess(string scale,IEnumerable<EditorialSample> samples)
        {
            var window=samples.TakeLast(24).Select(s=>s.Passage).ToArray();
            if (window.Length<3 || !window.Any(s=>s.Source!=s.Text)) return;
            foreach (var f in LiteraryQuality.Evaluate(window,0).Where(f=>f.Name is
                     "Repeated openings" or "Repeated gestures" or "Voice drift" or "Similar voices" or
                     "Repeated dialogue" or "Forced suspense" or "Repeated phrasing" or "Explained emotion"))
                findings.Add(f with { Name=scale+" · "+f.Name,Observation=$"{f.Observation} Sample of {window.Length} passages." });
        }

        Assess("Scene",ordered.Where(s=>s.Chapter==chapter && s.Scene==scene));
        var current=ordered.Where(s=>s.Chapter==chapter).ToArray();
        if (current.DistinctBy(s=>s.Scene).Count()>1) Assess("Chapter",current);
        var representatives=ordered.GroupBy(s=>s.Chapter).Select(g=>g.LastOrDefault(s=>s.Passage.Text!=s.Passage.Source)
            ?? g.Last()).ToArray();
        Assess("Across chapters",representatives.TakeLast(6));
        if (representatives.Length>6)
            Assess("Book",Enumerable.Range(0,Math.Min(24,representatives.Length))
                .Select(i=>representatives[i*(representatives.Length-1)/Math.Min(23,representatives.Length-1)]));
        return findings;
    }

    internal static bool PreferSource(IReadOnlyList<LiteraryFinding> findings) =>
        findings.Any(f=>f.Name is "Book · Voice drift" or "Across chapters · Voice drift" or
            "Across chapters · Repeated phrasing") &&
        findings.Any(f=>f.Name is "Voice drift" or "Repeated phrasing");
}
