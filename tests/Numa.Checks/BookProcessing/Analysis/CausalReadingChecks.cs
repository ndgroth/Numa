using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class CausalReadingChecks
{
    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=ContinuationChecks.CausalBase();
        var writer=new Provider(false);
        var critic=new Provider(true);
        var reviewed=await CausalReading.PrepareAsync(draft,source,new EditorialModels(writer,critic),folder,null,default);
        Check.That(writer.Calls==1 && critic.Calls==2 && CausalReading.Valid(reviewed,source) &&
            reviewed.Causality?.Perspectives.Single().Findings.Count(f=>f.Decision=="supported")==2,
            "two independent readings and a blind challenge establish a chain without any supplied analysis");
        return (source,reviewed,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-causal-");
        try
        {
            var folder=temp.FullName;
            var (source,draft,actor)=await PrepareAsync(folder);
            var baseline=ContinuationChecks.CausalBase().Draft;
            var study=draft.Causality!;
            var view=study.Perspectives.Single();
            Check.That(view.Findings.Any(f=>f.Decision=="disputed") &&
                view.Findings.Any(f=>f.Decision=="unsupported") && draft.Threads.Count==0 &&
                draft.Literary!.Reviews.Count==0 && draft.Literary.Observations.Count==0,
                "disputed and rejected interpretations stay separate from the manuscript and all public threads");
            var cached=await CausalReading.PrepareAsync(baseline,source,StudioModelCalls.CacheOnly,folder,null,default);
            Check.That(cached.Causality?.Fingerprint==study.Fingerprint,"both readings and the challenge resume offline");
            var saved=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(draft,StudioModelCalls.Options),
                StudioModelCalls.Options)!;
            var story=await ContinuationChecks.ExploreAsync(saved,source,folder);
            var path=story.Histories!.Paths.Single();
            var plan=AlternativeHistories.PlanChapters(story,source,path);
            Check.That(path.Chapter==1 && path.LaterChapter==3 && plan.Single(p=>p.Chapter==4).Treatment=="replace" &&
                plan.Single(p=>p.Chapter==5).Treatment=="preserve" && plan.Single(p=>p.Chapter==6).Treatment=="unknown" &&
                EditionCompiler.Check(story,source,[actor]).Count==0,
                "only checked causal links authorize replacement, disputed encounters cannot be silently preserved");
            var package=EditionCompiler.Rehearse(story,source,[actor]);
            Check.That(!JsonSerializer.Serialize(package.Book).Contains("PRIVATE") &&
                (await EditionPlaytest.RunAsync(package,story,source:source)).Histories is { Verified:1 },
                "the proposed intervention plays and no private rationale ships with it");
            var tampered=draft with { Causality=study with { Perspectives=[view with { Findings=[] }] } };
            Check.That(EditionCompiler.Check(tampered,source,[actor]).Count>0,"edited interpretations need fresh review");
            var old=study with { Version=1,Fingerprint="" };
            Check.That(CausalReading.Valid(draft with { Causality=old with { Fingerprint=ManuscriptCast.Hash(old) } },source),
                "a complete earlier causal reading remains valid without invented attributions");
            await CheckContextsAsync(baseline,source,actor,folder);
            var separate=await CausalReading.PrepareAsync(baseline,source,
                new EditorialModels(new Provider(false,"separate"),new Provider(true,"separate")),
                Path.Combine(folder,"separate"),null,default);
            Check.That(CausalReading.Valid(separate,source) &&
                separate.Causality!.Perspectives.Single().Findings.Count(f=>f.EffectQuote!=null && f.Decision=="supported")==2 &&
                !CausalReading.Reviews(separate).Any(),"separate outcomes are private and cannot erase the whole passage");
            foreach (var mode in new[]{"missing","duplicate","unseen","rival","empty","repeated","invalid"})
            {
                var response=await CausalReading.PrepareAsync(baseline,source,
                    new EditorialModels(new Provider(false,mode),new Provider(true,mode)),Path.Combine(folder,mode),null,default);
                Check.That(CausalReading.Valid(response,source) && !CausalReading.Reviews(response).Any(r=>r.Earlier==path.Earlier),
                    "no unsupported attribution after "+mode);
            }
            var sparse=baseline with { Scenes=baseline.Scenes.Where(s=>s.Viewpoint!=actor || s.Chapter!=3).ToList() };
            foreach (var mode in new[]{"recover","refuse","malformed"})
            {
                var critic=new Provider(true,mode);
                var expanded=await CausalReading.PrepareAsync(sparse,source,
                    new EditorialModels(new Provider(false),critic),Path.Combine(folder,mode),null,default,recoverMissing:true);
                bool accepted=mode=="recover";
                Check.That(CausalReading.Valid(expanded,source) && critic.Calls==3 &&
                    expanded.Scenes.Count==sparse.Scenes.Count+(accepted?1:0) &&
                    CausalReading.Reviews(expanded).Count()==(accepted?2:0) &&
                    sparse.Scenes.All(expanded.Scenes.Contains),
                    "a fresh role needs separate approval before an unbound passage can authorize a history ("+mode+")");
                if (!accepted) continue;
                var restored=await ContinuationChecks.ExploreAsync(expanded,source,folder);
                var played=await EditionPlaytest.RunAsync(EditionCompiler.Rehearse(restored,source,[actor]),restored,source:source);
                Check.That(played.Histories is { Verified:1 },"the independently restored event is playable");
            }
            await Check.ThrowsAsync<OperationCanceledException>(()=>CausalReading.PrepareAsync(baseline,source,
                StudioModelCalls.CacheOnly,folder,null,new(true)),"cancel before any reads");
            Console.WriteLine("Passed independent causal discovery, source constraints, competing explanations and private history planning.");
        }
        finally { temp.Delete(true); }
    }

    private static async Task CheckContextsAsync(StudioDraft baseline,ImportedBook source,string actor,string folder)
    {
        async Task<StudioDraft> Read(string mode) => await CausalReading.PrepareAsync(baseline,source,
            new EditorialModels(new Provider(false,mode),new Provider(true,mode)),Path.Combine(folder,mode),null,default);
        var detailed=await Read("details");
        var findings=detailed.Causality!.Perspectives.Single().Findings;
        Check.That(CausalReading.Valid(detailed,source) &&
            findings.Single(f=>f.To==3) is { Decision:"supported",Context.People:[{ Role:"witness" }] } &&
            findings.Single(f=>f.To==5) is { Decision:"conditional",Context.Relation:"contributor" },
            "a cited witness is distinct from a possible contributor");
        var route=await ContinuationChecks.ExploreAsync(detailed,source,folder);
        var path=route.Histories!.Paths.Single();
        Check.That(AlternativeHistories.PlanChapters(route,source,path).Single(p=>p.Chapter==5).Treatment=="unknown" &&
            !JsonSerializer.Serialize(EditionCompiler.Rehearse(route,source,[actor]).Book)
                .Contains("PRIVATE specific causal mechanism",StringComparison.Ordinal),
            "a possible contributor cannot authorize a replacement or be treated as independent");
        foreach (var mode in new[]{"misquote","reverse","reported","inconsistent"})
        {
            var withheld=await Read(mode);
            Check.That(CausalReading.Valid(withheld,source) &&
                withheld.Causality!.Perspectives.Single().Findings.Single(f=>f.To==3).Decision=="unverified" &&
                !CausalReading.Reviews(withheld).Any(r=>r.Later==path.Later),
                "a conflicting causal context cannot alter the book ("+mode+")");
        }
        var longer=source with { Chapters=source.Chapters.Select(c=>c.Number!=3 ? c : c with
        {
            Paragraphs=[c.Paragraphs.Single() with { Text=c.Paragraphs.Single().Text+" "+new string('X',250)+"." }]
        }).ToArray() };
        longer=longer with { Sha256=ManuscriptCast.Hash(longer.Chapters) };
        var sparse=baseline with { Scenes=baseline.Scenes.Where(s=>s.Viewpoint!=actor || s.Chapter!=3).ToList(),
            Literary=baseline.Literary! with { SourceHash=longer.Sha256,
                Characters=longer.Chapters.SelectMany(c=>c.Paragraphs).Sum(p=>(long)p.Text.Length) } };
        var reviewed=await CausalReading.PrepareAsync(sparse,longer,new EditorialModels(new Provider(false),new Provider(true)),
            Path.Combine(folder,"longer"),null,default,recoverMissing:true);
        Check.That(CausalReading.Valid(reviewed,longer) &&
            reviewed.Causality!.Perspectives.Single().Passages.Single(p=>p.Chapter==3) is { Order:null } passage &&
            passage.Evidence==path.Later && !CausalReading.Reviews(reviewed).Any(),
            "a long paragraph supplies an exact sentence for private review without granting a scene");
    }

    private sealed class Provider(bool reviewer,string mode="") : IStoryProvider
    {
        public bool Enabled=>true;
        internal int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var json=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            if (instruction.StartsWith("NUMA_CAUSE_EVENTS",StringComparison.Ordinal))
            {
                Check.That(reviewer,"a separate reviewer tests competing explanations");
                return Reply(new { events=new[] { new {from=1,to=3,quote="Tavi watched the dispatch boat"},
                    new {from=2,to=3,quote=mode=="separate"?"turn east at the signal":"the dispatch boat turn east"} } });
            }
            if (instruction.StartsWith("NUMA_CAUSE_ATTRIBUTION",StringComparison.Ordinal))
            {
                Check.That(reviewer && !json.Contains("PRIVATE") && !json.Contains("weather book"),
                    "only the unsupported local excerpt is checked for direct access");
                return Reply(new { passages=new[]{new { index=mode=="malformed"?2:3,present=true,
                    direct=true,complete=mode!="refuse",unambiguous=true }} });
            }
            var audit=instruction.StartsWith("NUMA_CAUSE_TEST",StringComparison.Ordinal);
            Check.That(reviewer==!instruction.StartsWith("NUMA_CAUSE_FORWARD",StringComparison.Ordinal) &&
                (audit || !json.Contains("PRIVATE")) && task==StoryTask.Reasoning && maxTokens<=2400,
                "readers see source only, configured critic assesses proposed links");
            static object Link(int from,int to,string reason) => new { from,to,reason };
            if (mode=="empty") return Reply(new { links=Array.Empty<object>() });
            if (mode=="invalid") return Reply(new { wrong=true });
            if (!audit)
            {
                var links=new List<object> { Link(1,3,reviewer?"PRIVATE dependence.":"PRIVATE trigger."),
                    Link(3,4,"PRIVATE arrival."),Link(1,5,"PRIVATE rhythm.") };
                if (!reviewer) links.Add(Link(3,6,"PRIVATE schedule."));
                if (mode=="missing" && reviewer) links.RemoveAt(0);
                if (mode=="duplicate") links.Add(links[0]);
                if (mode is "rival" or "separate") links.Add(Link(2,3,"PRIVATE rival cause."));
                return Reply(new { links });
            }
            object Test(int from,int to)
            {
                CausalContext? context=null;
                if (to==3 && mode is "details" or "misquote" or "reverse" or "reported" or "inconsistent")
                    context=new(mode=="inconsistent" ? "contributor" : "necessary",mode=="reverse" ? "after" : "before",
                        "Tavi looked at the switch","turn east at the signal",
                        [new(3,"Tavi",mode=="reported" ? "informed" : "witness",
                            mode=="misquote" ? "Tavi never looked up" : "Tavi watched the dispatch boat")]);
                if (to==5 && mode=="details")
                    context=new("contributor","before","Tavi looked at the switch","Tavi heard the evening bell",[]);
                return new { from,to,direct=true,necessary=to!=5,context,
                    mechanism="PRIVATE specific causal mechanism.",alternative="PRIVATE independent possibility." };
            }
            var tests=new List<object> { Test(1,3),Test(3,4),Test(1,5),Test(3,6) };
            if (mode is "rival" or "separate") tests.Add(Test(2,3));
            if (mode=="repeated") tests.Add(Test(1,3));
            return Reply(new { observed=Enumerable.Range(mode=="unseen"?2:1,mode=="unseen"?5:6),tests });
        }
        private static Task<JsonElement?> Reply(object answer)=>Task.FromResult<JsonElement?>(
            JsonSerializer.SerializeToElement(answer,JsonSerializerOptions.Web));
    }
}
