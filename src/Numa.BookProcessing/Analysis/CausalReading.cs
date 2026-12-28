using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class CausalReading
{
    internal const int Version=2;
    private const int Perspectives=2;
    private const int Passages=18;
    private const int MaxLinks=6;
    private sealed record Link(int From,int To,string Reason);
    private sealed record Reading([property:System.Text.Json.Serialization.JsonConverter(typeof(LiteraryRows<Link>))]
        List<Link?> Links);
    private sealed record Test(int From,int To,bool Direct,bool Necessary,string Mechanism,string Alternative,
        CausalContext? Context=null);
    private sealed record Verdict(int[] Observed,
        [property:System.Text.Json.Serialization.JsonConverter(typeof(LiteraryRows<Test>))] List<Test?> Tests);

    private const string Forward="""
        NUMA_CAUSE_FORWARD. You are a close reader. Reconstruct the chain of material changes across the numbered
        passages. For every concrete action ask what changes because of it and which later passage shows that change.
        Include each immediate causal step separately, even a contributing action when other conditions matter.
        A gap of several passages is normal. Exclude coincidences,
        echoes, unconfirmed assertions, reports and similarity alone.
        """;
    private const string Backward="""
        NUMA_CAUSE_BACKWARD. You are a skeptical literary editor. For each later outcome, identify which earlier
        passage supplied its necessary cause or a genuine contributing condition. Check whether an intervening action or a later correction offers a
        different explanation. Include each immediate causal step separately. Omit coincidental, thematic and purely
        chronological links.
        """;
    private const string Format="""
        Return a JSON object with links, a list of zero to six pairs. For each link, from is the SMALLER index of the
        cause and to is the LARGER index of its result. Require from < to in different chapters. The reason is one
        sentence in the language of the manuscript explaining how the two passages connect. Limit it to 240
        characters. Check every entry, including the first and last. Use each pair once. If no clear connections
        exist, return an empty list.
        """;
    private const string Judge="""
        NUMA_CAUSE_TEST. Judge the proposed pairs from the source entries. Do not rely on the proposals as proof. Read
        every entry in order. In observed list EVERY index in which the viewpoint character personally experiences the
        cited actions or observations. Exclude hearsay, imagined events, other viewpoints and unknown attribution.
        For each candidate produce one test with the same from and to. Explain the mechanism in one short sentence and
        give a DIFFERENT plausible explanation or the best argument against the claim in alternative. Both fields must
        be nonempty and under 240 characters, using the manuscript's language. Direct means an immediate causal step,
        without missing an intermediate cause. Necessary means the specific result in the text would have been
        prevented by removing the earlier cause. Test physical consequences as well as decisions. Direct and necessary
        can both be true. If doubtful mark the test false. Repeated imagery, timing and similar words are
        insufficient. Respect corrections in later passages.
        When supported, add context. Classify relation as necessary (direct and necessary), contributor
        (direct but not necessary), indirect (intervening steps), chronology, coincidence, similarity or speculation.
        Set eventOrder to before, overlapping, after or unknown for the cause relative to its result in story time,
        allowing for recollections. Copy causeQuote and resultQuote as short, unique verbatim clauses, at least
        six letters each. In people include up to three explicit roles. Use the entry index, exact name, role
        (actor, contributor, witness, informed, mistaken or reporter) and a unique verbatim quote including that
        name. An action is not proof someone else witnessed it. Omit uncertain roles. Keep quotations brief.
        Use null context when unsupported. Do not invent missing events.
        """;

    internal static async Task<StudioDraft> PrepareAsync(StudioDraft draft,ImportedBook source,IStoryProvider provider,
        string cache,IProgress<StudioProgress>? progress,CancellationToken token,bool recoverMissing=false,bool discover=false)
    {
        token.ThrowIfCancellationRequested();
        if (!draft.IncludesCompleteSource || draft.Literary?.SourceHash!=source.Sha256 ||
            draft.Histories!=null || draft.Causality!=null || source.Chapters.Count<2 ||
            LiteraryAnalysis.Problems(draft.Literary,source).Count!=0) return draft;
        var routes=Select(draft,source,token);
        if (routes.Length==0) return draft;
        var folder=Directory.CreateDirectory(Path.Combine(cache,"causality-v1")).FullName;
        var writer=new StudioModelCalls(LiteraryAnalysis.Extractor(provider),folder);
        var reviewer=new StudioModelCalls(LiteraryAnalysis.Critic(provider),folder);
        var routing=EditorialOrchestration.Create(provider,draft,source,cache,progress);
        var readings=new List<CausalPerspective>();
        foreach (var route in routes)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Checking cause and effect",readings.Count,routes.Length,
                $"Testing possible explanations for events involving {route.Passages[0].Name}."));
            readings.Add(await CompareAsync(draft,route,writer,reviewer,routing,discover,token));
        }
        StudioDraft Attach(StudioDraft target,IReadOnlyList<CausalPerspective> records)
        {
            var study=new CausalStudy(Version,source.Sha256,"",records);
            return target with { Causality=study with { Fingerprint=Stamp(study) } };
        }
        if (routing!=null) draft=await routing.AttachAsync(draft,token);
        var original=Attach(draft,readings);
        if (!recoverMissing) return original;
        var (expanded,checkedRoutes)=await RestoreRolesAsync(draft,source,readings,reviewer,token);
        var candidate=Attach(expanded,checkedRoutes);
        if (ReferenceEquals(expanded,draft)) return candidate;
        var roles=draft.Scenes.Select(s=>s.Viewpoint).Where(id=>id!=FullBookCompiler.BaselineId).Distinct().ToArray();
        return ConsequenceEditing.TryCompile(candidate,source,roles,token)!=null ? candidate : original;
    }

    private static async Task<CausalPerspective> CompareAsync(StudioDraft draft,CausalPerspective route,
        StudioModelCalls writer,StudioModelCalls reviewer,EditorialOrchestration? routing,bool discover,CancellationToken token)
    {
        int invalid=0,unverified=0;
        var sites=route.Passages;
        var entries=sites.Select(s=>new { s.Index,s.Chapter,viewpoint=s.Name,text=s.Evidence.Quote }).ToArray();
        var input=new { source=draft.Literary!.SourceHash,entries };
        async Task<T?> Read<T>(StudioModelCalls calls,string stage,string prompt,object data,
            Func<T,bool> fits,int tokens) where T:class
        {
            try
            {
                return await calls.ReadAsync<T>(stage,StoryTask.Reasoning,prompt,data,value=>
                {
                    if (!fits(value)) throw new InvalidDataException("This causal reading exceeds its evidence budget.");
                },token,maxTokens:tokens,singleAttempt:true,structured:true);
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) || calls.CacheOnlyMode)
            {
                unverified++;
                return null;
            }
        }

        // Neither reader is shown the other one's conclusions or the book's
        // earlier editorial notes. Keep the two requests separately resumable.
        async Task<Dictionary<(int From,int To),string>> Propose(StudioModelCalls calls,string prompt)
        {
            var response=await Read<Reading>(calls,"cause reading",prompt+"\n"+Format,input,
                r=>r.Links is {Count:<=MaxLinks},1000);
            var pairs=new Dictionary<(int,int),string>();
            if (response==null) return pairs;
            var grouped=response.Links.OfType<Link>().ToLookup(l=>(l.From,l.To));
            foreach (var link in response.Links)
            {
                if (link==null || !Ordered(sites,link.From,link.To) || !Explanation(link.Reason) ||
                    grouped[(link.From,link.To)].Count()!=1) { invalid++; continue; }
                pairs.Add((link.From,link.To),link.Reason);
            }
            return pairs;
        }

        var forward=await Propose(writer,Forward);
        var backward=await Propose(reviewer,Backward);
        var pairs=forward.Keys.Union(backward.Keys).Order().ToArray();
        if (pairs.Length==0 && (!discover || unverified>0 || invalid>0))
            return route with { Rejected=invalid,Unverified=unverified };
        var candidates=pairs.Select(p=>new { p.From,p.To,forward=forward.GetValueOrDefault(p),
            backward=backward.GetValueOrDefault(p) }).ToArray();
        var verdict=pairs.Length==0 ? null : await Read<Verdict>(reviewer,"cause challenge",Judge,new { input,candidates },
            v=>v.Observed is {Length:<=Passages} && v.Observed.All(i=>i>0 && i<=sites.Count) &&
                v.Observed.Distinct().Count()==v.Observed.Length && v.Tests is {Count:<=2*MaxLinks},2400);
        var tested=verdict?.Tests.OfType<Test>().ToLookup(t=>(t.From,t.To));
        var repair=routing==null ? null : await RetryMissingTestsAsync(route,routing,entries,
            pairs.Where(p=>forward.ContainsKey(p) && backward.ContainsKey(p) &&
                MissingTest(tested?[p])).ToArray(),token);
        var findings=new List<CausalFinding>();
        var prior=new PriorEvidence(draft);
        var passages=sites.Select(s=>s with { Observed=(verdict ?? repair?.Value)?.Observed.Contains(s.Index)==true }).ToArray();
        var recovered=new HashSet<(int From,int To)>();
        if (verdict!=null) invalid+=verdict.Tests.Count(t=>t==null || !pairs.Contains((t.From,t.To)));
        foreach (var pair in pairs)
        {
            var a=forward.GetValueOrDefault(pair);
            var b=backward.GetValueOrDefault(pair);
            bool retried=MissingTest(tested?[pair]) && repair?.Value!=null;
            var assessment=retried ? repair!.Value!.Tests.OfType<Test>().Where(t=>t.From==pair.From && t.To==pair.To) :
                tested?[pair];
            if (assessment?.ToArray() is not [var test] || !CompleteTest(test))
            {
                if (verdict!=null) invalid++;
                findings.Add(new(pair.From,pair.To,a,b,null,null,"unverified","No unique, complete independent test."));
                continue;
            }
            var early=passages[pair.From-1];
            var late=passages[pair.To-1];
            if (test.Context is {} detail && (!prior.ValidContext(early,late,detail) || !Consistent(test,detail)))
            {
                invalid++;
                findings.Add(new(pair.From,pair.To,a,b,null,null,"unverified","The causal test contradicts its citations or conditions."));
                continue;
            }
            (string decision,string reason)=test.Context is { EventOrder:not "before",Relation:"necessary" or "contributor" or "indirect" }
                ? ("unverified","Narrative order does not establish that the cause preceded the result.")
                : prior.IndirectKnowledge(route.Viewpoint,test.Context)
                ? ("unverified","A report or misunderstanding cannot establish direct observation by this viewpoint.")
                : test.Context is { Relation:"contributor" or "indirect" }
                ? ("conditional","The cited condition may affect the result. Removing it does not prove the result disappears.")
                : (!test.Direct || !test.Necessary)
                ? ("unsupported","The later event may have another cause or depend on an intervening event.")
                : a==null || b==null ? ("disputed","Only one reading identified this pair.")
                : !early.Observed || !late.Observed || retried && (!repair!.Value!.Observed.Contains(pair.From) ||
                    !repair.Value.Observed.Contains(pair.To)) ? ("unverified","The viewpoint cannot confirm both events.")
                : prior.Conflicts(early,late) ? ("conflict","An existing assessment or source attribution conflicts.")
                : ("supported","Both readings and the independent test support this direct dependency.");
            if (retried && decision=="supported") recovered.Add(pair);
            findings.Add(new(pair.From,pair.To,a,b,test.Mechanism,test.Alternative,decision,reason) { Context=test.Context });
        }
        var reread=routing==null ? null : await CompareDisputesAsync(route,routing,entries,passages,prior,findings,token);
        DiscoveryReview? coverage=null;
        if (discover && (verdict!=null || pairs.Length==0))
        {
            var extra=await DiscoverAsync(entries,passages,findings,prior,writer,reviewer,
                reread?.Value,pairs.Length==0,token);
            unverified+=extra.Unverified;
            invalid+=extra.Rejected;
            coverage=extra.Coverage;
        }
        // Competing plausible causes of the same event cannot individually
        // authorize erasing that event. A rejected conjecture is not a rival.
        var competing=findings.Where(f=>f.Decision is "supported" or "disputed")
            .GroupBy(f=>f.To).Where(g=>g.Count()>1 && g.Any(f=>f.Decision=="supported")).ToArray();
        if (competing.Length>0)
        {
            var groups=competing.Select(g=>new { to=g.Key,passage=sites[g.Key-1].Evidence.Quote,
                causes=g.Select(f=>new { f.From,text=sites[f.From-1].Evidence.Quote,f.Mechanism }) });
            var answer=await Read<Effects>(reviewer,"separate events",Separate,
                new { source=draft.Literary.SourceHash,groups },v=>v.Events is {Count:<=2*MaxLinks},1400);
            var citations=routing!=null && answer is { Events.Count:>0 }
                ? await RetryQuotationsAsync(route,routing,competing,answer,token) : null;
            int restored=0;
            foreach (var group in competing)
            {
                var rows=answer?.Events.Where(r=>r!=null && r.To==group.Key).ToArray() ?? [];
                var separate=DistinctEffects(sites[group.Key-1].Evidence.Quote,group,rows);
                if (!separate && rows.Length>0) invalid++;
                if (!separate && citations?.Value!=null)
                {
                    rows=citations.Value.Events.Where(r=>r.To==group.Key).ToArray();
                    separate=DistinctEffects(sites[group.Key-1].Evidence.Quote,group,rows);
                    if (separate) restored+=group.Count(i=>i.Decision=="supported");
                }
                foreach (var item in group)
                {
                    if (separate) findings[findings.IndexOf(item)]=item with
                        { EffectQuote=rows.Single(e=>e.From==item.From).Quote };
                    else if (item.Decision=="supported") findings[findings.IndexOf(item)]=item with
                        { Decision="conflict",Reason="More than one plausible cause leads to this result." };
                }
            }
            if (citations?.Value!=null)
                routing!.Complete(citations.Index,restored>0 ? "Exact quotations distinguish separate events. The passage remains intact." :
                    "The events could not be separated.",restored);
        }
        if (repair?.Value!=null)
            routing!.Complete(repair.Index,"The missing tests were reviewed against the original excerpts.",
                findings.Count(f=>f.Decision=="supported" && recovered.Contains((f.From,f.To))));
        if (reread?.Value!=null)
        {
            int confirmed=findings.Count(f=>(f.Specialist!=null || f.Discovery?.Method=="specialist") &&
                f.Decision=="supported");
            routing!.Complete(reread.Index,confirmed>0 ? "A separate reading corroborated the cited events." :
                "The additional reading established no further link.",confirmed);
        }
        return new(route.Viewpoint,passages,findings,invalid,unverified) { Discovery=coverage };
    }
}
