using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SourceStorageChecks
{
    private const string Opening="In the workshop Mira stood at the bench beside Lin. A red button lay by her hand.";
    private const string Reveal="A moment later Mira took a ticket out of her apron.";
    private const string Later="Back in her room the next morning, Mira stood in her nightdress.";

    public static async Task RunAsync()
    {
        var source=new ImportedBook("workshop.pdf","closet",2,[
            new(1,"Saturday",[new("opening",1,1,Opening),new("ticket",1,1,Reveal)]),
            new(2,"Sunday",[new("room",2,2,Later)])],[]);
        CastProfile Person(string id,string name)=>new(id,name,[name],name,"","",[new("opening",Opening)]);
        AdaptedScene Scene(int order,int chapter,string person,string location,string paragraph,string focus)=>new(
            order,chapter,person,"At the bench",location,focus,[],[],[new(paragraph,focus)],[],[new("Continue","The day went on.","",null,null,"","")])
            {WorldPrepared=true,PlaceId=location};
        var first=Scene(1,1,"mira","workshop","opening",Opening);
        first=first with {Details=[new("prop","red button","The small button is red.","source",[new("opening","A red button lay by her hand.")])]};
        var draft=new StudioDraft(new("1911","A workshop",["Follow the period."],[],[new("opening",Opening)]),
            [Person("mira","Mira"),Person("lin","Lin")],[first,Scene(1,1,"lin","workshop","opening",Opening),Scene(2,2,"mira","bedroom","room",Later)]);
        var root=Directory.CreateTempSubdirectory("numa-source-storage-");
        try
        {
            var planner=new Reviewer();
            var cache=Path.Combine(root.FullName,"cache");
            var revised=await TransferPreparation.RefreshSourceAsync(draft,source,planner,cache);
            Check.That(revised.SourceReviewVersion==TransferPreparation.SourceReviewVersion &&
                revised.Scenes[0].StorageEvidence.Single()==new CitedStorage("apron pocket",new("ticket",Reveal)) &&
                revised.Scenes.Skip(1).All(s=>s.Containers.Count==0),"a later reference to worn storage applies to its owner in a continuous encounter only");
            var calls=planner.Calls;
            await TransferPreparation.RefreshSourceAsync(draft,source,planner,cache);
            Check.That(planner.Calls==calls,"replaying an identical source scan reuses its plan and review");
            var denied=await TransferPreparation.RefreshSourceAsync(draft,source,new Reviewer(accept:false),Path.Combine(root.FullName,"denied"));
            Check.That(denied.SourceReviewVersion==TransferPreparation.SourceReviewVersion && denied.Scenes.All(s=>s.Containers.Count==0),
                "a reviewed empty storage result is distinct from an unfinished scan");
            var path=Path.Combine(root.FullName,"edition");
            EditionCompiler.Write(path,"the-button","1.0","The button","Writer",revised,source,["mira","lin"]);
            var book=new BookCatalog(path).Current("the-button");
            var start=book.StartReading("as-mira");
            var preview=PreviewNavigation.Open(book,start);
            var step=await PreviewNavigation.AdvanceAsync(book,preview,null,"put the red button in my pocket",()=>null);
            Check.That(step.State.PersonalItems.Single() is {Name:"red button",HolderId:"mira",Container:"apron pocket"} &&
                !book.Scene(start.SceneId).Passage.Contains("ticket") && book.Scene(start.SceneId).Containers.SequenceEqual(["apron pocket"]),
                "stowing works offline before the reveal without importing the future contents into the scene");
            var later=StoryEngine.Apply(book.Book,step.State,StoryEngine.Available(book.Book,step.State).First(a=>a.To!=null).Id);
            Check.That(book.Scene(later.SceneId).Containers.Count==0,"Sunday's outfit supplies no inferred apron pocket");
        }
        finally {root.Delete(true);}
    }

    private sealed class Reviewer(bool accept=true):IStoryProvider
    {
        public bool Enabled=>true;
        public int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            object answer;
            if(prompt.Contains("NUMA_SOURCE_HANDOFF_REVIEW",StringComparison.Ordinal))
                answer=new {accepted=Array.Empty<int>(),acceptedStorage=accept?new[]{0}:[]};
            else
            {
                var targets=data.GetProperty("storageTargets");
                var value=new {paragraph="ticket",quote=Reveal,person="mira",place="workshop",container="apron pocket",scenes=new[]{0}};
                var first=data.GetProperty("chapter").GetInt32()==1;
                if(first)Check.That(targets.EnumerateArray().Any(t=>t.GetProperty("person").GetString()=="mira" &&
                    t.GetProperty("place").GetString()=="workshop"),"the source check identifies eligible target encounters");
                answer=new {transfers=Array.Empty<object>(),storage=first?new[]{value}:[]};
            }
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer));
        }
    }
}
