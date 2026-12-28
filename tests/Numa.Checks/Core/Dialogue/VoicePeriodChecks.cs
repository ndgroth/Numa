using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    internal static async Task VoicesAsync()
    {
        var (source,original)=PrivateFixture();
        var room=original.Scenes[1];
        var booth=room with {Speech=[],Choices=[room.Choices[0],room.Choices[^1]],
            Participants=room.Participants.Select(p=>p with {CanConverse=p.PersonId=="roy"}).ToList()};
        var draft=original with
        {PrivateDecisions=null,Scenes=[original.Scenes[0],booth,original.Scenes[2],original.Scenes[3]]};
        const string prefix="voicePeriod.roy.";
        Dictionary<string,StringValues> fields=new()
        {
            [prefix+"cue"]="Roy replied to Ina.",[prefix+"last"]="4",[prefix+"aim"]="probe",
            [prefix+"address"]="singer",[prefix+"withheld"]="the star\nMarjorie",
            [prefix+"rebuke"]="No, singer. I will decide.",[prefix+"deflect"]="No, singer. Have we changed places?",
            [prefix+"warning"]="No. Stop pushing.",[prefix+"gesture"]="Roy raised an eyebrow.",
            [prefix+"recall"]="I remember what you asked.",[prefix+"repair"]="Thank you. My answer stands.",
            [prefix+"mode"]="approve",[prefix+"reviewed"]="yes"
        };
        var saved=await EditPrivateSceneAsync(draft,source,1,fields);
        Check.That(saved.Form.Contains(prefix+"recall") && saved.Reopened.Contains("Have we changed places?") &&
            saved.Book.FormatVersion==BookEdition.DeliberationFormat &&
            saved.Book.ConversationVoices is [{ActorId:"roy",FirstChapter:2,LastChapter:4}] &&
            saved.Book.Scenes.Any(s=>s.VoiceFor("roy")!=null),
            "Studio compiles approved periods and reopens them with their private safeguards");
        var approved=VoiceEdit.Apply(draft,1,new FormCollection(fields));
        var stale=approved with {Scenes=[..approved.Scenes]};
        stale.Scenes[1]=booth with {Passage=booth.Passage+" The light went out."};
        Check.Throws<InvalidDataException>(()=>ReviewedVoice.Compile(stale),"voice review expires with the supporting passage");
        var removed=await EditPrivateSceneAsync(approved,source,1,new(){[prefix+"mode"]="withdraw"});
        Check.That(removed.Book.ConversationVoices==null && !removed.Reopened.Contains("Have we changed places?"),
            "withdrawing a period removes the active listener voice");
        VoiceReader();
        Console.WriteLine("Passed listener period approval, appraisal, spontaneous reminders, identity, changed audience, reload and repair.");
    }

    private static void VoiceReader()
    {
        const string reminder="You asked me for something before. Do you remember my answer?";
        const string repair="Thank you. I’m still saying no.";
        const string request="I tell Joss to yield the glintwheel.";
        var voice=new ConversationVoice("warden","protagonist",1,2,"porch",
            "Joss and Rina stood close together at the lodge.","probe","No, apprentice. Wait.",
            "No, apprentice. Whose shift is it?","I said no. Step back.","Joss raised a hand.",reminder,repair,"apprentice",["Rina"]);
        BookEdition Make(ConversationVoice profile,bool crowd=false,bool blocked=false,int format=BookEdition.DeliberationFormat)
        {
            var template=ConfrontationAccessChecks.Edition();
            var data=JsonSerializer.SerializeToNode(template,JsonSerializerOptions.Web)!;
            data["formatVersion"]=format;
            data["conversationVoices"]=JsonSerializer.SerializeToNode(new[]{profile},JsonSerializerOptions.Web);
            var porch=data["scenes"]![0]!;
            porch["exchanges"]=null;
            foreach (var scene in data["scenes"]!.AsArray())
                foreach (var action in scene!["actions"]!.AsArray()) action!["exchangeRequires"]=null;
            var hall=data["scenes"]![2]!;
            if (crowd)
            {
                hall["people"]!.AsArray().Add(JsonSerializer.SerializeToNode(new ScenePerson
                    {Id="observer",Name="Kit",HearsSpeech=true,ObservesActions=true},JsonSerializerOptions.Web));
                hall["actions"]![0]!["label"]="Show Kit out";
                hall["actions"]![0]!["passage"]="Rina opened the door.";
                hall["world"]=new System.Text.Json.Nodes.JsonObject
                {
                    ["reality"]=JsonSerializer.SerializeToNode(new CharacterRealityRules
                    {Encounters=[new("departure","observer","exit","Kit left the hall."){ActionId="respond"}]},JsonSerializerOptions.Web)
                };
            }
            if (blocked) hall["communication"]=JsonSerializer.SerializeToNode(
                new Dictionary<string,CommunicationProfile>{{"warden",new(){Speaks=[],Understands=[]}}},JsonSerializerOptions.Web);
            return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),"""{"entries":[]}"""u8.ToArray()).Book;
        }
        Check.Throws<BookValidationException>(()=>Make(voice with {Recall="Rina, remember?"}),"later interventions cannot leak a name");
        Check.Throws<BookValidationException>(()=>Make(voice,format:57),"older formats cannot silently start initiating speech");
        var book=Make(voice);
        var published=new PublishedBook(book,new WorldGuide(),"lodge",new Dictionary<string,string>());
        var reader=new ReaderTurn(()=>null,(p,s,_)=>Task.FromResult(MenuComposer.Local(p,s)),(_,_,_)=>null);
        var initial=StoryEngine.Start(book,"start");
        var opened=ReaderTurn.Open(published,initial,MenuComposer.Local(published,initial));
        SavedRun Advance(SavedRun prior,string? id,string? text=null)=>reader.AdvanceAsync(published,prior,
            new(Guid.NewGuid(),prior.State.Revision,id,false,null,null),text).GetAwaiter().GetResult();
        var demand=Advance(opened,null,request);
        Check.That(SocialDynamics.Transcript(demand.State) is {Exchange:{Tactic:"deflect",Intention:"revisit"}} &&
            demand.Moments[^1].Text.Contains(voice.Deflect) && demand.Moments[^1].Text.Contains(voice.Gesture),
            "a new noun can elicit a context-specific refusal without an authored command");
        var arrived=Advance(demand,null,"Leave for the hall");
        var saved=ReaderLibrary.ForkSnapshot(arrived,2);
        Check.That(SocialDynamics.Transcript(saved.State) is {ReminderFor:1} &&
            saved.Moments[^1].Text.Contains(reminder) && saved.Moments[^1].Menu is {Count:<=4} menu &&
            menu.Any(c=>c.Id=="continue-exchange.apology") &&
            saved.State.CharacterMemories.Count(m=>m.Item==reminder && m.Kind=="heard-from")==1,
            "the speaker can raise the subject first, with real attribution and a playable response");
        var responded=Advance(saved,"continue-exchange.apology");
        Check.That(responded.Moments[^1].Text.Contains(repair) &&
            responded.State.Turns[^1].Participation==null && responded.State.Minute==saved.State.Minute,
            "a later apology acknowledges the refusal without granting any action");
        foreach (var visit in new[]{opened,Advance(demand,"continue-exchange.withdraw"),Advance(demand,"continue-exchange.apology")})
            Check.That(SocialDynamics.Transcript(Advance(visit,null,"Leave for the hall").State)?.ReminderFor==null,
                "skipping, retracting or apologising prevents the later intervention");
        Reading Trial(BookEdition title,string words=request)
        {
            var first=StoryEngine.Start(title,"start");
            return CharacterDialogue.Speak(title,first,"warden",words,null,reported:words==request).State;
        }
        foreach(var gated in new[]{Make(voice with {PrivateReminder=true},crowd:true),Make(voice,blocked:true),
            Make(voice with {RetentionMinutes=3}),Make(voice with {Aim="distance"}),Make(voice with {LastChapter=1})})
            Check.That(SocialDynamics.Transcript(StoryEngine.Apply(gated,Trial(gated),"leave"))?.ReminderFor==null,
                "privacy, language, expiry, avoidance and an ended period are independently effective");
        var stripped=demand.State with {CharacterMemories=demand.State.CharacterMemories.Where(m=>m.Kind!="heard-from").ToList()};
        Check.That(SocialDynamics.Transcript(StoryEngine.Apply(book,stripped,"leave"))?.ReminderFor==null,
            "a plan without its paired speech evidence cannot act");
        var support=Make(voice with {Aim="support"});
        var discreet=Make(voice with {PrivateReminder=true},crowd:true);
        var waiting=StoryEngine.Apply(discreet,Trial(discreet),"leave");
        var alone=StoryEngine.Apply(discreet,waiting,"respond");
        Check.That(SocialDynamics.Transcript(waiting)==null &&
            SocialDynamics.Transcript(alone)?.ReminderFor==1 &&
            !alone.CharacterMemories.Any(m=>m.CharacterId=="observer" && m.Item==reminder),
            "a postponed initiative can resume when a witness leaves without giving them the words");
        var intervening=CharacterDialogue.Speak(book,demand.State,"warden","I confess I lost my ticket.",null).State;
        var resumed=StoryEngine.Apply(book,intervening,"leave");
        Check.That(SocialDynamics.Transcript(resumed)?.ReminderFor==demand.State.Revision &&
            StoryEngine.Available(book,resumed).Any(a=>a.Id=="continue-exchange.apology"),
            "an unrelated confession cannot displace an outstanding concern or inherit its follow-ups");
        var legacy=ConfrontationAccessChecks.Edition();
        var threatened=Trial(legacy,"If you refuse I’ll hurt you.");
        var clarified=CharacterDialogue.Speak(legacy,threatened,"warden","I was bluffing.",null).State;
        Check.That(SocialDynamics.Transcript(threatened)?.Exchange is {Act:"threat",Intention:"reassert"} &&
            SocialDynamics.Transcript(clarified)?.Exchange is {Stage:"explain",Decision:"decline"} &&
            SocialDynamics.Transcript(StoryEngine.Apply(legacy,clarified,"leave"))?.ReminderFor==clarified.Revision &&
            SocialDynamics.Transcript(StoryEngine.Apply(legacy,StoryEngine.Apply(legacy,threatened,
                "continue-exchange.withdraw"),"leave"))?.ReminderFor==null,
            "an unprofiled listener can remember a threat without treating a later disclaimer as proof");
        var alias=Make(voice with {ListenerName="Kitten",ListenerWithheld=["Joss"],Gesture="A hand went up."});
        var start=StoryEngine.Start(alias,"start");
        Check.That(alias.FindScene("porch")!.At(start).People.Single().Name=="Kitten" &&
            CharacterDialogue.Speak(alias,start,"warden","I tell Kitten to wait.",null,reported:true).State
                .CharacterMemories.All(m=>m.SubjectName!="Joss"),
            "an approved contact name is used in the visit and the remembered exchange");
        Check.Throws<InvalidOperationException>(()=>Trial(alias),"an unavailable canonical alias cannot be used to address the listener");
        Check.That(SocialDynamics.Transcript(Trial(support))?.Exchange?.Tactic=="help" &&
            SocialDynamics.Transcript(Trial(book,"I sometimes imagine taking the wheel."))?.Exchange is
                {Decision:"acknowledge",Intention:null} &&
            SocialDynamics.Transcript(Trial(book,"If you loved me you'd hand it over."))?.Exchange?.Tactic=="warn" &&
            SocialDynamics.Transcript(Trial(book,"I guarantee I can lift it."))?.Exchange?.Tactic=="verify" &&
            SocialDynamics.Transcript(Trial(book,"Je vais te frapper."))?.Exchange?.Tactic=="warn",
            "a helpful relationship, an imagining, leverage, a boast and a threat produce different reactions");
    }
}
