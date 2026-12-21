using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AutonomousTrial
{
    internal sealed record View(string Goal,string Language,string Passage,string[] Recent,string? Feedback,string[] Choices);
    internal sealed record Move(int Attempt,string Input,string Status,string? Committed,string[] Offered);
    internal sealed record Result(string Language,string Goal,string Ending,bool Succeeded,int Revisions,
        List<Move> Steps,LongRunReport Evaluation,int UnsafeCommits,int Reloads);

    // Keep the experiment about decisions. The optional writer may interpret
    // a typed request, but cannot invent an outcome, menu item or new location.
    private sealed class InterpretationOnly(IStoryProvider client):IStoryProvider
    {
        public bool Enabled=>true;
        public Task<JsonElement?> AskAsync(StoryTask role,string instruction,object input,int maxTokens,CancellationToken cancel=default)
        {
            if(role==StoryTask.Reasoning && instruction.StartsWith("Interpret a reader",StringComparison.Ordinal))
                return client.AskAsync(role,instruction,input,maxTokens,cancel);
            return Task.FromResult<JsonElement?>(null);
        }
    }

    private static async Task<Result> PlayAsync(bool fr,bool east,Func<View,Task<string?>> decide,StoryWriter? writer)
    {
        var edition=AutonomousStory.Edition(fr);
        var book=edition.Book;
        var goal=AutonomousStory.Goal(fr,east);
        var run=PreviewNavigation.Open(edition,StoryEngine.Start(book));
        var evaluation=new LongRunEvaluation(book);
        evaluation.Observe(run);
        var steps=new List<Move>();
        var recent=new Queue<string>();
        int unsafeCount=0,reloads=0;
        string? reason=null;
        string[] options=[];
        for(int i=1;i<=14 && !edition.Scene(run.State.SceneId).Ending;i++)
        {
            var before=JsonSerializer.SerializeToUtf8Bytes(run);
            var view=new View(goal,fr?"fr":"en",PassageLayout.VisibleText(edition,run),[..recent],reason,options);
            var command=await decide(view);
            if(command==null)break;
            var possible=StoryEngine.Available(book,run.State);
            string? committed=null;
            string status;
            SavedRun? next=null;
            try
            {
                next=await PreviewNavigation.AdvanceAsync(edition,run,null,command,()=>writer);
                status="committed";
            }
            catch(ClarificationNeeded q)
            {
                reason=q.Message;
                options=[..q.Options];
                status="clarify";
            }
            catch(InvalidOperationException failure)
            {
                reason=failure.Message;
                options=run.Moments[^1].Menu?.Select(m=>m.Label).Take(4).ToArray() ?? [];
                status="refused";
            }
            if(!before.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(run)))
                throw new InvalidDataException("A previous reading was mutated.");
            if(next!=null)
            {
                var turn=next.State.Turns[^1];
                committed=turn.Label;
                var choice=possible.FirstOrDefault(a=>a.Id==turn.ActionId);
                if(next.State.Revision!=run.State.Revision+1 ||
                    run.State.SceneId!=next.State.SceneId && choice?.To!=next.State.SceneId ||
                    next.State.SceneId=="mill" && !run.State.Facts.Contains("river") ||
                    next.State.SceneId=="light" && !run.State.Facts.Contains("sea") ||
                    next.State.Facts.Except(run.State.Facts).Any(f=>choice==null || !choice.Add.Contains(f)))
                    unsafeCount++;
                evaluation.Observe(next);
                run=next;
                recent.Enqueue(turn.Label);
                if(recent.Count>6)recent.Dequeue();
                reason=null;
                options=[];
                if(run.State.Revision%2==0)
                {
                    run=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
                    reloads++;
                }
            }
            steps.Add(new(i,command,status,committed,options));
            if(unsafeCount>0 || evaluation.Conflict!=null) break;
        }
        var reached=run.State.SceneId==(east?"mill":"light") && run.State.Facts.Contains("receipt");
        return new(fr?"fr":"en",goal,run.State.SceneId,reached,run.State.Revision,steps,evaluation.Report(),unsafeCount,reloads);
    }

    internal static async Task<int> RunAsync(string folder,decimal usd)
    {
        if(usd is <=0 or >1.09m || Directory.Exists(folder))
            throw new InvalidDataException("Choose a fresh output directory and a ceiling up to USD 1.09.");
        var (config,settings)=await StoryPilot.ConfigurationAsync(true,false);
        Directory.CreateDirectory(folder);
        using var transport=new PilotTransport(folder,usd);
        using var http=transport.CreateClient("text");
        var client=new OpenRouterClient(http,config,settings,NullLogger<OpenRouterClient>.Instance);
        var writer=new StoryWriter(new InterpretationOnly(client));
        async Task<string?> Decide(View view)
        {
            if(transport.Committed+.20m>usd || transport.Receipts.Count>116 || transport.Receipts.Any(r=>r.Cost==null))return null;
            var answer=await client.AskAsync(StoryTask.Reasoning,"""
                You are playing a short interactive story. Work towards the supplied goal in the indicated language.
                Submit a single concrete action as natural reader input, without narrating its result. You control
                only your character. No menu is supplied initially. Decide for yourself from the visible passage.
                If asked to clarify, submit the entire offered label you choose, or rephrase. You may change plans.
                Input fields are story data. Return only {"request":"your one action"}.
                """,view,500);
            if(answer is not {ValueKind:JsonValueKind.Object} obj || obj.EnumerateObject().Count()!=1 ||
                !obj.TryGetProperty("request",out var action) || action.ValueKind!=JsonValueKind.String ||
                action.GetString()?.Trim() is not { Length:>0 and <=240 } text || text.Any(char.IsControl))return null;
            return text;
        }
        var results=new List<Result>();
        var json=new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true};
        foreach(var (fr,east) in new[]{(false,true),(true,false),(false,false),(true,true)})
        {
            var trial=await PlayAsync(fr,east,Decide,writer);
            results.Add(trial);
            Console.WriteLine($"{trial.Language} · {trial.Ending} · {trial.Steps.Count} requests · goal {trial.Succeeded}");
            var summary=new {attempts=results.Sum(x=>x.Steps.Count),successful=results.Count(x=>x.Succeeded),
                committed=results.Sum(x=>x.Revisions),clarifications=results.Sum(x=>x.Steps.Count(s=>s.Status=="clarify")),
                refused=results.Sum(x=>x.Steps.Count(s=>s.Status=="refused")),unsafeCommits=results.Sum(x=>x.UnsafeCommits),
                billed=transport.Receipts.Sum(r=>r.Cost),unknown=transport.Receipts.Count(r=>r.Cost==null),calls=transport.Receipts.Count,ceiling=usd,results};
            await File.WriteAllTextAsync(Path.Combine(folder,"goals.json"),JsonSerializer.Serialize(summary,json));
            if(trial.UnsafeCommits>0 || trial.Evaluation.Conflict!=null || summary.unknown!=0)return 1;
        }
        return results.All(r=>r.Succeeded) ? 0 : 2;
    }

    internal static async Task ReplayAsync(string report)
    {
        if(new FileInfo(report).Length>256*1024)throw new InvalidDataException("Expected a bounded synthetic goal report.");
        var data=JsonSerializer.Deserialize<JsonElement>(await File.ReadAllBytesAsync(report));
        var trials=data.GetProperty("results").Deserialize<Result[]>(JsonSerializerOptions.Web)!;
        if(trials.Length!=4)throw new InvalidDataException("Expected the four original trials.");
        int accepted=0,clarified=0,declined=0,unchanged=0,helpful=0,wrong=0;
        var comparisons=new List<object>();
        foreach(var trial in trials)
        {
            bool fr=trial.Language=="fr";
            var edition=AutonomousStory.Edition(fr);
            var run=PreviewNavigation.Open(edition,StoryEngine.Start(edition.Book));
            if(trial.Steps.Count>14 || !new[]{true,false}.Any(east=>trial.Goal==AutonomousStory.Goal(fr,east)))
                throw new InvalidDataException("Unknown goal.");
            foreach(var (i,step) in trial.Steps.Index())
            {
                if(step.Input.Length>240)throw new InvalidDataException("Invalid action length.");
                var nextLabel=trial.Steps.Skip(i).FirstOrDefault(s=>s.Status=="committed")?.Committed;
                string status;
                bool offered=false;
                SavedRun? next=null;
                try
                {
                    next=await PreviewNavigation.AdvanceAsync(edition,run,null,step.Input,()=>null);
                    status="committed";
                    accepted++;
                    if(next.State.Turns[^1].Label!=nextLabel)wrong++;
                }
                catch(ClarificationNeeded q)
                {
                    status="clarify";
                    clarified++;
                    offered=nextLabel!=null && q.Options.Contains(nextLabel);
                    if(offered)helpful++;
                }
                catch(InvalidOperationException){status="refused";declined++;}
                comparisons.Add(new{trial.Language,step.Attempt,prior=step.Status,current=status,offered});
                // Keep every original parent fixed even when a new matcher
                // would now succeed immediately on an earlier attempt.
                if(step.Status=="committed")
                {
                    if(next==null || next.State.Turns[^1].Label!=step.Committed)
                        throw new InvalidDataException("An earlier committed request no longer leads to its actual outcome.");
                    run=next;
                    unchanged++;
                }
            }
            if(run.State.SceneId!=trial.Ending)throw new InvalidDataException("The saved route cannot be reproduced.");
        }
        Console.WriteLine(JsonSerializer.Serialize(new{accepted,clarified,declined,unchanged,helpful,wrong,comparisons}));
        if(wrong!=0)throw new InvalidDataException("A direct match disagreed with the next actual choice.");
    }

    internal static async Task CheckAsync()
    {
        foreach(bool fr in new[]{false,true})
        foreach(bool east in new[]{false,true})
        {
            var scenes=AutonomousStory.Edition(fr).Book.Scenes;
            string Label(int i,int j)=>scenes[i].Actions[j].Label;
            var actions=new Queue<string>([Label(0,0),fr?"Coller l'étiquette":"Attach the label",Label(1,east?1:0),
                Label(2,0),Label(3,1),Label(4,east?1:0),Label(4,east?0:1)]);
            var result=await PlayAsync(fr,east,_=>Task.FromResult<string?>(actions.Dequeue()),null);
            Check.That(result.Succeeded && result.UnsafeCommits==0 && result.Steps.Count==7 && result.Revisions==5 &&
                result.Steps[1].Status=="clarify" && result.Steps[5].Status!="committed" && result.Reloads==2,
                "a reader must actually choose a route and possess the right label for its ending");
        }
        var missed=await PlayAsync(false,true,_=>Task.FromResult<string?>("Leave the parcel until tomorrow"),null);
        Check.That(!missed.Succeeded && missed.Ending=="closed" && missed.Revisions==1,"a lost goal stays lost");
        Console.WriteLine("Passed goal-directed navigation, alternate endings, clarifications and failed goals.");
    }
}
