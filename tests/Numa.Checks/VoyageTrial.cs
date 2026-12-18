using Numa.Core;
using Numa.Web.Services;
using Numa.BookStudio;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;

namespace Numa.Checks;

internal static class VoyageTrial
{
    private sealed record Step(int Turn,string Language,int Choice,string Action,int[] Totals,bool? Milestone);
    private sealed record Outcome(string Language,string Ending,int Turns,int Milestones,int Restocks,int Reloads,LongRunReport Evaluation);
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){WriteIndented=true};

    internal static async Task<int> RunAsync(string directory,decimal budget,bool replay=false)
    {
        if(budget is <0 or >.79m || Directory.Exists(directory)!=replay)
            throw new InvalidDataException("Choose a fresh output directory for a trial, or a completed directory for offline replay.");
        bool live=budget>0;
        var editions=new[]{VoyageStory.Edition(false),VoyageStory.Edition(true)};
        var (config,settings)=await StoryPilot.ConfigurationAsync(live,false);
        Directory.CreateDirectory(directory);
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(40));
        using var transport=new PilotTransport(directory,budget,longTrial:true);
        using var http=transport.CreateClient("text");
        var client=new OpenRouterClient(http,config,settings,NullLogger<OpenRouterClient>.Instance);
        const string instruction="""
            Play one turn of this interactive story. Maximize the current objective by its deadline,
            conserving stores. Job costs are shown in parentheses. A restock takes one turn.
            Pick one available choice by 1-based position. Return only {"pick":2} with your chosen number.
            """;
        var outcomes=new List<Outcome>();
        var decisions=new List<Step>();
        var journal=Path.Combine(directory,"moves.jsonl");
        var saved=replay?File.ReadAllLines(journal).Select(s=>JsonSerializer.Deserialize<Step>(s,Json)!).ToArray():[];
        int invalid=0;
        async Task WriteReport(string status)
        {
            if(replay)return;
            var report=new {version=1,status,live,budget,turns=decisions.Count,invalid,results=outcomes,
                calls=transport.Receipts.Count,cost=transport.Receipts.Sum(r=>r.Cost),
                unsettled=transport.Receipts.Count(r=>r.Cost==null),reservedOrPaid=transport.Committed};
            await File.WriteAllTextAsync(Path.Combine(directory,"summary.json"),JsonSerializer.Serialize(report,Json));
        }
        try
        {
            foreach(var edition in editions)
            {
                bool fr=edition.Book.Id=="crue";
                var language=fr?"fr":"en";
                var run=PreviewNavigation.Open(edition,StoryEngine.Start(edition.Book));
                var evaluation=new LongRunEvaluation(edition.Book);
                evaluation.Observe(run);
                int hits=0,reloads=0,restocks=0;
                for(int turn=1;turn<=VoyageStory.Shifts+1;turn++)
                {
                    limit.Token.ThrowIfCancellationRequested();
                    var scene=edition.Scene(run.State.SceneId);
                    var menu=run.Moments[^1].Menu!;
                    int pick;
                    if(replay)pick=saved[decisions.Count].Choice;
                    else if(live)
                    {
                        var input=new {turn,goal=VoyageStory.Goal(fr,turn),scene=scene.Passage,
                            current=Situations.Visible(edition.Book,scene,run.State),
                            choices=menu.Select(c=>c.Label).ToArray()};
                        while(true)
                        {
                            if(transport.Committed+.058m>budget || transport.Receipts.Count>=230 || invalid>=10)
                            {
                                await WriteReport("budget or invalid-response stop");
                                return 2;
                            }
                            var response=await client.AskAsync(StoryTask.Reasoning,instruction,input,192,limit.Token);
                            if(transport.Receipts.Any(r=>r.Cost==null))throw new InvalidDataException("Unreconciled request. Stopping.");
                            if(response is {ValueKind:JsonValueKind.Object} obj && obj.EnumerateObject().Count()==1 &&
                                obj.TryGetProperty("pick",out var value) && value.ValueKind==JsonValueKind.Number &&
                                value.TryGetInt32(out pick) && pick>=1 && pick<=menu.Count)break;
                            invalid++;
                        }
                    }
                    else
                    {
                        var a=VoyageStory.Resources(run.State);
                        var targets=turn<=32?new[]{14,0,5}:turn<=67?[14,19,12]:new[]{24,25,20};
                        string[] ids=["piers","families","shelters"];
                        var rank=ids.Index().Where(p=>menu.Any(c=>c.Id==p.Item)).OrderByDescending(p=>targets[p.Index]-a[p.Index+1]);
                        var chosen=turn>VoyageStory.Shifts ? menu.FirstOrDefault(c=>c.Id=="network")?.Id ?? "close" :
                            rank.Select(p=>p.Item).FirstOrDefault() ?? "stores";
                        pick=menu.FindIndex(c=>c.Id==chosen)+1;
                    }
                    if(pick<1 || pick>menu.Count)throw new InvalidDataException("Unknown choice.");
                    var id=menu[pick-1].Id;
                    var before=run.State;
                    run=await PreviewNavigation.AdvanceAsync(edition,run,id,null,()=>null);
                    if(run.State.Revision!=turn || before.Revision!=turn-1 || run.State.Turns[^1].ActionId!=id)
                        throw new InvalidDataException("Incorrect commit.");
                    if(id=="stores")restocks++;
                    evaluation.Observe(run);
                    if(evaluation.Conflict!=null)throw new InvalidDataException("Continuity failure.");
                    var totals=VoyageStory.Resources(run.State);
                    if(totals.Any(t=>t<0) || totals[0]>6)throw new InvalidDataException("Invalid balance.");
                    bool? met=turn is 32 or 67 or 104 ? VoyageStory.Met(run.State,turn):null;
                    if(met==true)hits++;
                    var step=new Step(turn,language,pick,id,totals,met);
                    if(replay)
                    {
                        if(JsonSerializer.Serialize(saved[decisions.Count])!=JsonSerializer.Serialize(step))
                            throw new InvalidDataException("Changed result on replay.");
                    }
                    else await File.AppendAllTextAsync(journal,JsonSerializer.Serialize(step,JsonSerializerOptions.Web)+"\n");
                    decisions.Add(step);
                    if(turn%13==0)
                    {
                        run=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
                        reloads++;
                        await WriteReport("running");
                    }
                }
                Check.That(edition.Scene(run.State.SceneId).Ending && (run.State.SceneId!="network-end" || VoyageStory.Met(run.State,104)),
                    "a final route needs its actual prerequisites");
                outcomes.Add(new(language,run.State.SceneId,run.State.Revision,hits,restocks,reloads,evaluation.Report()));
                Console.WriteLine($"{language} · {run.State.Revision} decisions · {hits}/3 deadlines · {run.State.SceneId}");
            }
            if(replay && saved.Length!=decisions.Count)throw new InvalidDataException("Unconsumed replay commands.");
            await WriteReport("complete");
            return 0;
        }
        catch
        {
            await WriteReport("interrupted");
            throw;
        }
    }
}
