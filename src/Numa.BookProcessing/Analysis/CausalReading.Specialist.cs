using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class CausalReading
{
    private const string Independent="""
        NUMA_SPECIALIST_READING. Read the supplied source excerpts independently. Trace only demonstrably
        direct and indispensable connections between earlier actions and later events. Test each proposed
        connection against subsequent corrections and alternative causes. Similar images, routine, proximity,
        hearsay and shared people do not establish cause. An immediate action and the discovery of its effect
        can occur at different times. Never invent an intermediate event to complete a chain.
        """+"\n"+Format;

    private static bool CompleteTest(Test test) => Explanation(test.Mechanism) &&
        Explanation(test.Alternative) && StudioSource.Key(test.Alternative)!=StudioSource.Key(test.Mechanism);

    // Repair an actual failure to quote. An empty set, a missing cause or
    // overlapping genuine quotations cannot be overruled by another attempt.
    private static async Task<EditorialOrchestration.Result<Effects>?> RetryQuotationsAsync(
        CausalPerspective route,EditorialOrchestration routing,IGrouping<int,CausalFinding>[] competing,
        Effects answer,CancellationToken token)
    {
        var sites=route.Passages;
        bool Misquoted(IGrouping<int,CausalFinding> group)
        {
            var rows=answer.Events.Where(r=>r!=null && r.To==group.Key).ToArray();
            return rows.Select(r=>r.From).Order().SequenceEqual(group.Select(f=>f.From).Order()) &&
                rows.Any(e=>!string.IsNullOrWhiteSpace(e.Quote) &&
                    !sites[group.Key-1].Evidence.Quote.Contains(e.Quote,StringComparison.Ordinal));
        }
        var groups=competing.Where(Misquoted).Select(g=>new { to=g.Key,passage=sites[g.Key-1].Evidence.Quote,
            causes=g.Select(f=>new { f.From,text=sites[f.From-1].Evidence.Quote }).ToArray() }).ToArray();
        if (groups.Length==0) return null;
        return await routing.RequestAsync<Effects>(route.Viewpoint,sites[groups[0].to-1].Chapter,
            "Checking separate events","The proposed quotations could not be found in the cited passage.",
            StoryTask.Reasoning,Separate,new { groups },1400,reply=>
            {
                if (reply.Events is not {Count:<=2*MaxLinks} || reply.Events.Any(row=>row==null ||
                    !groups.Any(group=>group.to==row.To && group.causes.Any(c=>c.From==row.From))))
                    throw new InvalidDataException("A quotation must refer to an event under review.");
            },token);
    }

    // A negative judgment or competing verdicts are not missing assessments.
    // No specialist can turn an explicit veto into permission.
    private static bool MissingTest(IEnumerable<Test>? tests) => tests?.ToArray() switch
    {
        [] => true,
        [var test] => test.Direct && test.Necessary && !CompleteTest(test),
        _ => false
    };

    private static async Task<EditorialOrchestration.Result<Verdict>?> RetryMissingTestsAsync(CausalPerspective route,
        EditorialOrchestration routing,object entries,(int From,int To)[] missing,CancellationToken token)
    {
        if (missing.Length==0) return null;
        var candidates=missing.Select(p=>new { p.From,p.To }).ToArray();
        return await routing.RequestAsync<Verdict>(route.Viewpoint,route.Passages[missing[0].From-1].Chapter,
            "Review of missing evidence","The readings agree, but a causal test is missing or incomplete.",
            StoryTask.Reasoning,Judge,new { entries,candidates },1800,reply=>
            {
                if (reply.Observed is not {Length:<=Passages} ||
                    !reply.Observed.All(i=>i>0 && i<=route.Passages.Count) ||
                    reply.Observed.Distinct().Count()!=reply.Observed.Length ||
                    reply.Tests is not {Count:<=MaxLinks} || reply.Tests.Any(t=>t==null ||
                        !missing.Contains((t.From,t.To))))
                    throw new InvalidDataException("Use only the requested pairs and supplied passage numbers.");
            },token);
    }

    private static async Task<EditorialOrchestration.Result<Reading>?> CompareDisputesAsync(
        CausalPerspective route,EditorialOrchestration routing,object entries,CausalPassage[] passages,
        PriorEvidence prior,List<CausalFinding> findings,CancellationToken token)
    {
        var open=findings.Where(f=>f.Decision=="disputed" && passages[f.From-1].Observed &&
            passages[f.To-1].Observed && !prior.Conflicts(passages[f.From-1],passages[f.To-1])).ToArray();
        if (open.Length==0) return null;
        // The extra reader receives the same source window, including subsequent
        // corrections. It sees neither the disputed pairs nor prior conclusions.
        var result=await routing.RequestAsync<Reading>(route.Viewpoint,passages[open[0].From-1].Chapter,
            "Independent reading","The original readings disagree on a possible cause.",
            StoryTask.Reasoning,Independent,new { entries },1100,reply=>
            {
                if (reply.Links is not {Count:<=MaxLinks})
                    throw new InvalidDataException("A short list of direct causes is required.");
            },token);
        if (result.Value==null) return result;
        var proposed=result.Value.Links.OfType<Link>().ToLookup(l=>l.To);
        foreach (var f in open)
        {
            // A paragraph can contain two independent events. A separate
            // exact-quotation check must still distinguish those effects.
            // A new rival outside the original evidence cannot be dismissed.
            if (proposed[f.To].Any(other=>!findings.Any(known=>known.To==f.To && known.From==other.From &&
                    known.Decision is "supported" or "disputed")) ||
                proposed[f.To].Where(l=>l.From==f.From).ToArray() is not [var link] ||
                !Explanation(link.Reason)) continue;
            findings[findings.IndexOf(f)]=f with
            {
                Decision="supported", Specialist=link.Reason,
                Reason="A third reading independently found the same pair and the causal test passed."
            };
        }
        return result;
    }
}
