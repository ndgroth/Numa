using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class CausalReading
{
    private const int DiscoveryLimit=3;
    private const int TargetLimit=6;

    private sealed record DiscoveryResult(DiscoveryReview? Coverage,int Rejected=0,int Unverified=0);
    private sealed record Trace(int From,int To,string CauseQuote,string ResultQuote,bool Direct,bool Necessary,
        bool Experienced,string Mechanism,string Alternative);
    private sealed record Traces([property:System.Text.Json.Serialization.JsonConverter(typeof(LiteraryRows<Trace>))]
        List<Trace?> Tests);
    private sealed record Comparison(int To,int ChosenFrom,int RejectedFrom,string Evidence,string Reason);
    private sealed record Comparisons(List<Comparison> Decisions);

    private const string Discover="""
        NUMA_GAP_DISCOVERY. Examine this story for practical consequences that are easy to miss. Track the fate of
        objects, changing constraints, and choices somebody can no longer make. Look for an absence, substitution,
        delayed effect or workaround that would make little sense without an earlier moment. Focus on the supplied
        target indices as possible results. Choose their causes from all earlier entries. Use only immediate
        necessary links, not coincidence or recurring language. Leave a result out if it lacks evidence.
        """+"\n"+Format;

    private const string TraceBack="""
        NUMA_GAP_CONFIRM. Work independently. For each requested target, identify the earlier event indispensable
        to a specific outcome there. You have the original excerpts in order. Choose the most direct cause yourself.
        Include a test only if the two entries show a genuine link. Never rely on sequence or vocabulary alone.
        Return tests, one at most per target. Use from for the earlier index and to for the target index.
        Copy causeQuote and resultQuote exactly from those two entries, each a unique continuous clause identifying
        the event in its own passage. Do not paraphrase quotations. Direct means no intermediate cause was skipped.
        Necessary means removing this earlier event would prevent this specific result. Experienced means the named
        character personally experienced both cited events, with no hearsay or guesswork. Mark uncertainties false.
        Give the mechanism and a different plausible alternative or objection, each a short sentence in the original
        language under 240 characters. If no pair qualifies, return an empty tests array.
        """;
    private const string Resolve="""
        NUMA_GAP_RIVALS. Judge a possible conflict from the original text. Consider only the two supplied earlier
        indices for each target. Return a decision only if one is a necessary direct cause of the stated result
        and the other is clearly unsupported as an explanation of that SAME event. If the causes explain different
        outcomes in the passage, depend on one another, both contribute, or are ambiguous, omit this decision.
        Use to, chosenFrom and rejectedFrom exactly as numbered. Copy a unique, verbatim clause from the result
        passage into evidence and give a concise reason for rejecting the other explanation, under 240 characters
        in the language of the manuscript. Return an empty decisions array if nothing is settled.
        """;

    private static bool Literal(string passage,string? quote)
    {
        if (quote==null || !StudioSource.Short(quote,240) || quote.Count(char.IsLetterOrDigit)<6) return false;
        int offset=passage.IndexOf(quote,StringComparison.Ordinal);
        return offset>=0 && offset==passage.LastIndexOf(quote,StringComparison.Ordinal);
    }

    private static async Task<DiscoveryResult> DiscoverAsync(object entries,CausalPassage[] passages,
        List<CausalFinding> findings,PriorEvidence prior,StudioModelCalls writer,StudioModelCalls reviewer,
        Reading? specialist,bool empty,CancellationToken token)
    {
        int room=Math.Min(DiscoveryLimit,2*MaxLinks-findings.Count);
        if (room<=0 || passages.Length<3) return new(null);
        var used=findings.Select(f=>(f.From,f.To)).ToHashSet();
        bool Available(CausalPassage from,CausalPassage to) =>
            Ordered(passages,from.Index,to.Index) && (empty || from.Observed && to.Observed) &&
            !used.Contains((from.Index,to.Index)) && !prior.Conflicts(from,to);
        var targets=StudioSource.Sample(passages.Where(p=>
            !findings.Any(f=>f.To==p.Index && f.Decision is "supported" or "conflict" or "unverified" or "conditional") &&
            passages.Any(f=>Available(f,p))).Select(p=>p.Index).ToArray(),TargetLimit);
        if (targets.Length==0) return new(null);

        int invalid=0,proposed=0;
        var accepted=new List<CausalFinding>();
        DiscoveryResult Report(int incomplete=0) => new(new(targets.Length,proposed,accepted.Count),invalid,incomplete);
        var active=writer;
        try
        {
            // Reuse a specialist's independent nominations when already available.
            // Neither the first reader nor the tracer sees prior editorial notes.
            var suggestions=specialist ?? await writer.ReadAsync<Reading>("discover overlooked causes",StoryTask.Reasoning,
                Discover,new { entries,targets },r=>
                {
                    if (r.Links is not {Count:<=MaxLinks}) throw new InvalidDataException("Too many proposed causes.");
                },token,maxTokens:1000,singleAttempt:true,structured:true);
            var nominations=suggestions.Links.OfType<Link>().Where(l=>targets.Contains(l.To) &&
                Ordered(passages,l.From,l.To) && Available(passages[l.From-1],passages[l.To-1]) &&
                Explanation(l.Reason)).GroupBy(l=>l.To).Where(g=>g.Count()==1)
                .Select(g=>g.Single()).OrderBy(l=>l.To).Take(room).ToArray();
            proposed=nominations.Length;
            if (proposed==0) return Report();
            active=reviewer;
            var trace=await reviewer.ReadAsync<Traces>("tracing an unexplained outcome",StoryTask.Reasoning,
                TraceBack,new { entries,targets=nominations.Select(l=>l.To).ToArray() },r=>
                {
                    if (r.Tests is not {Count:<=DiscoveryLimit}) throw new InvalidDataException("Too many confirmations.");
                },token,maxTokens:1500,singleAttempt:true,structured:true);

            var decisions=trace.Tests.OfType<Trace>().ToLookup(t=>t.To);
            invalid+=trace.Tests.Count(t=>t==null || !nominations.Any(n=>n.To==t.To));
            var conflicts=new List<(CausalFinding New,CausalFinding Old)>();
            foreach (var link in nominations)
            {
                if (decisions[link.To].ToArray() is not [var test] || test.From!=link.From ||
                    !test.Direct || !test.Necessary || !test.Experienced ||
                    !Explanation(test.Mechanism) || !Explanation(test.Alternative) ||
                    StudioSource.Key(test.Mechanism)==StudioSource.Key(test.Alternative) ||
                    !Literal(passages[link.From-1].Evidence.Quote,test.CauseQuote) ||
                    !Literal(passages[link.To-1].Evidence.Quote,test.ResultQuote)) continue;
                var finding=new CausalFinding(link.From,link.To,null,null,test.Mechanism,test.Alternative,"supported",
                    "Two additional readings independently traced the same result to this earlier event.")
                {
                    Discovery=new(specialist==null ? "reread" : "specialist",link.Reason,test.CauseQuote,test.ResultQuote)
                };
                var rivals=findings.Where(f=>f.To==link.To && f.Decision=="disputed").ToArray();
                if (rivals.Length==0) Add(finding);
                else if (rivals is [var rival]) conflicts.Add((finding,rival));
            }
            if (conflicts.Count==0) return Report();

            // Adjudicate a previous one-sided explanation without disclosing
            // which cause is the newcomer. Earlier vetoes and supported links
            // are never candidates for replacement.
            var questions=conflicts.Select(c=>new { c.New.To,choices=new[]{c.Old.From,c.New.From}.Order().ToArray(),
                result=c.New.Discovery!.ResultQuote }).ToArray();
            var judgment=await reviewer.ReadAsync<Comparisons>("checking rival causes",StoryTask.Reasoning,
                Resolve,new { entries,questions },r=>
                {
                    if (r.Decisions==null || r.Decisions.Count>questions.Length || r.Decisions.Contains(null!))
                        throw new InvalidDataException("Review only the competing pairs supplied.");
                },token,maxTokens:950,singleAttempt:true,structured:true);
            foreach (var (fresh,rival) in conflicts)
            {
                if (judgment.Decisions.Where(d=>d.To==fresh.To).ToArray() is not [var result] ||
                    result.ChosenFrom!=fresh.From || result.RejectedFrom!=rival.From || !Explanation(result.Reason) ||
                    !Literal(passages[fresh.To-1].Evidence.Quote,result.Evidence) ||
                    !SameEvent(fresh.Discovery!.ResultQuote,result.Evidence)) continue;
                findings[findings.IndexOf(rival)]=rival with
                {
                    Decision="unsupported",Rebuttal=new(fresh.From,result.Evidence,result.Reason),
                    Reason="A comparison of both explanations rejected the earlier one-sided reading."
                };
                Add(fresh);
            }
            return Report();
        }
        catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) || active.CacheOnlyMode)
        {
            return Report(1);
        }

        void Add(CausalFinding finding)
        {
            if (empty)
            {
                foreach (int i in new[]{finding.From-1,finding.To-1})
                    passages[i]=passages[i] with { Observed=true };
            }
            accepted.Add(finding);
            findings.Add(finding);
        }
    }

    private static bool SameEvent(string a,string b) =>
        a.Contains(b,StringComparison.Ordinal) || b.Contains(a,StringComparison.Ordinal);

    private static bool ValidDiscovery(CausalPerspective row)
    {
        var recovered=row.Findings.Where(f=>f.Discovery!=null).ToArray();
        if (row.Discovery is {} review)
        {
            if (review.Examined is <1 or >TargetLimit || review.Proposed is <0 or >DiscoveryLimit ||
                review.Proposed>review.Examined || review.Confirmed!=recovered.Length ||
                review.Confirmed>review.Proposed) return false;
        }
        else if (recovered.Length!=0) return false;
        foreach (var f in recovered)
        {
            var proof=f.Discovery!;
            if (proof.Method is not ("specialist" or "reread") || f.Decision!="supported" ||
                f.Forward!=null || f.Backward!=null || f.Specialist!=null || f.EffectQuote!=null ||
                !Ordered(row.Passages,f.From,f.To) || !Explanation(proof.Proposal) ||
                !Literal(row.Passages[f.From-1].Evidence.Quote,proof.CauseQuote) ||
                !Literal(row.Passages[f.To-1].Evidence.Quote,proof.ResultQuote)) return false;
        }
        foreach (var f in row.Findings)
        {
            if (f.Rebuttal is not {} exclusion) continue;
            if (f.Decision!="unsupported" || !(Explanation(f.Forward)^Explanation(f.Backward)) ||
                !Explanation(exclusion.Reason) || !Ordered(row.Passages,f.From,f.To) ||
                !Literal(row.Passages[f.To-1].Evidence.Quote,exclusion.Evidence) ||
                !recovered.Any(other=>other.To==f.To && other.From==exclusion.ChosenFrom &&
                    SameEvent(other.Discovery!.ResultQuote,exclusion.Evidence))) return false;
        }
        return true;
    }
}
