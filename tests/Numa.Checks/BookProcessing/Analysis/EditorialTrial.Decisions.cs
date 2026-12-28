using System.Text.Json;
using System.Security.Cryptography;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    // Replay only the prior trial's validated editorial checkpoints. No key,
    // completed edition, private account or remote provider is needed.
    internal static async Task DecisionsAsync(string file,string folder,string output,string model)
    {
        var source = await ManuscriptImporter.ImportAsync(Path.GetFullPath(file),default,false);
        using var report = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(folder,"result.json")));
        var record = report.RootElement;
        if (record.GetProperty("sha256").GetString() != source.Sha256 ||
            record.GetProperty("wholeBook").Deserialize<WholeBookReview>(StudioModelCalls.Options) is not {} whole ||
            !WholeBookAnalysis.Valid(whole,source)) throw new InvalidDataException("A verified matching trial is required.");
        var prior = StudioModelCalls.CacheOnly;
        var cast = await ManuscriptCast.ReadAsync(source,null,prior,folder,readLiterature:true);
        var reading = await EvidenceGaps.RevisitAsync(source,cast.Literary!,prior,folder,null,default);
        if (record.GetProperty("assessment").Deserialize<ReadingAssessment>(StudioModelCalls.Options) is {} assessment)
            reading = CloseReading.Apply(reading,assessment);
        var result = await LiteraryAnalysis.AnalyzeAsync(source,WholeBookAnalysis.Apply(reading,whole),prior,folder,null,default);
        var request = new StudioRequest("Blind trial","Independent manuscript","",[]) { Threads=result.Threads };
        var draft = FullBookCompiler.CreateDraft(source,request,analysis:cast) with { Literary=result.Reading };
        draft = await FullCastProfiles.EnrichAsync(cast.Reconcile(draft,source),prior,folder,source:source);
        draft = await FullRoleEnrichment.EnrichAsync(draft,prior,folder,concurrency:1);
        draft = await AlternativeHistories.PrepareAsync(draft,source,prior,folder,null,default);
        var roles = draft.Cast.Select(c => c.Id).Where(id => id != FullBookCompiler.BaselineId).ToArray();
        var adapted = draft.Scenes.Count(s => s.RoleEnriched);
        Console.WriteLine($"{source.FileName} · recovered {roles.Length} roles and {adapted} adapted scenes");
        Check.That(record.GetProperty("roles").GetInt32() == roles.Length && record.GetProperty("adapted").GetInt32() == adapted &&
            record.GetProperty("developments").GetInt32() == result.Threads.Count,
            "The original routes, reviewed passages and developments must match before comparison.");
        await RehearseAsync(source,draft,roles,adapted,model,output);
    }

    private sealed record Option(string Label,string Outcome);
    private sealed record Exercise(string Title,string Actor,string Opening,string Later,Option First,Option Second);

    // Controlled positive or negative case. Supply an existing decision and
    // a later passage, never a desired follow-up or a test answer.
    internal static async Task ExerciseAsync(string file,string output,string model)
    {
        var bytes = await File.ReadAllBytesAsync(file);
        var exercise = JsonSerializer.Deserialize<Exercise>(bytes,StudioModelCalls.Options)
            ?? throw new InvalidDataException("A decision exercise is required.");
        var start = new StudioEvidence("left",exercise.Opening);
        var end = new StudioEvidence("right",exercise.Later);
        var source = new ImportedBook(Path.GetFileName(file),Convert.ToHexString(SHA256.HashData(bytes)),2,[
            new(1,"Opening",[new(start.ParagraphId,1,1,start.Quote)]),
            new(2,"Return",[new(end.ParagraphId,2,2,end.Quote)])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new(exercise.Title,"Controlled exercise","",[exercise.Actor]));
        var actor = draft.Cast.Single(c => c.Name==exercise.Actor).Id;
        var reading = new LiteraryReading(1,source.Sha256,2,2,exercise.Opening.Length+exercise.Later.Length,[])
            { EmptyWindows=2,WholeBook=new WholeBookReview(2,source.Sha256,2,2,2,0,0,0,[]) { Evidence=[start,end] } };
        SceneChoice Bind(Option o) => new(o.Label,o.Outcome,"",null,null,"","") { ChoiceEvidence=start };
        draft = draft with { Literary=reading,Scenes=draft.Scenes.Select(s => s.Viewpoint != actor ? s :
            s.Chapter==1 ? s with { RoleEnriched=true,Passage=start.Quote,Evidence=[start],Choices=[Bind(exercise.First),Bind(exercise.Second)] }
            : s with { Passage=end.Quote,Evidence=[end] }).ToList() };
        Check.That(EditionCompiler.Check(draft,source,[actor]).Count==0,"The controlled draft must pass normal source validation.");
        await RehearseAsync(source,draft,[actor],1,model,output);
    }

    private static async Task RehearseAsync(ImportedBook source,StudioDraft draft,string[] roles,int adapted,
        string model,string output)
    {
        using var http = LiteraryAudit.LocalClient();
        bool exchange = model == "--exchange";
        string name="Independent editorial exchange", digest="exchange-v1";
        if (!exchange)
        {
            var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
            name=installed.Name;
            digest=installed.Digest;
        }
        var directory = Directory.CreateDirectory(Path.Combine(output,source.Sha256,ManuscriptCast.Hash(digest))).FullName;
        var files = new ReviewExchange(directory);
        IStoryProvider local = exchange ? files : new TrialProvider(new LiteraryAudit.LocalAnalysis(http,name,editorial:true));
        var before = await EditionPlaytest.RunAsync(EditionCompiler.Rehearse(draft,source,roles),draft,default,source);
        // Never save a placeholder as an editorial decision. Run pending
        // exchanges in an isolated cache and emit a report only when complete.
        var temp = exchange ? Directory.CreateTempSubdirectory("numa-exchange-") : null;
        StudioDraft updated;
        try { updated = await ConsequenceEditing.ImproveAsync(draft,source,roles,local,temp?.FullName ?? directory,null,default); }
        finally { temp?.Delete(true); }
        if (files.Pending > 0)
        {
            Console.WriteLine($"{files.Pending} editorial requests pending in {directory}.");
            return;
        }
        var after = await EditionPlaytest.RunAsync(EditionCompiler.Rehearse(updated,source,roles),updated,default,source);
        var saved = new { version=1,source.Sha256,name,digest,adapted,roles=roles.Length,
            before=before.Agency,after=after.Agency,updated.DecisionReview };
        var json = JsonSerializer.Serialize(saved,JsonSerializerOptions.Web);
        await File.WriteAllTextAsync(Path.Combine(directory,"decisions.json"),json);
        Console.WriteLine(json);
    }

    // Test only. The evaluator receives the same bounded input and contract
    // as a live model, without the manuscript, answer key or account details.
    private sealed class ReviewExchange(string directory,bool discover=false,bool requireReadings=false,
        bool replayOnly=false) : IStoryProvider
    {
        public bool Enabled => true;
        public int Pending { get; private set; }
        public bool PendingFirstReading { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default) =>
            instruction.StartsWith("NUMA_ALTERNATIVE_HISTORY",StringComparison.Ordinal) ||
            instruction.StartsWith("NUMA_CAST_PASS",StringComparison.Ordinal)
                ? AskStructuredAsync(task,instruction,input,JsonSerializer.SerializeToElement(new { }),maxTokens,cancellationToken)
                : throw new InvalidOperationException("Use a structured review.");
        public async Task<JsonElement?> AskStructuredAsync(StoryTask task,string instruction,object input,JsonElement schema,
            int maxTokens,CancellationToken cancellationToken=default)
        {
            bool first=discover && (instruction.StartsWith("NUMA_CAUSE_FORWARD",StringComparison.Ordinal) ||
                instruction.StartsWith("NUMA_CAUSE_BACKWARD",StringComparison.Ordinal));
            // StudioModelCalls consumes both valid checkpoints and saved rejections
            // before reaching us. Never silently replace a missing baseline reading.
            if (first && requireReadings)
                throw new InvalidDataException("Replay requires both original forward and backward reading checkpoints.");
            // Independent first readings and alternative stories can be requested together.
            // A missing response cannot supply evidence for a downstream review.
            if (discover && Pending>0 && !first &&
                !instruction.StartsWith("NUMA_ALTERNATIVE_HISTORY",StringComparison.Ordinal)) return null;
            var request = new { instruction,input,schema,maxTokens };
            var key = instruction.StartsWith("NUMA_SPECIALIST_ARBITRATION",StringComparison.Ordinal) ? "arbiter" :
                instruction.StartsWith("NUMA_CAST_PASS",StringComparison.Ordinal) ? "cast" :
                instruction.StartsWith("NUMA_PLAN_EFFECTS",StringComparison.Ordinal) ? "planner" :
                instruction.StartsWith("NUMA_PLAN_OPENING",StringComparison.Ordinal) ? "opening" :
                instruction.StartsWith("NUMA_PLAN_JURY",StringComparison.Ordinal) ? "jury" :
                task == StoryTask.Prose ? "writer" : "critic";
            string path = Path.Combine(directory,key+"-"+ManuscriptCast.Hash(request));
            if (!replayOnly) await File.WriteAllBytesAsync(path+".request.json",JsonSerializer.SerializeToUtf8Bytes(request,
                JsonSerializerOptions.Web),cancellationToken);
            if (!File.Exists(path+".reply.json"))
            {
                if (replayOnly) throw new InvalidDataException("The original specialist request has no matching answer.");
                Pending++;
                if (instruction.StartsWith("NUMA_SPECIALIST_READING",StringComparison.Ordinal) ||
                    instruction.StartsWith("NUMA_SPECIALIST_RECOVERY",StringComparison.Ordinal))
                    return JsonSerializer.SerializeToElement(new {finding=(object?)null});
                if (key=="cast") return JsonSerializer.SerializeToElement(new { people=Array.Empty<object>() });
                PendingFirstReading |= first;
                if (instruction.StartsWith("NUMA_ALTERNATIVE_HISTORY",StringComparison.Ordinal))
                    return task==StoryTask.Prose ? JsonSerializer.SerializeToElement(new { story=(object?)null }) :
                        JsonSerializer.SerializeToElement(new { causal=false,possible=false,localKnowledge=false,
                            distinct=false,compatible=false,language=false });
                if (task==StoryTask.Prose && instruction.StartsWith("NUMA_CHANGED_FUTURE",StringComparison.Ordinal))
                    return JsonSerializer.SerializeToElement(new { future=(object?)null });
                return task == StoryTask.Prose ? JsonSerializer.SerializeToElement(new { opportunity=(object?)null }) : null;
            }
            await using var saved = File.OpenRead(path+".reply.json");
            if (saved.Length > 16384) throw new InvalidDataException("Review reply exceeds 16 KiB.");
            return await JsonSerializer.DeserializeAsync<JsonElement>(saved,StudioModelCalls.Options,cancellationToken);
        }
    }
}
