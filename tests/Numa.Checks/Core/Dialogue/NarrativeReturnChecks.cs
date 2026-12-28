using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    internal static async Task NarrativeReturnAsync()
    {
        const string closing="Close the log";
        const string memory="She had called it off herself. For once she was glad of the blank space.";
        var (source,draft)=Fixture();
        var later=draft.Scenes[1];
        var fields=new Dictionary<string,Microsoft.Extensions.Primitives.StringValues>
        {
            ["directionEvidence"]="0", ["directionCue"]="the studio log", ["style.phase"]="encounter",
            ["returnFrom"]="1/"+draft.Scenes[0].Choices.FindIndex(c=>c.Label==Withdraw),
            ["returnTo"]="0", ["returnText"]=memory, ["returnReview"]="yes",
            ["return.phase"]="aftermath",["return.attention"]="a missing detail"
        };
        EditorialDirection Read()=>SceneDirectionEdit.Read(later,new FormCollection(fields),later.Passage,draft)!;
        var direction=Read();
        fields["return.detail"]="source level";
        Check.Throws<InvalidDataException>(()=>Read(),"a return cannot change the approved detail level");
        draft.Scenes[1]=later with {Direction=direction};
        var problems=EditionCompiler.Check(draft,source,["ina"]);
        Check.That(problems.Count==0,string.Join(" ",problems));
        var package=EditionCompiler.Rehearse(draft,source,["ina"]);
        var book=package.Book;
        var published=new PublishedBook(book,new(),"portrait",new Dictionary<string,string>());
        var start=PreviewNavigation.Open(published,package.StartReading(book.Scenarios.Single().Id));
        Task<SavedRun> Type(SavedRun run,string label)=>PreviewNavigation.AdvanceAsync(published,run,null,label,()=>null);
        static SavedRun Load(SavedRun value)=>JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(value))!;
        var agreed=await Type(start,Accept);
        var stopped=Load(await Type(await Type(agreed,Withdraw),Leave));
        var skipped=Load(await Type(agreed,Leave));
        var scene=book.FindScene(stopped.State.SceneId)!;
        VoiceSample Delivery(SavedRun save)=>NarrationPatterns.Context(book,scene,save.State,scene.Passage,"She waited.","ordinary");
        Check.That(book.FormatVersion==BookEdition.MotiveFormat && Delivery(stopped).Techniques?["phase"]=="aftermath" &&
            Delivery(skipped).Techniques?["phase"]=="encounter","the actual path controls the pace and emphasis");
        var recalled=Load(await Type(stopped,closing));
        var ordinary=Load(await Type(skipped,closing));
        Check.That(recalled.State.Turns[^1].Passage==ordinary.State.Turns[^1].Passage+"\n\n"+memory &&
            recalled.Moments[^1].Text.Contains(memory) && !ordinary.Moments[^1].Text.Contains(memory),
            "the optional paragraph depends on the earlier choice and survives a save");
        var temp=Directory.CreateTempSubdirectory("numa-narrative-return-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("return"),writer,menus);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            foreach(var label in new[]{Accept,Withdraw,Leave,closing})
                view=await reader.CustomAsync(view.Id,view.Revision,label,view.SubmissionId);
            var trace=reader.ReviewDecisions(await reader.GetAsync(view.Id)).Trace(2);
            Check.That(trace.Steps.Any(s=>s.Turn==4) && provider.Calls==0,"the reader journal links the actual decision and return");
        }
        finally {temp.Delete(true);}
        book.EventRules.Add(new("hidden",null,"roy",scene.Id,"An unobserved decision.")
            {Discoveries=[new(scene.Id,memory)]});
        Check.That(!scene.Direction!.Return!.CanRehearse(book,scene,scene.Direction.Cue,stopped.State) &&
            Delivery(stopped).Techniques?["phase"]=="encounter","a concealed event cannot surface in the paragraph or its delivery");
        draft.Scenes[0].Choices.Reverse();
        Check.That(EditionCompiler.Check(draft,source,["ina"]).Count>0,"edited decisions invalidate prior review");
        Check.Throws<InvalidDataException>(()=>EditionCompiler.Rehearse(draft,source,["ina"]),"changed source blocks rehearsal");
        Console.WriteLine("Passed Studio narrative returns, resolved pacing, authored reflection, skip, reload, stale choices and reader journal.");
    }
}
