using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Discovery has no path to a runtime permission. Ranking is deliberately
// separate from editorial verification and the live, per-reading decision.
internal sealed record IntimacyLead(ExpansionSite Site,string Passage,bool NeedsBoundaryReview);
internal sealed record ExpansionLeads(int Considered,int Examined,IReadOnlyList<IntimacyLead> Leads);

internal static class ExpansionSearch
{
    internal const int Limit=256;
    internal const int ExtendedLimit=1536;
    private sealed record Window(ExpansionSite Site,string Text);

    // The local search is a triage tool. An ordinary conversation,
    // examination or discussion about a third party often resembles the
    // broad topic of intimacy. Require two complete statements followed
    // by narrative space, then contrast the situation with these rivals.
    private static readonly string[] Situations=[
        "Two adult lovers tell each other they want sexual intimacy now. They each choose to make love.",
        "Both adult partners express mutual desire and agree to the same sexual encounter. The story briefly describes it.",
        "The conversation concerns another person's romantic or sexual life, a recollection, or an imagined future.",
        "A professional consultation, medical examination or ordinary domestic instruction is taking place.",
        "One person is afraid, reluctant, manipulated or ordered to comply. A limit is ignored or consent is uncertain.",
        "Two people are admiring clothing, discussing an outfit or handling a personal possession in an ordinary setting.",
        "A routine social exchange, friendship or affectionate greeting with no sexual encounter."
    ];

    internal static IEnumerable<string> ConversationWindows(string passage)
    {
        var quotes=SpeechAttribution.QuotationRanges(passage).Take(2048).ToArray();
        int previousEnd=0;
        for(int i=1;i<quotes.Length;i++)
        {
            var first=quotes[i-1];
            var last=quotes[i];
            int after=last.End.Value;
            if (after-first.Start.Value>400 || after+6>passage.Length || after<=previousEnd ||
                passage.AsSpan()[first].SequenceEqual(passage.AsSpan()[last])) continue;
            int boundary=i+1<quotes.Length ? quotes[i+1].Start.Value : passage.Length;
            if (passage[after..Math.Min(boundary,after+160)].Count(char.IsLetter)<5) continue;
            int start=Math.Max(0,first.Start.Value-45);
            int end=Math.Min(start+500,passage.Length);
            if (start>0 && char.IsLowSurrogate(passage[start])) start++;
            if (end<passage.Length && char.IsHighSurrogate(passage[end-1])) end--;
            var excerpt=passage[start..end].Trim();
            if (excerpt.Length<45) continue;
            yield return excerpt;
            previousEnd=after+90;
        }
    }

    internal static async Task<ExpansionLeads> FindAsync(IReadOnlyList<ExpansionSite> sites,string path,int? chapter,
        CancellationToken token,bool extended=false)
    {
        token.ThrowIfCancellationRequested();
        var reference=await LiterarySpecialists.ReadReferenceAsync(path,null,token)
            ?? throw new InvalidDataException("A private topic reference is required.");
        var windows=new List<Window>();
        var inspected=new HashSet<string>(StringComparer.Ordinal);
        foreach (var site in sites)
        {
            token.ThrowIfCancellationRequested();
            if (site.Action!=null || site.Status is ExpansionStatus.Approved or ExpansionStatus.Authored ||
                chapter!=null && site.Scene.Chapter!=chapter || site.Scene.Actions.Any(a=>
                    a.Participation?.Kind is "pressured" or "imposed" or "refused" or "withdrawn" or "ignored"))
                continue;
            if (windows.Count>=16384) break;
            var conversations=ConversationWindows(site.Scene.Passage).ToArray();
            foreach(var excerpt in StudioSource.Sample(conversations,chapter.HasValue ? 96 : 20))
                if (inspected.Add(excerpt)) windows.Add(new(site,excerpt));
        }
        if (windows.Count==0) return new(0,0,[]);
        // Sort by chapter before sampling, so a long opening route cannot
        // displace every later viewpoint.
        var targets=StudioSource.Sample(windows.OrderBy(w=>w.Site.Scene.Chapter).ToArray(),extended ? ExtendedLimit : Limit).ToArray();
        using var http=LiterarySpecialists.LocalThemeClient();
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        stop.CancelAfter(TimeSpan.FromMinutes(2));
        var model=await OllamaStoryEmbeddings.InstalledAsync(http,reference.Model,stop.Token);
        var vectors=await LiterarySpecialists.EncodeAsync(http,model.Name,
            [..reference.Examples.Select(e=>e.Passage),..targets.Select(t=>t.Text),..Situations],stop.Token);
        var ranker=new LiterarySpecialists.ThemeRanker(reference.Examples.Select((e,i)=>(e.Area,vectors[i])).ToArray());
        var leads=new List<(IntimacyLead Lead,double Score)>();
        foreach(var (i,window) in targets.Index())
        {
            stop.Token.ThrowIfCancellationRequested();
            var point=vectors[reference.Examples.Count+i];
            var scores=ranker.Rank(point);
            if (!scores.Any(p=>p.Area=="intimacy")) continue;
            var similar=vectors.TakeLast(Situations.Length).Select(v=>OllamaStoryEmbeddings.Similarity(v,point)).ToArray();
            var margin=similar.Take(2).Max()-similar.Skip(2).Max();
            if (margin<=0) continue;
            var caution=scores.Any(t=>t.Area is "boundaries" or "cruelty" or "authority" or "dominance");
            leads.Add((new(window.Site,window.Text,caution),margin));
        }
        return new(windows.Count,targets.Length,leads.OrderByDescending(c=>c.Score).Select(c=>c.Lead)
            .DistinctBy(c=>c.Site.Scene.Id).Take(12).ToArray());
    }
}
