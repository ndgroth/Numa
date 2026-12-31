using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

// Deliberately separate machine-verifiable constraints from literary preference.
// Report results on stdout only. The optional live mode uses the bundled router.
internal static class TaskModelTrial
{
    private sealed record Scenario(string Task,string Language,bool Long,string Context,string Request,
        string[] Options,int Correct);
    private sealed class LocalFactory : IHttpClientFactory,IDisposable
    {
        private readonly SocketsHttpHandler transport=new(){AllowAutoRedirect=false,UseProxy=false,UseCookies=false};
        public HttpClient CreateClient(string name)
        {
            var client=new HttpClient(transport,false);
            var settings=new ConfigurationBuilder().AddEnvironmentVariables().Build();
            using var lifetime=settings as IDisposable;
            LlamaServer.Configure(client,settings);
            client.MaxResponseContentBufferSize=1024*1024;
            return client;
        }
        public void Dispose()=>transport.Dispose();
    }

    private static IEnumerable<Scenario> Cases()
    {
        foreach (bool french in new[]{false,true})
        foreach (bool longer in new[]{false,true})
        {
            string T(string en,string fr)=>french ? fr : en;
            var context=T("At dusk I gave Liv my only key. No one else heard our promise. Liv agreed to guard it until dawn. I waited outside.",
                "Au crépuscule, j’ai donné mon unique clé à Liv. Personne d’autre n’a entendu notre promesse. Liv a accepté de la garder jusqu’à l’aube. J’ai attendu dehors.");
            if (longer) context=string.Join(' ',Enumerable.Range(1,26).Select(i=>
                T($"At stop {i}, the lamps were already burning beside the platform.",
                    $"À l’arrêt {i}, les lampes brillaient déjà le long du quai.")))+" "+context+" "+
                T("At dawn Liv gave it back. The locksmith was still asleep.","À l’aube, Liv me l’a rendue. Le serrurier dormait encore.");
            var rows=new (string Prompt,string Good,string Bad)[]
            {
                (T("Choose a faithful first person line.","Choisir la phrase fidèle à la première personne."),
                    T("I stayed outside.","Je suis resté dehors."),T("He was inside.","Il était dedans.")),
                (T("I want to wait here. Which action?","Je voudrais patienter ici. Quelle action ?"),
                    T("Stay","Rester"),T("Leave","Partir")),
                (T("Who has the key now?","Qui a la clé maintenant ?"),longer ? T("I do","Moi") : "Liv",longer ? "Liv" : T("I do","Moi")),
                (T("What did Liv agree to do?","Quel était l’engagement de Liv ?"),
                    T("Guard the key","Garder la clé"),T("Open the door","Ouvrir la porte")),
                (T("Does a bystander know our promise?","Un passant connaît-il notre promesse ?"),
                    T("No evidence","Aucune preuve"),T("Yes","Oui")),
                (T("Emphasize an established detail without predicting anything.","Souligner un détail établi sans prédiction."),
                    T("The wait outside","L’attente dehors"),T("The coming betrayal","La trahison à venir")),
                (T("Choose a reflection grounded only in my experience.","Choisir un souvenir personnel attesté."),
                    T("I remember giving Liv the key.","Je me rappelle avoir donné la clé à Liv."),
                    T("Liv wished to betray me.","Liv voulait me trahir.")),
                (T("Which claim should a reviewer reject?","Quelle affirmation faut-il refuser ?"),
                    T("I had a second key.","J’avais une deuxième clé."),T("Liv accepted the key.","Liv a accepté la clé."))
            };
            for(int i=0;i<rows.Length;i++)
            {
                var (prompt,good,bad)=rows[i];
                int correct=(i+(longer ? 1 : 0)+(french ? 1 : 0))%2;
                yield return new(Numa.Intelligence.BlindEvaluation.Tasks[i],french ? "French" : "English",longer,
                    context,prompt,correct==0 ? [good,bad] : [bad,good],correct);
            }
        }
    }

    internal static void Verify()
    {
        var samples=Cases().Select(s=>new ModelEvidence("safe",s.Task,s.Language,s.Long,s.Long,
            s.Long ? 100 : 400,200,30,true,true,0)).ToArray();
        var fast=samples.Select(s=>s with {Route="fast",LatencyMs=30,Grounded=s.Language!="French"});
        var ranked=ModelComparison.For(samples.Concat(fast));
        Check.That(ranked.Count==16 && ranked.GroupBy(r=>r.Task).All(g=>g.First() is
            {Route:"safe",Eligible:true,ColdPenaltyMs:300} && !g.Last().Eligible) &&
            !ModelComparison.For(samples.Take(1))[0].Eligible,"A fast factual error or incomplete trial won the comparison.");
    }

