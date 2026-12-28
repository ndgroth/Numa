using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class EditorialOrchestrationChecks
{
    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,original,actor)=ContinuationChecks.CausalBase();
        var expert=new Reader("expert","normal");
        var model=Models("normal",expert);
        var draft=await CausalReading.PrepareAsync(original,source,model,folder,null,default);
        Check.That(CausalReading.Valid(draft,source) && EditorialOrchestration.Valid(draft,source) &&
            draft.Routing is { Calls:1,CallLimit:2,MaximumUsd:0.1m,ReservedUsd:0.04m,
                Interventions:[{ Confirmed:1 }] } && expert.Count==1 &&
            draft.Causality!.Perspectives.Single().Findings.Any(f=>f.Decision=="supported" &&
                f.Specialist==Independent && f.Backward==null),"a specialist can independently confirm a missing cause");
        return (source,draft,actor);
    }

    private const string Independent="PRIVATE separate reading established the connection.";
    private static EditorialModels Models(string mode,Reader specialist,decimal maximum=0.1m,string identity="test") =>
        new(new Reader("first",mode),new Reader("second",mode))
            { Specialist=new(specialist,identity,maximum,0.04m,StoryTask.Reasoning) };

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-specialist-");
        try
        {
            var folder=temp.FullName;
            var (source,draft,actor)=await PrepareAsync(folder);
            var baseline=ContinuationChecks.CausalBase().Draft;
            var untouched=await CausalReading.PrepareAsync(baseline,source,
                new EditorialModels(new Reader("first","normal"),new Reader("second","normal")),folder,null,default);
            Check.That(untouched.Routing==null && untouched.Causality!.Perspectives.Single().Findings
                .Any(f=>f.From==1 && f.Decision=="disputed"),"no specialist or spent amount without server configuration");

            var resume=new Reader("expert","normal");
            var cached=await CausalReading.PrepareAsync(baseline,source,Models("normal",resume),folder,null,default);
            Check.That(resume.Count==0 && cached.Causality!.Fingerprint==draft.Causality!.Fingerprint &&
                cached.Routing is {Calls:1,ReservedUsd:0.04m},"checkpoint reuse is free and keeps the original allowance");
            var changed=await CausalReading.PrepareAsync(baseline,source,Models("normal",resume,identity:"replacement"),
                folder,null,default);
            var capped=await CausalReading.PrepareAsync(baseline,source,Models("normal",resume,identity:"other"),
                folder,null,default);
            Check.That(resume.Count==1 && changed.Routing is {Calls:2} &&
                capped.Routing is {Calls:2,Interventions:[{Confirmed:0}]} &&
                capped.Causality!.Perspectives.Single().Findings.Any(f=>f.Decision=="disputed"),
                "changing a specialist invalidates its cached approval without resetting the book limit");
            var saved=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(draft,StudioModelCalls.Options),
                StudioModelCalls.Options)!;
            var approved=await ContinuationChecks.ExploreAsync(saved,source,folder);
            Check.That(approved.Histories!.Paths.Single().Chapter==1 &&
                !JsonSerializer.Serialize(EditionCompiler.Rehearse(approved,source,[actor]).Book).Contains("PRIVATE"),
                "a corroborated decision reaches the planner and all reasons remain in Studio");
            foreach (var mode in new[]{"complete","veto","unseen","missing","invalid","timeout","rival","unrelated","budget"})
            {
                var expert=new Reader("expert",mode);
                var result=await CausalReading.PrepareAsync(baseline,source,
                    Models(mode,expert,mode=="budget"?0.01m:0.1m),Path.Combine(folder,mode),null,default);
                var item=result.Causality!.Perspectives.Single().Findings.Single(f=>f.From==1);
                var expected=mode is "complete" or "veto" or "unseen" or "budget" ? 0 : 1;
                Check.That(expert.Count==expected && result.Routing!.Calls==expected &&
                    (item.Decision=="supported")==(mode is "complete" or "missing") &&
                    CausalReading.Valid(result,source),"protected adaptive assessment for "+mode);
            }
            var split=ContinuationChecks.CausalBase(twoEvents:true);
            foreach (var mode in new[]{"quote","overlap","no-events","bad-quote"})
            {
                var reader=new Reader("expert",mode);
                var report=await CausalReading.PrepareAsync(split.Draft,split.Source,Models(mode,reader),
                    Path.Combine(folder,mode),null,default);
                var perspective=report.Causality!.Perspectives.Single();
                var pairs=perspective.Findings.Where(f=>f.To==3).ToArray();
                Check.That(reader.Count==(mode is "overlap" or "no-events" ? 0 : 1) &&
                    pairs.Length==2 && pairs.All(f=>mode=="quote" ? f.Decision=="supported" && f.EffectQuote!=null :
                        f.Decision=="conflict") && !CausalReading.Reviews(report).Any(r=>r.Later==perspective.Passages[2].Evidence) &&
                    CausalReading.Valid(report,split.Source),"a quote repair needs two different original outcomes: "+mode);
            }
            var extended=source with { Chapters=Enumerable.Repeat(source.Chapters[0],40).ToArray() };
            var model=Models("normal",resume);
            var large=await EditorialOrchestration.Create(model,baseline,extended,folder,null)!.AttachAsync(baseline,default);
            Check.That(large.Routing is { Complexity:"Extensive", CallLimit:6,MaximumUsd:0.1m },
                "complexity can increase the bounded number of consultations within a fixed money limit");
            await FutureGenerationChecks.SpecialistAsync(folder);
            Console.WriteLine("Passed adaptive literary review, blind corroboration, hard vetoes, price limits and cached decisions.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Reader(string role,string mode) : IStoryProvider
    {
        public int Count;
        public bool Enabled=>true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Count++;
            var source=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            bool separate=mode is "quote" or "overlap" or "no-events" or "bad-quote";
            if (prompt.StartsWith("NUMA_CAUSE_EVENTS",StringComparison.Ordinal))
            {
                Check.That(role!="expert" || !source.Contains("PRIVATE"),"a citation check receives only source text");
                if (mode=="no-events") return Reply(new {events=Array.Empty<object>()});
                string second=mode=="overlap" ? "dispatch boat turn east" :
                    role=="expert" && mode=="quote" ? "Tavi saw the striped glass crack." : "An invented quotation.";
                return Reply(new { events=new[]{new {from=1,to=3,quote="Tavi watched the dispatch boat turn east at the signal."},
                    new {from=2,to=3,quote=second}} });
            }
            if (role=="expert")
            {
                Check.That(!source.Contains("PRIVATE") && !source.Contains("previous") &&
                    task==StoryTask.Reasoning && maxTokens<=1800 && source.Contains("eastern beacon"),
                    "specialists see the original evidence without editorial answers");
                if (mode=="invalid") return Reply(new { typo=1 });
                if (mode=="timeout") throw new TimeoutException();
            }
            if (prompt.StartsWith("NUMA_CAUSE_TEST",StringComparison.Ordinal))
            {
                object Test(int from,int to)=>new {from,to,direct=true,necessary=mode!="veto" || from!=1,
                    mechanism="PRIVATE a signal determines the direction.",alternative="PRIVATE an independent signal."};
                List<object> tests=[];
                if (mode!="missing" || role=="expert") tests.Add(Test(1,3));
                if (separate) tests.Add(Test(2,3));
                if (role!="expert") tests.Add(Test(3,4));
                return Reply(new { observed=Enumerable.Range(mode=="unseen"?2:1,mode=="unseen"?5:6),tests });
            }
            static object Link(int from,int to,string reason) => new { from,to,reason };
            if (role=="expert")
            {
                Check.That(prompt.StartsWith("NUMA_SPECIALIST_READING",StringComparison.Ordinal) &&
                    !source.Contains("candidates"),"the third reader is not led to a proposed answer");
                List<object> suggestions=[Link(mode=="unrelated"?2:1,3,Independent)];
                if (mode=="rival") suggestions.Add(Link(2,3,"A different causal link."));
                return Reply(new { links=suggestions });
            }
            List<object> links=[Link(3,4,"PRIVATE downstream reference.")];
            if (separate) links.Add(Link(2,3,"PRIVATE glass."));
            if (role=="first" || mode is "complete" or "missing" || separate)
                links.Add(Link(1,3,"PRIVATE earlier cause."));
            return Reply(new { links });
        }
        private static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(
            JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
