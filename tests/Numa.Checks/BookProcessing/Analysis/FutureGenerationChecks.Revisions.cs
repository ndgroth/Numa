using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static partial class FutureGenerationChecks
{
    private const string Corrected="Tavi could see a pale circle in the glass above the empty page.";

    private static async Task CheckRevisionsAsync(StudioDraft draft,ImportedBook source,string actor,string folder)
    {
        foreach (var (test,writes,reviews,retain) in new[]
        {
            ("repair",2,2,true), ("invalid-shape",2,1,true), ("without-bridge",2,2,true),
            ("second-veto",2,2,false), ("declined",2,1,false), ("unreadable-verdict",1,1,false),
            ("editorial-copy",2,1,false), ("cosmetic",2,1,false), ("same-ending",2,1,false),
            ("same-replacement",2,1,false)
        })
        {
            var directory=Path.Combine(folder,test);
            var writer=new RevisionProvider(test,false);
            var critic=new RevisionProvider(test,true);
            var model=new EditorialModels(writer,critic);
            var updated=await AlternativeHistories.DevelopAsync(draft,source,[actor],model,directory,null,default);
            var future=updated.Histories!.Paths.Single().Future;
            Check.That(writer.Count==writes && critic.Count==reviews &&
                (retain ? future!=null && future.Encounters[0].Passage==Corrected &&
                    (future.Return==null)==(test=="without-bridge") : updated==draft),
                $"the original survives unless a single corrected future receives fresh approval ({test})");
            if (retain)
            {
                var cache=await AlternativeHistories.DevelopAsync(draft,source,[actor],StudioModelCalls.CacheOnly,
                    directory,null,default);
                Check.That(cache.Histories!.Paths.Single().Future?.Fingerprint==future!.Fingerprint,
                    "the approved revision can be recovered offline, including after an invalid reply");
                Check.That(await AlternativeHistories.DevelopAsync(updated,source,[actor],model,directory,null,default)==updated &&
                    writer.Count==writes && critic.Count==reviews,"an approved path requires no new generation");
            }
        }
        using var stop=new CancellationTokenSource();
        var author=new RevisionProvider("cancel",false);
        var reviewer=new RevisionProvider("cancel",true,stop);
        await Check.ThrowsAsync<OperationCanceledException>(()=>AlternativeHistories.DevelopAsync(draft,source,[actor],
            new EditorialModels(author,reviewer),Path.Combine(folder,"cancel"),null,stop.Token),
            "cancellation after review stops the revision");
        Check.That(author.Count==1 && reviewer.Count==1,"a cancelled revision costs no additional requests");
        Console.WriteLine("Passed a single future revision, blind re-review, privacy, refusal, cancellation and offline replay.");
    }

    internal static async Task SpecialistAsync(string root)
    {
        var (source,draft,actor)=await ContinuationChecks.FutureBaseAsync(Path.Combine(root,"fiction"));
        foreach (var mode in new[]{"repair","budget","second-veto","invalid-shape","empty-provider"})
        {
            var writer=new RevisionProvider(mode,false);
            var critic=new RevisionProvider(mode,true);
            var expert=new RevisionProvider(mode=="invalid-shape"?"specialist-invalid":"specialist",false);
            var models=new EditorialModels(writer,critic)
            {
                Specialist=new(expert,"revision",mode=="budget"?0.01m:0.1m,0.04m,StoryTask.Prose)
            };
            var directory=Path.Combine(root,"fiction",mode);
            var edited=await AlternativeHistories.DevelopAsync(draft,source,[actor],models,directory,null,default);
            if (mode=="empty-provider")
            {
                Check.That(writer.Count==1 && expert.Count==0 && critic.Count==0 &&
                    edited.Histories!.Paths.Single().Future==null,"no redirection after a provider returns no answer");
                continue;
            }
            Check.That(writer.Count+expert.Count==2 && expert.Count==(mode=="budget"?0:1) &&
                critic.Count==(mode=="invalid-shape"?1:2) &&
                edited.Routing!.Calls==expert.Count &&
                (edited.Histories!.Paths.Single().Future!=null)==(mode!="second-veto"),
                "a specialist can take the one correction, with the original budget and a fresh review for "+mode);
        }
    }

    private sealed class RevisionProvider(string test,bool reviewer,CancellationTokenSource? stop=null) : IStoryProvider
    {
        public bool Enabled=>true;
        public int Count { get; private set; }

        public async Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,
            CancellationToken token=default)
        {
            Count++;
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(Count<=2 && task==(reviewer ? StoryTask.Reasoning : StoryTask.Prose) &&
                maxTokens<=(reviewer ? 540 : 3300) && !json.ToString().Contains("PRIVATE editorial cause") &&
                !json.ToString().Contains("PRIVATE bad field"),"separate reviewers, bounded calls and sanitized inputs");
            if (reviewer)
            {
                bool revised=Count==2 || test=="invalid-shape";
                Check.That(prompt.StartsWith("NUMA_CHANGED_FUTURE_REVIEW",StringComparison.Ordinal) &&
                    json.GetProperty("input").GetProperty("sections").GetArrayLength()==2 &&
                    json.GetProperty("remaining").GetArrayLength()==1 &&
                    !json.TryGetProperty("corrections",out _) && !json.TryGetProperty("previous",out _) &&
                    (json.GetProperty("idea").GetProperty("scenes")[0].GetProperty("passage").GetString()==Corrected)==revised,
                    "the critic checks the actual candidate, original evidence and full proposed return without prior advice");
                if (test=="unreadable-verdict") return JsonSerializer.SerializeToElement(new { caused=false });
                stop?.Cancel();
                return JsonSerializer.SerializeToElement(new { caused=true,independent=true,chronology=true,
                    viewpoint=test!="second-veto" || !revised,responsive=revised,distinctEnding=revised,
                    safeReturn=test!="without-bridge" || !revised });
            }
            bool revision=prompt.StartsWith("NUMA_CHANGED_FUTURE_REVISION",StringComparison.Ordinal);
            Check.That((Count==2 || test is "specialist" or "specialist-invalid")==revision,"the second writing request must be a focused revision");
            if (test=="empty-provider") return null;
            if (!revision && test=="invalid-shape") return JsonSerializer.SerializeToElement(
                new Dictionary<string,string> { ["PRIVATE bad field"]="uncited material" });
            if (revision)
            {
                var instructions=json.GetProperty("corrections");
                var earlier=json.GetProperty("previous");
                Check.That(!json.ToString().Contains("Private explanation") &&
                    (test is "invalid-shape" or "specialist-invalid" ? earlier.ValueKind==JsonValueKind.Null && instructions.GetArrayLength()>0 :
                        earlier.GetProperty("scenes").GetArrayLength()==2 && instructions.GetArrayLength()==2 &&
                        instructions.ToString().Contains("pursuit") && instructions.ToString().Contains("ending")),
                    "repairs receive only relevant controlled advice and no private bridge reason or malformed text");
                if (test=="declined") return JsonSerializer.SerializeToElement(new { future=(object?)null });
            }
            var response=await new Writer().AskAsync(task,prompt,input,maxTokens,token);
            if (!revision) return response;
            var result=JsonNode.Parse(response!.Value.GetRawText())!;
            var future=result["future"]!;
            if (test is not ("cosmetic" or "same-replacement"))
                future["scenes"]![0]!["passage"]=test=="editorial-copy"
                    ? Corrected+" "+json.GetProperty("corrections")[0].GetString() : Corrected;
            if (test is not ("cosmetic" or "same-ending"))
                future["ending"]!["passage"]="A dash, still wet, ran across the space for a name.";
            future["ending"]!["title"]="Nightfall";
            return JsonSerializer.SerializeToElement(result);
        }
    }
}
