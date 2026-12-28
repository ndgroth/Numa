using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using static Numa.Checks.HistoryComparisonChecks;

namespace Numa.Checks;

internal static class FutureReactionDisplayChecks
{
    // Put the independently reviewed encounter through Studio's actual
    // source, generation and review checks before opening the private page.
    internal static async Task RenderReactionAsync(string folder)
    {
        var (draft,source,path)=await HistoryReactionChecks.PrepareAsync(folder);
        var proof=new[]{path.Earlier,path.Later,path.Dependencies.Single()};
        source=source with { Sha256=ManuscriptCast.Hash(proof) };
        var reading=new LiteraryReading(1,source.Sha256,3,3,proof.Sum(e=>e.Quote.Length),
            proof.Select((e,i)=>new LiteraryObservation(i+1,e,i==0?"choice":"event","source",
                "A rehearsal.",["Nora","Ivo"],"Nora",3)).ToArray())
        {
            Reviews=[new("cue","arc","Reviewed.",proof[0],proof[1],"consequence","The cue leads to the solo."),
                new("concert","arc","Reviewed.",proof[1],proof[2],"consequence","The solo leads to the bow.")]
        };
        draft=draft with
        {
            Histories=null,Literary=reading,
            Threads=[new("cue","rehearsal","The cue",[new(1,"Cue",proof[0]),new(2,"Solo",proof[1])]),
                new("concert","rehearsal","The bow",[new(2,"Solo",proof[1]),new(3,"Bow",proof[2])])],
            Scenes=draft.Scenes.Select(s=>s.Viewpoint!=path.Viewpoint ? s : s with
            {
                Location="Stage",PlaceId="stage",Passage=proof[s.Chapter-1].Quote,Evidence=[proof[s.Chapter-1]],
                InterventionAfter=null,InterventionQuote=null,Speech=[]
            }).ToList()
        };
        string[] roles=[path.Viewpoint,path.Counterpart!];
        var writer=new Writer(path);
        var premise=await AlternativeHistories.PrepareAsync(draft,source,writer,folder,null,default);
        var prepared=await AlternativeHistories.DevelopAsync(premise,source,roles,writer,folder,null,default);
        Check.That(prepared.Histories?.Paths.SingleOrDefault()?.Future?.Reaction!=null,
            "The reviewed encounter is grounded in the rehearsal manuscript.");
        var directory=Path.Combine(folder,"edition");
        EditionCompiler.Write(directory,"reaction-display","1.0","Concert","Author",prepared,source,roles);
        var report=await EditionPlaytest.RunAsync(StoryPackage.Load(directory),prepared,source:source);
        await RenderAsync(prepared,source,directory,report,longRoute:true,future:true);
    }

    internal static async Task FollowAsync(AlternativeHistory path,string opening,Func<string,string,Task<string>> choose)
    {
        var reaction=path.Future!.Reaction!;
        var plan=opening[opening.IndexOf("id=\"future\"",StringComparison.Ordinal)..];
        Check.That(new[]{reaction.Knowledge,reaction.Emotion,reaction.Objective,reaction.Behavior,reaction.Reunion,
                reaction.Trigger,reaction.Contact.Passage,reaction.Earlier.Quote,"#"+reaction.Earlier.ParagraphId+"\"",
                "No return to the original path","Character responses tested (1)"}.All(s=>plan.Contains(s)),
            "the private plan links the encounter to its source and separates private motives from observable behavior");
        static string Comparison(string html) => html[html.IndexOf("id=\"next-move\"",StringComparison.Ordinal)..
            html.IndexOf("id=\"future\"",StringComparison.Ordinal)];
        var committed=await choose(opening,path.Story.Commit.Label);
        var contact=await choose(committed,reaction.Contact.Label);
        Check.That(Choices(contact).ContainsKey(reaction.Wait.Label) && !Choices(contact).ContainsKey(reaction.Contact.Label) &&
            !Choices(committed).ContainsKey(reaction.Wait.Label),"a response needs voluntary contact and can be skipped");
        var response=await choose(contact,reaction.Wait.Label);
        var moment=Comparison(response);
        Check.That(new[]{reaction.Knowledge,reaction.Emotion,reaction.Objective}.All(text=>!moment.Contains(text)) &&
            !Comparison(committed).Contains(reaction.Behavior) && moment.Contains(reaction.Behavior) &&
            Choices(response).ContainsKey(path.Story.Pursue.Label) && Choices(response).ContainsKey(path.Story.Relent.Label),
            "the comparison shows only the witnessed act and preserves both decisions");
    }

    private sealed class Writer(AlternativeHistory path) : IStoryProvider
    {
        public bool Enabled=>true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            var future=path.Future!;
            var scene=future.Encounters.Single();
            var r=future.Reaction!;
            object reply;
            if (prompt.Contains("NUMA_HISTORY_REACTION"))
                reply=task==StoryTask.Prose
                    ? new { reaction=new { r.Trigger,r.Contact,r.Wait,r.Knowledge,r.Emotion,r.Objective,r.Behavior,r.Reunion } }
                    : new { present=true,direct=true,@private=true,reconsidered=true,independent=true,
                        observable=true,compatible=true,language=true };
            else if (prompt.Contains("NUMA_CHANGED_FUTURE"))
                reply=task==StoryTask.Prose
                    ? new { future=new { future.Continue,future.Ending,future.Return,
                        scenes=new[]{new { scene.Chapter,scene.Title,scene.Passage,scene.PursuedPassage,scene.Forward }} } }
                    : new { caused=true,independent=true,chronology=true,viewpoint=true,responsive=true,distinctEnding=true,safeReturn=false };
            else
                reply=task==StoryTask.Prose
                    ? new { story=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web).GetProperty("from").GetInt32()==1
                        ? path.Story : null }
                    : new { causal=true,possible=true,localKnowledge=true,distinct=true,compatible=true,language=true };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(reply,JsonSerializerOptions.Web));
        }
    }
}
