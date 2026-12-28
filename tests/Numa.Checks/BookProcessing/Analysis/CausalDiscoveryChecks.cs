using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class CausalDiscoveryChecks
{
    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,baseline,actor)=ContinuationChecks.CausalBase();
        var primary=new Reader("rival","first");
        var critic=new Reader("rival","critic");
        var draft=await CausalReading.PrepareAsync(baseline,source,new EditorialModels(primary,critic),
            folder,null,default,discover:true);
        var reading=draft.Causality!.Perspectives.Single();
        Check.That(primary.Calls==2 && critic.Calls==4 && reading.Discovery is { Proposed:1,Confirmed:1 } &&
            reading.Findings.Any(f=>f.Rebuttal?.ChosenFrom==3 && f.From==2 && f.Decision=="unsupported") &&
            reading.Findings.Any(f=>f.Discovery?.CauseQuote==Action && f.To==4 && f.Decision=="supported") &&
            CausalReading.Valid(draft,source),"a fresh nomination, blind trace and explicit comparison recover an overlooked cause");
        return (source,draft,actor);
    }

    private const string Action="the dispatch boat turn east";
    private const string Result="the eastern arrival in the station log";
    private const string Private="PRIVATE independent proposal";
    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-discovery-");
        try
        {
            var folder=temp.FullName;
            var (source,draft,actor)=await PrepareAsync(folder);
            var baseline=ContinuationChecks.CausalBase().Draft;
            var cached=await CausalReading.PrepareAsync(baseline,source,StudioModelCalls.CacheOnly,folder,null,default,discover:true);
            Check.That(cached.Causality?.Fingerprint==draft.Causality!.Fingerprint,
                "discovery, confirmation and comparison resume offline");
            var restored=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(draft,StudioModelCalls.Options),
                StudioModelCalls.Options)!;
            var story=await ContinuationChecks.ExploreAsync(restored,source,folder);
            var path=story.Histories!.Paths.Single();
            var package=EditionCompiler.Rehearse(story,source,[actor]);
            Check.That(EditionCompiler.Check(story,source,[actor]).Count==0 && path.Dependencies.Count==1 &&
                AlternativeHistories.PlanChapters(story,source,path).Single(s=>s.Chapter==4).Treatment=="replace" &&
                !JsonSerializer.Serialize(package.Book).Contains("PRIVATE") &&
                (await EditionPlaytest.RunAsync(package,story,source:source)).Histories is { Verified:1 },
                "the planner can use the missing link without disclosing any private argument");
            foreach (var mode in new[]{"empty","mixed","unseen","wrong","invented","double","veto","decline",
                "duplicate","protected","unsettled","malformed","specialist"})
            {
                var primary=new Reader(mode,"first");
                var extra=new Reader(mode,"specialist");
                var model=new EditorialModels(primary,new Reader(mode,"critic"))
                {
                    Specialist=mode=="specialist"? new(extra,"independent",0.1m,0.02m,StoryTask.Reasoning):null
                };
                var result=await CausalReading.PrepareAsync(baseline,source,model,
                    Path.Combine(folder,mode),null,default,discover:true);
                var view=result.Causality!.Perspectives.Single();
                var valid=mode is "empty" or "mixed" or "specialist";
                Check.That(view.Findings.Any(f=>f.Decision=="supported" && f.Discovery!=null)==valid &&
                    CausalReading.Valid(result,source) && (mode!="specialist" || extra.Calls==1 && primary.Calls==1) &&
                    (mode!="unsettled" || view.Findings.Any(f=>f.From==2 && f.Decision=="disputed")) &&
                    (mode!="protected" || view.Findings.Any(f=>f.From==3 && f.Decision=="unsupported")),
                    "proof of a new relationship is independently checked for "+mode);
            }
            await Check.ThrowsAsync<OperationCanceledException>(()=>CausalReading.PrepareAsync(baseline,source,
                StudioModelCalls.CacheOnly,folder,null,new(true),discover:true),"a cancelled discovery never opens the cache");
            Console.WriteLine("Passed autonomous discovery, blind verification, rival explanations, abstention and playable downstream change.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Reader(string mode,string role) : IStoryProvider
    {
        public bool Enabled=>true;
        public int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            static object Link(int from,int to,string reason) => new { from,to,reason };
            Check.That(task==StoryTask.Reasoning && maxTokens<=2400,"all readings use bounded reasoning");
            if (prompt.StartsWith("NUMA_CAUSE_FORWARD") || prompt.StartsWith("NUMA_CAUSE_BACKWARD"))
            {
                List<object> links=[];
                if (mode!="empty") links.Add(Link(1,3,"Earlier reason."));
                if (mode=="protected") links.Add(Link(3,4,"Rejected reason."));
                if (role=="first" && mode is "rival" or "unsettled" or "specialist")
                    links.Add(Link(2,4,"Rival explanation."));
                return Reply(new { links });
            }
            if (prompt.StartsWith("NUMA_CAUSE_TEST"))
            {
                object Test(int from,int to)=>new { from,to,direct=true,necessary=mode!="protected" || from!=3,
                    mechanism="Earlier explanation.",alternative="Other possibility." };
                List<object> tests=[Test(1,3)];
                if (mode is "rival" or "unsettled" or "specialist") tests.Add(Test(2,4));
                if (mode=="protected") tests.Add(Test(3,4));
                return Reply(new { observed=Enumerable.Range(1,6),tests });
            }
            Check.That(!json.ToString().Contains("Earlier reason.") && !json.ToString().Contains(Private) &&
                !json.ToString().Contains("Earlier explanation."),"no prior conclusions supplied to fresh readers");
            if (prompt.StartsWith("NUMA_GAP_DISCOVERY") || prompt.StartsWith("NUMA_SPECIALIST_READING"))
            {
                Check.That(role==(mode=="specialist"?"specialist":"first"),"a specialist nomination needs no other discovery request");
                List<object> links=[Link(3,4,Private)];
                if (mode=="mixed") links.Add(Link(1,3,"Previously accepted."));
                if (mode=="duplicate") links.Add(links[0]);
                if (mode=="decline") links.Clear();
                return Reply(new { links });
            }
            if (prompt.StartsWith("NUMA_GAP_CONFIRM"))
            {
                Check.That(role=="critic" && json.GetProperty("targets").GetArrayLength()==1 &&
                    json.GetProperty("targets")[0].GetInt32()==4 && !json.TryGetProperty("from",out _),
                    "the independent reviewer receives only the target and original evidence");
                if (mode=="malformed") return Reply(new { invalid=true });
                object row=new {from=mode=="wrong"?2:3,to=4,causeQuote=mode=="invented"?"An invented event.":Action,
                    resultQuote=Result,direct=true,necessary=mode!="veto",experienced=mode!="unseen",
                    mechanism="The entry required a boat.",alternative="The watch might be routine."};
                return Reply(new { tests=mode=="double" ? new[]{row,row} : new[]{row} });
            }
            Check.That(prompt.StartsWith("NUMA_GAP_RIVALS") && role=="critic","separate challenge of the competing cause");
            if (mode=="unsettled") return Reply(new { decisions=Array.Empty<object>() });
            return Reply(new { decisions=new[]{new {to=4,chosenFrom=3,rejectedFrom=2,evidence=Result,
                reason="The stripe alone cannot account for this arrival."}} });
        }

        private static Task<JsonElement?> Reply(object answer) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer,JsonSerializerOptions.Web));
    }
}
