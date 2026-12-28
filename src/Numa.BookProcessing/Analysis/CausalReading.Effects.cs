namespace Numa.BookStudio;

internal static partial class CausalReading
{
    private sealed record Effect(int From,int To,string Quote);
    private sealed record Effects(List<Effect> Events);

    private const string Separate="""
        NUMA_CAUSE_EVENTS. Do the proposed causes actually explain DIFFERENT events in one passage?
        For example, an event and someone finding out about it can have distinct causes. Check the original
        passages and the proposed mechanisms. Never split the same result into pieces to make agreement possible.
        If all proposed links to a passage clearly refer to separate outcomes, return one entry in events per link
        with its exact from and to numbers and a quote naming only its own outcome, copied verbatim from passage.
        Each quote must stand on its own, be unique, contain at least eight letters, and not overlap another quote.
        Omit the entire group if any two explanations compete for the same result or the evidence is uncertain.
        Return an empty events array when none qualify.
        """;

    private static bool DistinctEffects(string passage,IEnumerable<CausalFinding> candidates,Effect[] effects)
    {
        if (effects.Length<2 || !effects.Select(e=>e.From).Order().SequenceEqual(candidates.Select(c=>c.From).Order()))
            return false;
        int previous=0;
        var regions=new List<(int Start,int End)>();
        foreach (var e in effects)
        {
            if (!StudioSource.Short(e.Quote,240) || e.Quote.Count(char.IsLetter)<8) return false;
            var at=passage.IndexOf(e.Quote,StringComparison.Ordinal);
            if (at<0 || at!=passage.LastIndexOf(e.Quote,StringComparison.Ordinal)) return false;
            regions.Add((at,at+e.Quote.Length));
        }
        foreach (var (start,end) in regions.Order())
        {
            if (start<previous) return false;
            previous=end;
        }
        return true;
    }
}