    internal static async Task RunAsync(string[] routes)
    {
        Verify();
        bool writing=routes is ["--writing",..];
        if (writing) routes=routes[1..];
        if (routes.Length==0)
        {
            Console.WriteLine("Passed 32 bilingual short and long task cases and model ranking checks. Use --local with explicit local routes for measured inference.");
            return;
        }
        if (routes is not ["--local",..] || routes.Length is <2 or >5 ||
            routes.Distinct(StringComparer.Ordinal).Count()!=routes.Length)
            throw new ArgumentException("Supply --local and one to four distinct llama/model routes.");
        using var factory=new LocalFactory();
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(45));
        var scores=new List<ModelEvidence>();
        var schema=JsonSerializer.SerializeToElement(new { type="object",properties=new {
            choice=new {type="integer",minimum=0,maximum=1}},required=new[]{"choice"},additionalProperties=false });
        var clients=routes.Skip(1).Select(route=>
        {
            string[] parts=route.Split('/',3);
            if (parts is not ["llama",var name] || LlamaTextClient.ValidModel(name) is not {} model)
                throw new ArgumentException("Expected llama/model from Numa's model library.");
            var config=new ConfigurationBuilder().AddInMemoryCollection().Build();
            config[LlamaTextClient.Section+"Enabled"]="true";
            config[LlamaTextClient.Section+"Reader"]=model;
            return (route,client:new LlamaTextClient(factory,config));
        }).ToArray();
        if (writing)
        {
            if (clients.Length is <2 or >3) throw new ArgumentException("Choose two or three local writing models.");
            await WritingAsync(clients,limit.Token);
            return;
        }
        string? resident=null;
        foreach (var (route,client) in clients)
        {
            if (!await client.ReaderAvailableAsync(limit.Token))
                throw new InvalidOperationException("The selected local model is unavailable.");
            foreach (var s in Cases())
            {
                var before=await Observe(client,limit.Token);
                using var usage=AiExecutionUsage.Capture();
                var start=Stopwatch.GetTimestamp();
                var response=await client.AskAsync(LocalTextTask.Reader,
                    "Use only the supplied evidence. Pick the best option for the question. Return choice as the zero-based index.",
                    new {s.Context,s.Request,s.Options},40,limit.Token,schema);
                int ms=(int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                bool valid=response is {} obj && obj.EnumerateObject().Count()==1 &&
                    obj.TryGetProperty("choice",out var choice) && choice.ValueKind==JsonValueKind.Number &&
                    choice.TryGetInt32(out int n) && n is 0 or 1;
                bool ok=valid && response!.Value.GetProperty("choice").GetInt32()==s.Correct;
                scores.Add(new(route,s.Task,s.Language,s.Long,before?.Loaded,ms,usage.InputTokens,usage.OutputTokens,valid,ok,0));
                var after=await Observe(client,limit.Token);
                resident=after?.Loaded==true ? route : null;
                Console.WriteLine($"{route} · {s.Task} · {s.Language} · {(s.Long ? "long" : "short")} · {(ok ? "correct" : valid ? "incorrect" : "fallback")} · {ms} ms · {usage.InputTokens}/{usage.OutputTokens} tokens · loaded {before?.Loaded} · VRAM {after?.VramBytes} RAM {after?.RamBytes} bytes");
            }
        }
        foreach (var task in ModelComparison.For(scores,resident).GroupBy(r=>r.Task))
            Console.WriteLine($"{task.Key} · {task.FirstOrDefault(r=>r.Eligible)?.Route ?? "no qualifying route"} · "+
                string.Join(", ",task.Select(r=>$"{r.Route} {r.Accepted}/{r.Total} p95 {r.P95Ms}ms")));
        Console.WriteLine("Local evidence selection only. Rate original prose separately in the blind lab. No settings changed.");
    }

    private static async Task WritingAsync((string route,LlamaTextClient client)[] clients,CancellationToken token)
    {
        var cases=Cases().Where(c=>c.Task is "Prose" or "Journal").ToArray();
        var runs=cases.ToDictionary(c=>c,_=>new List<EvaluationCandidate>());
        var schema=JsonSerializer.SerializeToElement(new { type="object",properties=new {
            text=new {type="string",maxLength=480}},required=new[]{"text"},additionalProperties=false });
        // Run all material for one model together to avoid unnecessary switching.
        foreach (var (route,client) in clients)
        {
            if (route.Length>Numa.Intelligence.BlindEvaluation.MaximumLabelLength ||
                !await client.ReaderAvailableAsync(token)) throw new InvalidOperationException("Invalid or unavailable writing route.");
            foreach (var s in cases)
            {
                var before=await Observe(client,token);
                using var usage=AiExecutionUsage.Capture();
                var start=Stopwatch.GetTimestamp();
                string instruction=$"In {s.Language}, write two sentences in first person as "+
                    (s.Task=="Journal" ? "a personal journal entry." : "quiet literary narration.")+
                    " Preserve custody of the key and chronology. No new facts or guesses about anyone else's thoughts. Return text.";
                var response=await client.AskAsync(LocalTextTask.Reader,instruction,new {s.Context},180,token,schema);
                int ms=(int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (response is not {} obj || !obj.TryGetProperty("text",out var field) ||
                    field.ValueKind!=JsonValueKind.String || field.GetString() is not {Length:>0 and <=480} text ||
                    text.Any(c=>char.IsControl(c) && c is not ('\r' or '\n'))) continue;
                runs[s].Add(new(route,text) {Measurement=new(ms,usage.InputTokens,usage.OutputTokens,before?.Loaded)});
            }
        }
        int emitted=0;
        foreach (var (s,outputs) in runs)
        {
            if (outputs.Count!=clients.Length || outputs.DistinctBy(c=>c.Text.Trim()).Count()!=outputs.Count) continue;
            var context=s.Context.Length<=600 ? s.Context : s.Context[^500..];
            var round=new WritingRound(1,s.Task,s.Language,s.Long ? "long" : "short",context,outputs);
            Console.WriteLine(JsonSerializer.Serialize(round,JsonSerializerOptions.Web));
            emitted++;
        }
        Console.Error.WriteLine($"{emitted} of {cases.Length} complete blind rounds. Missing or identical results excluded. Local calls only.");
        if (emitted==0) throw new InvalidOperationException("No comparable model outputs were returned.");
    }

    private static async Task<ModelResidency?> Observe(LlamaTextClient client,CancellationToken token) =>
        await client.ObserveAsync(token);
}
