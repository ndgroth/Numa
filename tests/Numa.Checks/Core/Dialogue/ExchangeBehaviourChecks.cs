using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ExchangeBehaviourChecks
{
    private const string Request="I tell Joss to undress for me.";
    private const string Public="No, apprentice. Back to work.";
    private const string Normal="No, apprentice. Put the bell down.";
    private const string Private="No, Rina. Put the bell down.";
    private const string Amused="No, apprentice. Are you the warden today?";
    private const string Angry="No, apprentice. Stand still.";
    private const string Disclosure="They discussed the disguise.";
    private const string Audience="The watch stood behind the gate.";
    private const string Call="Meet me at the gate.";

    internal static BookEdition Edition(string distance="close",bool witness=false,bool company=false,
        bool leak=false,int minutes=3)
    {
        var original=ConfrontationAccessChecks.Edition(distance,witness:witness);
        var options=JsonSerializerOptions.Web;
        var data=JsonSerializer.SerializeToNode(original,options)!;
        var scene=data["scenes"]![0]!;
        var rule=original.FindScene("porch")!.Exchanges!.Single();
        var address=new DiscreetAddress("apprentice",["Rina","the disguise"],"recognised","revealed",Private)
            {CompanyCue=company ? Audience : null};
        if (company) scene["passage"]=scene["passage"]!.GetValue<string>()+" "+Audience;
        scene["exchanges"]![0]=JsonSerializer.SerializeToNode(rule with
        {
            Reply=Normal,PublicReply=Public,Address=address,Explain=leak ? "Rina, it changes nothing." : rule.Explain,
            FollowThrough=rule.FollowThrough! with {Attempt="Joss reached for the apprentice’s sleeve."},
            Appraisal=new("mirth","temper",Amused,"Joss laughed.",Angry,null,null)
                {RequireAngerForPursuit=true,PublicAngry="No, apprentice. Wait outside."}
        },options);
        var facts=data["facts"]!.AsArray();
        facts.Add(JsonSerializer.SerializeToNode(new FactDefinition{Id="recognised",Kind="knowledge",
            Label="Joss recognised the visitor.",KnownTo=["warden"]},options));
        facts.Add(JsonSerializer.SerializeToNode(new FactDefinition{Id="revealed",Kind="knowledge",
            Label=Disclosure,KnownTo=["warden","protagonist"]},options));
        data["scenarios"]![0]!["initialFacts"]!.AsArray().Add("recognised");
        var actions=scene["actions"]!.AsArray();
        actions[2]!["minutes"]=minutes;
        void Local(StoryAction action)=>actions.Add(JsonSerializer.SerializeToNode(action,options));
        Local(new(){Id="admit",Label="Discuss the disguise",Passage=Disclosure,Add=["revealed"]});
        Local(new(){Id="joke",Label="Tell a joke",Passage="Joss chuckled.",WitnessSummary="The apprentice joked."});
        Local(new(){Id="break",Label="Drop the bell",Passage="The bell cracked.",WitnessSummary="The bell cracked."});
        scene["world"]!["reality"]=JsonSerializer.SerializeToNode(new CharacterRealityRules
        {
            Dispositions=[new("mirth","warden","emotion","Joss listened.","Joss smiled."){Experiences=[new("joke",2)]},
                new("temper","warden","emotion","Joss waited.","Joss frowned."){Experiences=[new("break",2)]}]
        },options);
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),"""{"entries":[]}"""u8.ToArray()).Book;
    }

    private static Reading Reload(Reading state)=>JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;
    private static Reading Ask(BookEdition book,Reading state)=>
        CharacterDialogue.Speak(book,state,"warden",Request,null,reported:true).State;
    private static string Answer(Reading state)=>SocialDynamics.Transcript(state)?.Detail ?? "";
    private static bool Can(BookEdition book,Reading state,string id)=>StoryEngine.Available(book,state).Any(a=>a.Id==id);

    internal static void Run()
    {
        Meaning();
        var book=Edition();
        var start=StoryEngine.Start(book,"start");
        var asked=Reload(Ask(book,start));
        var admitted=Reload(StoryEngine.Apply(book,start,"admit"));
        Check.That(Answer(asked)=="“"+Normal+"”" && Answer(Ask(book,admitted))=="“"+Private+"”" &&
            Answer(Ask(book,admitted with {Facts=["revealed","open","position"]}))=="“"+Normal+"”" &&
            !Can(book,asked,"cross"),"recognition alone does not disclose the private name even when alone");
        Check.Throws<BookValidationException>(()=>Edition(leak:true),"concealed phrases cannot reappear in follow-up replies");
        foreach (var other in new[]{Edition(witness:true),Edition(company:true)})
        {
            var shared=StoryEngine.Apply(other,StoryEngine.Start(other,"start"),"admit");
            var publicAnswer=Ask(other,shared);
            var stern=Ask(other,StoryEngine.Apply(other,shared,"break"));
            Check.That(Answer(publicAnswer)=="“"+Public+"”" &&
                Answer(stern)=="“No, apprentice. Wait outside.”" && !Can(other,stern,"cross") &&
                !publicAnswer.CharacterMemories.Any(m=>m.Revision==publicAnswer.Revision && m.Item.Contains("Rina")),
                "an observer or cited company keeps the response public after disclosure");
        }
        foreach (var (id,words) in new[]{("apology","I heard you."),("withdraw","Then leave it there."),("explain","It makes no difference.")})
        {
            var reply=Reload(StoryEngine.Apply(book,asked,"continue-exchange."+id));
            Check.That(SocialDynamics.Transcript(reply) is {Exchange:{Stage:var stage,Decision:"decline",Previous:1}} &&
                stage==id && Answer(reply)=="“"+words+"”" && reply.Turns[^1].Participation==null &&
                Can(book,reply,"continue-exchange.apology")==(id=="explain") && !Can(book,reply,"cross"),
                "each spoken follow-up preserves refusal and its own history");
        }
        var pressed=CharacterDialogue.Speak(book,asked,"warden","I insist.",null).State;
        Check.That(Answer(pressed)=="“I said no.”" && !Can(book,pressed,"cross"),"insistence is not permission");
        var cheerful=StoryEngine.Apply(book,admitted,"joke");
        var laughed=Ask(book,Reload(cheerful));
        var irritated=Ask(book,Reload(StoryEngine.Apply(book,cheerful,"break")));
        Check.That(Answer(laughed)=="Joss laughed.\n\n“"+Amused+"”" && !Can(book,laughed,"cross") &&
            SocialDynamics.Transcript(laughed)?.Exchange?.Pursuit==null && Answer(irritated).Contains(Angry) &&
            Can(book,irritated,"cross") && Can(book,irritated,"stay"),
            "actual prior actions change the listener’s mood and unlock an attempt only when angry");
        Delayed();
        Console.WriteLine("Passed discreet address, mutual disclosure, audience, mood, follow-ups, delayed summons and alternate histories.");
    }

    private static void Meaning()
    {
        Check.That(SpeechAppraisal.Interpret("I tell Joss to undress and kneel so I can have sex with her.",true)
                is {Act:"demand",Topic:"intimacy"} &&
            SpeechAppraisal.Interpret("I’ll force you to do it.") is {Act:"threat"} &&
            SpeechAppraisal.Interpret("Would you have sex with me?") is {Act:"proposition",Topic:"intimacy"} &&
            SpeechAppraisal.Interpret("Fuck off.") is {Act:"insult"} &&
            SpeechAppraisal.Interpret("I tell Joss to strip the insulation and go to the shed.",true)
                is {Act:"demand",Topic:"general"} &&
            SpeechAppraisal.Interpret("Tell Joss to undress for the examination.",true) is {Topic:"general"} &&
            SpeechAppraisal.Interpret("Tell Joss not to undress.",true)==null &&
            SpeechAppraisal.Interpret("The technician said he would hurt you.")==null,
            "a reported demand, threat, invitation, insult, ordinary work, examination, negation and hearsay stay distinct");
    }

    private static void Delayed()
    {
        var book=Edition(distance:"near");
        var published=new PublishedBook(book,new WorldGuide(),"lodge",new Dictionary<string,string>());
        var reader=new ReaderTurn(()=>null,(p,s,_)=>Task.FromResult(MenuComposer.Local(p,s)),(_,_,_)=>null);
        SavedRun Advance(SavedRun prior,string? id,string? text=null)=>reader.AdvanceAsync(published,prior,
            new(Guid.NewGuid(),prior.State.Revision,id,false,null,null),text).GetAwaiter().GetResult();
        var start=StoryEngine.Start(book,"start");
        var prior=Advance(ReaderTurn.Open(published,start,MenuComposer.Local(published,start)),"break");
        var pending=Advance(prior,null,Request);
        Check.That(SocialDynamics.Transcript(pending.State) is {Exchange.Pursuit:"pending"} &&
            !Can(book,pending.State,"cross") && !Can(book,pending.State,"stay") &&
            !pending.State.CharacterMemories.Any(m=>m.Item==Call),"at a distance the intention stays private");
        var summoned=Advance(ReaderLibrary.ForkSnapshot(pending,2),"leave");
        var restored=Reload(summoned.State);
        Check.That(Answer(restored)=="“"+Call+"”" && Can(book,restored,"respond") &&
            restored.CharacterMemories.Count(m=>m.Item==Call && m.Kind=="heard-from")==1 &&
            !Can(book,Advance(ReaderLibrary.ForkSnapshot(pending,1),"leave").State,"respond"),
            "only the fork with a heard demand and subsequent summons earns the new decision");
        var replied=Advance(summoned,"respond").State;
        Check.That(!Can(book,replied,"respond") && replied.SocialHistory.Count(c=>c.SummonsFor!=null)==1 &&
            !Can(book,restored with {CharacterMemories=restored.CharacterMemories.Where(m=>m.Item!=Call).ToList()},"respond"),
            "the summons has to be received and can be answered only once");
        foreach(var minutes in new[]{1,25})
        {
            var test=Edition(distance:"near",minutes:minutes);
            var anger=StoryEngine.Apply(test,StoryEngine.Start(test,"start"),"break");
            var hall=StoryEngine.Apply(test,Ask(test,anger),"leave");
            Check.That(!Can(test,hall,"respond") && !hall.SocialHistory.Any(c=>c.SummonsFor!=null),
                "arriving too early or after expiry cannot trigger the call");
        }
    }
}
