using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DialoguePrivacyChecks
{
    internal static async Task RunAsync()
    {
        const string report="I tell Joss to undress for me.";
        const string target="warden";
        const string other="observer";
        var book=ExchangeBehaviourChecks.Edition(witness:true);
        var initial=StoryEngine.Start(book,"start");
        var scene=book.FindScene(initial.SceneId)!;
        var viewer=scene.ViewpointId;
        var actor=scene.People.Single(p=>p.Id==target);
        var third=scene.People.Single(p=>p.Id==other);
        Check.That(actor.SubjectName=="Rina" && third.SubjectName=="Rina",
            "fixture has a withheld canonical name in both fallback labels");
        Reading Speak(Reading state)=>CharacterDialogue.Speak(book,state,target,report,null,reported:true).State;
        static Reading Reload(Reading state)=>JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        var heard=Reload(Speak(initial));
        Check.That(heard.CharacterMemories.Any(m=>m.CharacterId==target && m.SubjectId==viewer &&
                m.Kind=="heard-from" && m.SubjectName=="apprentice" && m.ReportedSpeech && m.Item==report) &&
            heard.CharacterMemories.Any(m=>m.CharacterId==target && m.SubjectId==viewer &&
                m.Kind=="said-to" && m.SubjectName=="apprentice") &&
            heard.CharacterMemories.Any(m=>m.CharacterId==other && m.SubjectId==viewer &&
                m.Kind=="overheard-speech" && m.SubjectName==null && m.Item==report) &&
            !heard.CharacterMemories.Any(m=>m.SubjectId==viewer && m.SubjectName=="Rina"),
            "an instruction, its reply and bystander memories cannot expose a withheld speaker name");
        Reading KnownAs(string name)=>initial with
        {
            ExperienceHistory=[new(0,0,scene.Id,other,"person","identity","recognized",name){SubjectId=viewer}]
        };
        Check.That(Speak(KnownAs("the visitor")).CharacterMemories.Any(m=>m.CharacterId==other &&
                m.SubjectId==viewer && m.SubjectName=="the visitor") &&
            !Speak(KnownAs("Rina")).CharacterMemories.Any(m=>m.SubjectId==viewer && m.SubjectName=="Rina"),
            "a bystander's own safe alias survives while a private identity detail stays protected");
        var publicVisit=Speak(StoryEngine.Apply(book,initial,"admit"));
        Check.That(publicVisit.CharacterMemories.All(m=>m.SubjectId!=viewer || m.SubjectName!="Rina"),
            "a disclosed identity stays out of an exchange in company");
        var alone=ExchangeBehaviourChecks.Edition();
        var shared=StoryEngine.Apply(alone,StoryEngine.Start(alone,"start"),"admit");
        var privateVisit=CharacterDialogue.Speak(alone,shared,target,report,null,reported:true).State;
        Check.That(privateVisit.CharacterMemories.Any(m=>m.CharacterId==target && m.SubjectId==viewer &&
            m.SubjectName=="Rina" && m.Kind=="heard-from"),"the private name is available only in the authorised private encounter");

        using var provider=new ProviderStub();
        using var http=new HttpClient(provider);
        var (writer,_)=ProviderStub.Services(http,true);
        var published=new PublishedBook(book,new WorldGuide(),"identity",new Dictionary<string,string>());
        var opening=StoryEngine.Available(book,initial).Single(a=>a.Interaction?.Target==target && !a.Interaction.Mode.Signal);
        var local=StoryEngine.Apply(book,initial,opening.Id);
        var speaking=SocialInteractions.BeforeReply(local,opening);
        Check.That(speaking!=null && CharacterDialogue.CanReply(scene,speaking,target,out _),
            "the ordinary suggested conversation otherwise qualifies for a model response");
        Check.That(await writer.ReactionAsync(published,speaking!,actor,opening.Interaction!.Words)==null &&
            await writer.ReplyAsync(published,speaking!,actor,opening.Interaction.Words)==null && provider.Calls==0,
            "the shared reaction boundary protects direct and suggested dialogue before provider access");
        var reader=new ReaderTurn(()=>writer,(p,s,_)=>Task.FromResult(MenuComposer.Local(p,s)),(_,_,_)=>null);
        var save=ReaderTurn.Open(published,initial,[ChoiceCard.From(opening)]) with
        {Generation=new(GenerationMode.FullyDynamic,1,100){DiscoverActions=true}};
        var full=ReaderTurn.Open(published,initial,StoryEngine.Available(book,initial)
            .Where(a=>a.Interaction==null).Take(3).Append(opening).Select(ChoiceCard.From).ToList());
        Check.That(full.Moments[^1].Menu?.Count==4 && !StoryWriter.CanDiscover(published,full) &&
            !SocialInteractions.ValidQuestion(book,scene,initial,actor,"Did you recognise Rina?",scene.Passage),
            "a protected conversation cannot fund discovery or replay a previously proposed question");
        var result=await reader.AdvanceAsync(published,save,new(Guid.NewGuid(),0,opening.Id,false,null,null),
            null,GenerationMode.FullyDynamic);
        Check.That(provider.Calls==0 && SocialDynamics.Transcript(result.State)?.Detail==SocialDynamics.Transcript(local)?.Detail,
            "fully dynamic discovery keeps the local reply and does not transmit a protected identity");
        Console.WriteLine("Passed discreet dialogue attribution, individual aliases and protected provider entry points.");
    }
}
