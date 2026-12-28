using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class IndirectCommandChecks
{
    private const string Body="uncoil the rope and go down on all four so I can check the deck";
    private const string Request="I tell Echo to "+Body;

    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-reported-");
        try
        {
            var catalog=CommunicationChecks.WriteCatalog(root.FullName);
            var book=catalog.Current("landing");
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (offline,menu)=ProviderStub.Services(http,false);
            var store=new MemoryStore();
            const string owner="reports";
            var reader=new ReaderLibrary(catalog,store,new TestIdentity(owner),offline,menu);
            var view=await reader.StartAsync(book.Book.Id);
            var start=PreviewNavigation.Open(book,book.StartReading(null));
            var result=await reader.CustomAsync(view.Id,view.Revision,Request,view.SubmissionId);
            var retry=await reader.CustomAsync(view.Id,view.Revision,Request,view.SubmissionId);
            var saved=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(
                (await store.GetAsync(owner,view.Id)).Save))!;
            var spoken=saved.State.Turns.Single();
            Check.That(result.Revision==1 && retry.Revision==1 && saved.State.SceneId==start.State.SceneId &&
                saved.State.Facts.SequenceEqual(start.State.Facts) && saved.State.PersonalItems.Count==0 &&
                spoken is { ActionId:"speak-to-character",ReportedSpeech:true,Participation:null } &&
                spoken.Passage.StartsWith(Request,StringComparison.Ordinal) &&
                spoken.Speech?.All(s=>s.CharacterId!="protagonist")!=false &&
                saved.Moments[^1].Sequence==null && saved.Moments[^1].Detour==null,
                "one command creates one speech turn with no quoted player words, queued action or permission");
            Check.That(saved.State.CharacterMemories.Any(m=>m.CharacterId=="echo" &&
                m.SubjectId=="protagonist" && m.Kind=="heard-from" && m.Item==Request && m.Language=="Lume" && m.ReportedSpeech) &&
                saved.State.CharacterMemories.All(m=>m.CharacterId!="visitor" || m.Item!=Request) &&
                CharacterDialogue.ReportedBody(Request)==Body,
                "the actual listener hears the entire report and only its positive body is available for appraisal");
            Check.That(saved.State.CharacterMemories.Where(m=>m.Item==Request).All(m=>m.ReportedSpeech &&
                !KnowledgeHistory.Describe(saved.State,m).Contains('“')),
                "recall preserves reported wording for the speaker, recipient and any listeners");
            Check.Throws<InvalidOperationException>(()=>ReaderIntentions.FollowUp(book.Scene(saved.State.SceneId),
                saved.State,"Repeat my question"),"a reported instruction cannot become a quotation through repetition");
            var replay=await PreviewNavigation.AdvanceAsync(book,start,null,Request,()=>null);
            Check.That(replay.State.Turns.Single().ReportedSpeech && replay.Moments[^1].Text==result.History[^1].Text,
                "the reader and Studio preserve the same reported command");
            foreach(var text in new[]{"Tell Echo to look up and hold the line.",
                "I tell Echo in Lume to wait and stay with me.","Order Echo to open the box and look inside.",
                "I instruct Echo not to touch my coat.","Je dis à Echo de fermer le livre et de partir.",
                "J’ordonne à Echo d’ouvrir la boîte."})
            {
                var delivered=await PreviewNavigation.AdvanceAsync(book,start,null,text,()=>null);
                Check.That(delivered.State.Turns is [{ReportedSpeech:true}] &&
                    delivered.State.Turns[0].Passage.StartsWith(text,StringComparison.Ordinal) &&
                    delivered.State.CharacterMemories.Any(m=>m.CharacterId=="echo" && m.Kind=="heard-from" && m.Item==text),
                    "the report retains the original language, negative wording, pronouns and address");
            }
            Check.That(CharacterDialogue.ReportedBody("Tell Echo not to touch it.")==null &&
                CharacterDialogue.ReportedBody("Tell Echo to never touch it.")==null &&
                CharacterDialogue.ReportedBody("Tell Echo, put it down.")==null,
                "negative instructions and direct speech are never offered as positive command bodies");
            foreach(var text in new[]{"Tell Echo, Take it and go.","Tell Echo, “Take it and go.”"})
            {
                var direct=await PreviewNavigation.AdvanceAsync(book,start,null,text,()=>null);
                Check.That(direct.State.Turns is [{ReportedSpeech:false,Speech.Count:>0}] &&
                    direct.State.Turns[0].Passage.StartsWith("“Take it and go.”",StringComparison.Ordinal),
                    "a supplied direct quotation remains a direct quotation");
            }
            await Check.ThrowsAsync<ClarificationNeeded>(()=>reader.CustomAsync(view.Id,result.Revision,"Ask Echo to wait"),
                "asking still proposes exact words for confirmation");
            var (enabled,_)=ProviderStub.Services(http,true);
            var live=new ReaderLibrary(catalog,store,new TestIdentity(owner),enabled,menu);
            foreach(var text in new[]{"Tell Nobody to stop and go.","Tell Rei to follow me.",
                "Tell Echo in Tun to go.","Tell Echo and Kit to wait.","Tell Echo to leave and I open the box.",
                "Tell Echo to leave; follow Spark.","Tell Echo to leave, then I follow Spark.",
                "Tell Echo to leave only if he agrees.","Tell Echo to wait without being seen.","Tell Echo to"})
                await Check.ThrowsAsync<InvalidOperationException>(()=>live.CustomAsync(view.Id,result.Revision,text),
                    "unavailable, ambiguous and separately constrained commands cannot fall through to a writer");
            Check.That(provider.Calls==0 && (await reader.GetAsync(view.Id)).Revision==result.Revision,
                "invalid recipients and mixed player actions do not cost a request or advance history");
            Addresses();
            await PendingAnswerAsync();
            Console.WriteLine("Passed reported commands, listener and language checks, aliases, compound intent, direct speech, pending answers and reload.");
        }
        finally {root.Delete(true);}
    }

    private static void Addresses()
    {
        var scene=new Scene {People=[
            new(){Id="first",Name="Ren Hale",Aliases=["Ren","the helmsman"],CanConverse=true},
            new(){Id="second",Name="Ren Path",Aliases=["Ren"],CanConverse=true}]};
        var state=new Reading();
        Check.That(CharacterDialogue.ReportedRecipient(scene,state,"Tell the helmsman to let me pass.").Target=="first" &&
            CharacterDialogue.ReportedRecipient(scene,state,"Tell Ren Path to let me pass.").Target=="second",
            "a unique role alias and the longer of two names identify the intended listener");
        try
        {
            CharacterDialogue.ReportedRecipient(scene,state,"Tell Ren to find my bag and bring it here.");
            throw new InvalidOperationException("The shared name selected a listener.");
        }
        catch (ClarificationNeeded e)
        {
            Check.That(e.Options.Count==2 && e.Options.Select(x=>CharacterDialogue.ReportedRecipient(scene,state,x).Target)
                .Distinct().Count()==2 && e.Options.All(x=>x.EndsWith(" to find my bag and bring it here.") && !x.Contains('“')),
                "a shared alias offers resubmittable reports without changing the instructions");
        }
    }

    private static async Task PendingAnswerAsync()
    {
        var book=AnswerMeaningChecks.Edition("compass","Which way did they go?",["To the west."],["To the east."]);
        var published=new PublishedBook(book,new WorldGuide(),"compass",new Dictionary<string,string>());
        var pending=PreviewNavigation.Open(published,StoryEngine.Apply(book,StoryEngine.Start(book),"listen"));
        var answer=await PreviewNavigation.AdvanceAsync(published,pending,null,"I tell Iris to the west.",()=>null);
        var other=await PreviewNavigation.AdvanceAsync(published,pending,null,"I tell Iris to take the stairs and wait.",()=>null);
        Check.That(!answer.State.Turns[^1].ReportedSpeech && SocialDynamics.Transcript(answer.State)?.Key=="left" &&
            other.State.Turns[^1].ReportedSpeech && other.State.SocialHistory.Last(h=>h.Inquiry!=null).Response=="pending",
            "only a complete pending answer uses the authored answer route");
    }
}
