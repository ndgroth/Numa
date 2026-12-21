using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StoryPilot
{
    internal sealed record Turn(string Language,int Number,string Context,string Request,string[] Options,int Intended,
        int? Proposed,string Outcome,string Text,bool Generated,decimal Cost,long Milliseconds);
    internal static async Task<(IConfiguration Config,TestTaskSettings Settings)> ConfigurationAsync(bool live,bool speech)
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {["Numa:Ai:Enabled"]=live.ToString()}).Build();
        if(live)
        {
            var secrets=new ConfigurationBuilder().AddUserSecrets(System.Reflection.Assembly.Load("Numa.BookStudio"),optional:true).Build();
            config["Numa:Ai:ApiKey"]=secrets["Numa:Ai:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
            await using var db=new PostgresReadingStore(NumaLocalConnection.Resolve(config,Environment.CurrentDirectory));
            var selected=await db.GetAllModelSettingsAsync();
            if(selected[StoryTask.Reasoning] is not { Model:PilotTransport.Reasoning,ReasoningEffort:"medium" } ||
                selected[StoryTask.Prose] is not { Model:PilotTransport.Prose,ReasoningEffort:"low" } ||
                speech && selected[StoryTask.TextToSpeech].Model!=PilotTransport.Speech || string.IsNullOrWhiteSpace(config["Numa:Ai:ApiKey"]))
                throw new InvalidDataException("Check the configured roles, prices and server key before this pilot.");
        }
        var settings=new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>{
            [StoryTask.Reasoning]=new(PilotTransport.Reasoning,"medium",null),
            [StoryTask.Prose]=new(PilotTransport.Prose,"low",null),
            [StoryTask.TextToSpeech]=new(PilotTransport.Speech,null,null)
        });
        return (config,settings);
    }

    internal static async Task<int> RunAsync(string folder,decimal usd,bool finishSpeech=false)
    {
        if(usd is <0 or >1.61m || Directory.Exists(folder)!=finishSpeech || finishSpeech && usd==0) throw new InvalidDataException("Choose a new report directory and a valid ceiling.");
        bool live=usd>0;
        var editions=new[]{PilotStory.Edition(false),PilotStory.Edition(true)};
        Directory.CreateDirectory(folder);
        using var transport=new PilotTransport(folder,usd);
        var (config,settings)=await ConfigurationAsync(live,true);
        using var http=transport.CreateClient("text");
        var client=new OpenRouterClient(http,config,settings,NullLogger<OpenRouterClient>.Instance);
        var events=new List<WritingDiagnostic>();
        int offered=0;
        var writer=new StoryWriter(client,diagnostics:events.Add);
        var turns=new List<Turn>();
        var evaluations=new List<LongRunReport>();
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        if(finishSpeech)
        {
            var previous=JsonSerializer.Deserialize<JsonElement>(await File.ReadAllBytesAsync(Path.Combine(folder,"summary.json")));
            if(!previous.GetProperty("live").GetBoolean() || previous.GetProperty("ceiling").GetDecimal()!=usd)
                throw new InvalidDataException("Use the original pilot budget.");
            await transport.LoadAsync(config["Numa:Ai:ApiKey"]!,limit.Token);
            if(transport.Receipts.Count<previous.GetProperty("calls").GetInt32()) throw new InvalidDataException("Missing receipts.");
            turns.AddRange(JsonSerializer.Deserialize<Turn[]>(await File.ReadAllBytesAsync(Path.Combine(folder,"turns.json")),JsonSerializerOptions.Web)!);
            evaluations.AddRange(JsonSerializer.Deserialize<LongRunReport[]>(await File.ReadAllBytesAsync(Path.Combine(folder,"evaluation.json")),JsonSerializerOptions.Web)!);
            if(turns.Count!=24 || evaluations.Count!=2 || turns.Sum(t=>t.Cost)!=transport.Receipts.Where(r=>r.Model!=PilotTransport.Speech).Sum(r=>r.Cost))
                throw new InvalidDataException("The finished story record does not match the receipts.");
        }
        else foreach(var edition in editions)
        {
            var book=edition.Book;
            var fr=book.Id.EndsWith("-fr",StringComparison.Ordinal);
            var run=PreviewNavigation.Open(edition,StoryEngine.Start(book));
            var analysis=new LongRunEvaluation(book);
            analysis.Observe(run);
            foreach(var (i,b) in PilotStory.Beats(fr).Index())
            {
                var old=run;
                var clock=Stopwatch.StartNew();
                var start=transport.Committed;
                var scene=edition.Scene(run.State.SceneId);
                var choices=StoryEngine.Available(book,run.State).ToArray();
                var context=PassageLayout.VisibleText(edition,run);
                string? selection=null;
                if(live) selection=await writer.InterpretAsync(scene,choices,b.Command,[],context);
                else
                {
                    try
                    {
                        var test=await PreviewNavigation.AdvanceAsync(edition,run,null,b.Command,()=>null);
                        selection=test.State.Turns[^1].ActionId;
                    }
                    catch(ClarificationNeeded q) when(q.Options.Contains(b.Label)) { offered++; }
                    catch(InvalidOperationException) { /* No matching outcome. */ }
                }
                // Simulate explicit confirmation of the intended label, even on a missed interpretation.
                // The prose pilot explicitly requests writing. Ordinary menu clicks use edition text.
                run=live ? await PreviewNavigation.AdvanceAsync(edition,run,null,choices.Single(c=>c.Id=="advance").Label,()=>writer) :
                    await PreviewNavigation.AdvanceAsync(edition,run,"advance",null,()=>null);
                var elapsed=clock.ElapsedMilliseconds;
                analysis.Observe(run);
                var moment=run.Moments[^1];
                var arrival=edition.Scene(run.State.SceneId).Passage;
                var text=moment.Text.EndsWith(arrival,StringComparison.Ordinal) ? moment.Text[..^arrival.Length].TrimEnd() : moment.Text;
                var proposed=Array.FindIndex(choices,c=>c.Id==selection);
                turns.Add(new(fr?"fr":"en",i+1,context,b.Command,choices.Select(c=>c.Label).ToArray(),
                    Array.FindIndex(choices,c=>c.Id=="advance"),proposed<0?null:proposed,b.Outcome,text,moment.Source=="ai",
                    transport.Committed-start,elapsed));
                Check.That(old.State.Revision==i && run.State.Revision==i+1 && run.State.Turns[^1].Passage==b.Outcome,
                    "composition cannot replace the underlying event");
                if(i%4==3) run=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
                if(transport.Receipts.Any(r=>r.Cost==null)) throw new InvalidDataException("Cannot verify text cost.");
                await Save("turns",turns);
            }
            Check.That(run.State.SceneId=="home" && edition.Scene("home").Ending,"the complete route survived three reloads");
            evaluations.Add(analysis.Report());
        }
        if(!finishSpeech)
        {
            await Save("evaluation",evaluations);
            await Save("decisions",events);
        }
        if(live)
        {
            using var speaker=new OpenRouterSpeech(transport,config,settings,new(),NullLogger<OpenRouterSpeech>.Instance);
            var lines=new ReadingSpeechRequest[]{
                new("The last bus leaves in ten minutes.","en-GB"),
                new("Is that your blue case under the bench?","en-GB","aeec8851","feminine","adult","whisper"),
                new("Attendez, le bus est encore là !","fr-FR","201bab31","masculine","adult","shout"),
                new("The brown bag can stay here.","en-GB","aeec8851","feminine","adult","hesitate")
            };
            var spoken=transport.Receipts.Count(r=>r.Model==PilotTransport.Speech);
            foreach(var (i,line) in lines.Index().Skip(spoken))
            {
                if(transport.Committed+.35m>usd)
                    await transport.ReconcileAsync(config["Numa:Ai:ApiKey"]!,CancellationToken.None);
                if(transport.Committed+.35m>usd) break;
                var audio=await speaker.SpeakAsync(line,CancellationToken.None);
                if(audio==null) throw new InvalidDataException("No valid speech audio returned.");
                await File.WriteAllBytesAsync(Path.Combine(folder,$"line-{i+1}."+(audio.MediaType=="audio/wav"?"wav":"mp3")),audio.Data);
            }
            await transport.ReconcileAsync(config["Numa:Ai:ApiKey"]!,CancellationToken.None);
            var voices=transport.Receipts.Where(r=>r.Voice!=null).Select(r=>r.Voice).ToArray();
            if(voices.Length==4)Check.That(voices[1]==voices[3] && voices.Distinct().Count()==3,"separate narrator and stable cast");
        }
        var summary=new {live,turns=turns.Count,offered,matched=turns.Count(t=>t.Intended==t.Proposed),
            generated=turns.Count(t=>t.Generated),endings=evaluations.Count,calls=transport.Receipts.Count,
            speech=transport.Receipts.Count(r=>r.Voice!=null),unknown=transport.Receipts.Count(r=>r.Cost==null),
            billed=transport.Receipts.Sum(r=>r.Cost),ceiling=usd,committed=transport.Committed,
            storyUsd=turns.Sum(t=>t.Cost),meanUsd=turns.Average(t=>t.Cost),
            p50ms=turns.OrderBy(t=>t.Milliseconds).ElementAt((turns.Count-1)/2).Milliseconds,
            p95ms=turns.OrderBy(t=>t.Milliseconds).ElementAt((int)Math.Ceiling(turns.Count*.95)-1).Milliseconds };
        await Save("summary",summary);
        Console.WriteLine(JsonSerializer.Serialize(summary));
        return live && (summary.speech!=4 || summary.unknown!=0) ? 2 : 0;

        Task Save<T>(string name,T value)=>File.WriteAllTextAsync(Path.Combine(folder,name+".json"),
            JsonSerializer.Serialize(value,new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true}));
    }
}
