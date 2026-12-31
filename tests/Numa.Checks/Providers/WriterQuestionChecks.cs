using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class WriterQuestionChecks
{
    private const string Secret="The parcel contains a private letter.";
    private const string Visible="Nell draws her satchel closer.";
    private const string Earlier="Lift the latch gently.";
    private const string Draft="The latch rose under my thumb.";
    private const string Future="A sail appeared in the channel.";

    private sealed class Model(string question,bool denied,bool repeat) : IStoryProvider
    {
        public bool Enabled=>true;
        public bool UsesLocalWriting=>true;
        internal int Calls;
        internal string? Answer;

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            static Task<JsonElement?> Reply(object result)=>Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(result));
            var request=(JsonElement)input;
            var raw=request.GetRawText();
            Check.That(!raw.Contains(Secret) && !raw.Contains(Future),"The consultation saw a secret or future passage.");
            var schema=WritingContract.Schema(task,request)!.Value;
            if (++Calls==1)
            {
                var advertised=request.GetProperty("availableConsultations").EnumerateArray().Select(e=>e.GetString()).ToArray();
                var options=schema.GetProperty("properties").GetProperty("passage").GetProperty("anyOf")[1]
                    .GetProperty("properties").GetProperty("ask").GetProperty("enum");
                Check.That(advertised.Contains(question)!=denied &&
                    options.EnumerateArray().Select(e=>e.GetString()).SequenceEqual(advertised),
                    "The offered question list did not honor the selected permissions.");
                return Reply(new { passage=new { ask=question } });
            }
            if (Calls==2)
            {
                Check.That(task==StoryTask.Prose && !request.TryGetProperty("availableConsultations",out _) &&
                    schema.GetProperty("properties").GetProperty("passage").GetProperty("type").GetString()=="string",
                    "The final draft invited another question.");
                var reply=request.GetProperty("specialistAdvice");
                Answer=reply.GetProperty("evidence").GetRawText();
                Check.That(reply.GetProperty("role").GetString()==question,"A different specialist answered.");
                return repeat ? Reply(new { passage=new { ask=question } }) : Reply(new { passage=Draft });
            }
            Check.That(Calls==3 && task==StoryTask.Reasoning &&
                request.GetProperty("resolution").GetProperty("specialistAdvice").GetProperty("evidence").GetRawText()==Answer,
                "The reviewer did not receive exactly the evidence used by the writer.");
            return Reply(WritingQualityChecks.Approval);
        }
    }

    internal static async Task RunAsync()
    {
        var book=WritingQualityChecks.Edition(12);
        var scene=book.Scene("pier");
        scene.People.Add(new() { Id="nell",Name="Nell",LaterBehavior=Visible });
        var before=book.StartReading(null) with
        {
            PersonalItems=[new(Guid.NewGuid(),"brass key",scene.ViewpointId,scene.Id)],
            CharacterBeliefs=[new("nell",scene.ViewpointId,"guard-belongings",1)],
            CharacterMemories=[new(scene.ViewpointId,"nell","heard-from",Earlier,scene.Id,0,"Nell"),
                new("nell",scene.ViewpointId,"heard-from",Secret,scene.Id,0,"Jo")]
        };
        var action=scene.Actions.Single();
        var next=StoryEngine.Apply(book.Book,before,action.Id);
        var settings=new GenerationSettings(GenerationMode.FullyDynamic,20,90)
        {
            Model=ReadingModelOption.LocalId, ReviewMemories=true, ReviewProfiles=true, ReconcilePassages=true,
            LiteraryDirector=true
        };
        async Task Exercise(string role,string? expected,bool denied=false,bool repeat=false)
        {
            var save=ReaderTurn.Open(book,before,MenuComposer.Local(book,before)) with
                { Generation=settings with { ReviewMemories=!denied } };
            var model=new Model(role,denied,repeat);
            var executor=new AiExecutor();
            var job=new ReadingJob("reader",before.Id,3,book.Digest,Guid.NewGuid());
            using var work=new ReadingWork(job,executor:executor);
            var output=await ReaderActions.RenderAsync(book,save,action,next,null,()=>new(model),fullyDynamic:true);
            var log=executor.Activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest);
            var valid=!denied && !repeat;
            Check.That(output.Source==(valid ? "ai" : "authored") && model.Calls==(denied ? 1 : repeat ? 2 : 3) &&
                (expected==null || model.Answer?.Contains(expected,StringComparison.Ordinal)==true) &&
                !JsonSerializer.Serialize(log).Contains(Earlier) && before.Revision==0 && next.Revision==1,
                $"Invalid answer, permissions, history or limit for {role} ({model.Calls} calls, {output.Source}).");
        }
        await Exercise("memory",Earlier);
        await Exercise("continuity","brass key");
        await Exercise("character",Visible);
        await Exercise("direction","Pace");
        await Exercise("memory",null,denied:true);
        await Exercise("arbitrary-reader",null,denied:true);
        await Exercise("memory",Earlier,repeat:true);
        Console.WriteLine("Passed model-directed, single-question consultations, private answers, consent and fallback.");
    }
}
