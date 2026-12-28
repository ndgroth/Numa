using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class CausalSceneRecoveryChecks
{
    private const string First="Lera looked at the wooden ratchet.";
    private const string Whole=First+" She pressed the catch down.";
    private const string Middle="Lera watched the freed wheel unwind.";
    private const string Last="Lera watched a sheet of paper tear.";
    private const string End=Last+" A corner fluttered onto the floor.";
    private const string Elsewhere="The owner of a distant shop secretly feared a loss.";

    private const string Visible="Lera opened the gate that held the wheel.";
    private static (ImportedBook Source,StudioDraft Draft,string Actor) Case(string last=End,string first=Whole)
    {
        ImportedChapter[] chapters=[
            new(1,"The catch",[new("catch",1,1,first)]),
            new(2,"The wheel",[new("prior",2,2,Elsewhere),new("wheel",2,2,Middle),new("later",2,2,"A dog barked in the yard.")]),
            new(3,"The tear",[new("paper",3,3,last)])];
        var source=new ImportedBook("Print shop.md",ManuscriptCast.Hash(chapters),3,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The press","Author","1910",["Lera"]) { DeferParticipation=true });
        var actor=draft.Cast.Single(c=>c.Name=="Lera").Id;
        var empty=new LiteraryReading(1,source.Sha256,3,3,
            chapters.SelectMany(c=>c.Paragraphs).Sum(p=>(long)p.Text.Length),[]) { EmptyWindows=3 };
        return (source,draft with
        {
            Literary=empty,Scenes=draft.Scenes.Where(s=>s.Viewpoint!=actor || s.Chapter!=2).ToList()
        },actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-scene-recovery-");
        try
        {
            var (source,draft,actor)=Case();
            AdaptedScene One(StudioDraft copy,int chapter) =>
                copy.Scenes.Single(s=>s.Viewpoint==actor && s.Chapter==chapter);
            var first=One(draft,1);
            var last=One(draft,3);
            Check.That(first.Passage==First && last.Passage==Last,"the compiler initially selects only one sentence");
            var reviewer=new Reader();
            var prepared=await CausalReading.PrepareAsync(draft,source,reviewer,temp.FullName,null,default,recoverMissing:true);
            var completed=One(prepared,1);
            Check.That(reviewer.Checks==1 && reviewer.Indices.SequenceEqual([1,2,3]) &&
                completed.Passage==Whole && completed.Evidence[0]==new StudioEvidence("catch",Whole) &&
                completed.Evidence.Contains(first.Evidence.Single()) && completed.Choices.SequenceEqual(first.Choices) &&
                One(prepared,3).Passage==End && One(prepared,3).Choices.SequenceEqual(last.Choices) &&
                first.Passage==First && last.Passage==Last,"a single assessment completes both automatic excerpts without rewriting choices");
            var middle=One(prepared,2);
            Check.That(middle.Passage==Middle && middle.Evidence.Single()==new StudioEvidence("wheel",Middle) &&
                prepared.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId)
                    .SequenceEqual(draft.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId)) &&
                CausalReading.Valid(prepared,source) && CausalReading.Reviews(prepared).Count()==2,
                "a missing role uses the exact local paragraph and preserves the original narrator");
            var package=EditionCompiler.Rehearse(prepared,source,[actor]);
            Check.That(package.Book.Scenes.Any(s=>s.ViewpointId==actor && s.Passage==Middle) &&
                package.Book.Scenes.Where(s=>s.ViewpointId==actor).All(s=>!s.Passage.Contains(Elsewhere)),
                "the ordinary compiled role cannot read adjacent private material");
            var cached=await CausalReading.PrepareAsync(draft,source,StudioModelCalls.CacheOnly,temp.FullName,null,default,
                recoverMissing:true);
            Check.That(cached.Causality!.Fingerprint==prepared.Causality!.Fingerprint &&
                One(cached,1).Passage==Whole,"automatic approval and existing choice evidence survive offline resume");

            var guarded=draft with { Scenes=draft.Scenes.Select(s=>s==first ? s with
            {
                Choices=[s.Choices[0] with { Label="Advance by hand" },..s.Choices.Skip(1)]
            } : s==last ? s with { RoleEnriched=true } :s).ToList() };
            var protect=new Reader();
            var edited=await CausalReading.PrepareAsync(guarded,source,protect,Path.Combine(temp.FullName,"edited"),
                null,default,recoverMissing:true);
            Check.That(protect.Indices.SequenceEqual([2]) && One(edited,1)==One(guarded,1) && One(edited,3)==One(guarded,3) &&
                !CausalReading.Reviews(edited).Any(),"editing a choice or enriching an opening protects it from automatic expansion");

            var (privateSource,privateDraft,_)=Case(Last+" The owner privately feared a loss.");
            var restricted=await CausalReading.PrepareAsync(privateDraft,privateSource,new Reader(denyLast:true),
                Path.Combine(temp.FullName,"restricted"),null,default,recoverMissing:true);
            Check.That(One(restricted,3).Passage==Last && restricted.Causality!.Perspectives.Single().Passages[^1].Order==null &&
                CausalReading.Reviews(restricted).Count()==1,"a local observation alone cannot disclose another person's private knowledge");
            var partial=Case(first:Visible+" The owner privately feared a loss.");
            foreach (var mode in new[]{"visible","denied"})
            {
                var result=await CausalReading.PrepareAsync(partial.Draft,partial.Source,new Reader(excerpt:mode),
                    Path.Combine(temp.FullName,mode),null,default,recoverMissing:true,discover:true);
                var link=CausalReading.Reviews(result).SingleOrDefault();
                Check.That(CausalReading.Valid(result,partial.Source) && One(result,1).Passage==Visible &&
                    result.Causality!.Perspectives.Single().Passages[0].Order==null &&
                    (mode=="visible" ? link?.Earlier.Quote==Visible : link==null),
                    "only an independently witnessed sentence already in the scene can anchor a choice");
            }
            Console.WriteLine("Passed confirmed source excerpts, missing role recovery, protected edits, observation limits and offline resume.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Reader(bool denyLast=false,string? excerpt=null) : IStoryProvider
    {
        public bool Enabled=>true;
        public int Checks;
        public int[] Indices=[];
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            var json=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(!json.ToString().Contains(Elsewhere),"only the local source passages are assessed");
            if (prompt.StartsWith("NUMA_CAUSE_ATTRIBUTION",StringComparison.Ordinal))
            {
                Checks++;
                Indices=json.GetProperty("entries").EnumerateArray().Select(e=>e.GetProperty("index").GetInt32()).ToArray();
                return Reply(new { passages=Indices.Select(index=>new { index,present=true,direct=index!=1 || excerpt!="denied",
                    complete=!(denyLast && index==3) && (index!=1 || excerpt==null),unambiguous=true }) });
            }
            if (excerpt!=null)
            {
                if (prompt.StartsWith("NUMA_GAP_DISCOVERY",StringComparison.Ordinal))
                    return Reply(new { links=new[]{new {from=1,to=2,reason="Opening the gate releases the wheel."}} });
                if (prompt.StartsWith("NUMA_GAP_CONFIRM",StringComparison.Ordinal))
                    return Reply(new { tests=new[]{new {from=1,to=2,causeQuote=Visible,resultQuote=Middle,
                        direct=true,necessary=true,experienced=true,mechanism="The obstruction is gone.",
                        alternative="A broken catch could also release the wheel."}} });
                return Reply(new { links=Array.Empty<object>() });
            }
            if (prompt.StartsWith("NUMA_CAUSE_TEST",StringComparison.Ordinal))
                return Reply(new { observed=new[]{1,2,3},tests=Enumerable.Range(1,2).Select(from=>
                    new { from,to=from+1,direct=true,necessary=true,mechanism="The movement transfers force.",
                        alternative="The wheel may have been loose." }) });
            return Reply(new { links=Enumerable.Range(1,2).Select(from=>
                new { from,to=from+1,reason="A release allows movement." }) });
        }
        private static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(
            JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
