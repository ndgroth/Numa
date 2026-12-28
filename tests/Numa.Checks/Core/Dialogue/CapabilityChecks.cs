using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class CapabilityChecks
{
    private const string Injured="The loss of rotation in Finn’s hand was permanent.";
    private const string Tether="A removable tether held his sleeve.";
    private const string Admission="I cannot turn a valvir on my own.";
    private const string Request="Leave the valvir to me.";
    private const string Refusal="No. You can wait your turn.";
    private const string Dismissal="No. You just told me that you need help with it.";
    private const string Listener="operator";
    private const string Origin="clinic";
    private const string Work="platform";
    private const string Key="solo-valvir-turn";
    private const string Rotate="rotate";
    private const string Actor="protagonist";

    private static BookEdition Edition()
    {
        var limit=new CapabilityLimit("permanent",Injured,SourceScene:Origin)
        {
            RequiresVisit=true,Disclosure=new(Listener,Admission,Work)
        };
        var capability=new ClaimCapability(Key,[limit,new("temporary",Tether,"bound","released")]);
        var rule=new ExchangeRule(Listener,Tether,"demand","expression",Refusal,"No. Wait your turn.",null,
            "I said no.","I heard you.","Then leave it there.","It makes no difference.","No, that’s enough.")
        {
            Expression=Request,Appraisal=new(null,null,"No, how very grand.","Jo grinned.","No. Stand back.",
                Dismissal,capability)
        };
        var book=new BookEdition
        {
            Id="rail",Edition="1.0",FormatVersion=BookEdition.ExchangeFormat,Title="Last cable car",
            Author="Writer",Description="A crossing",Cover="cover.png",StartScene=Origin,
            NarrativeStyle=new(){Perspective="Third person",Tense="Past",Tone="Quiet"},IncidentalPolicy=new(),
            Characters=[new(){Id=Actor,Name="Finn"},new(){Id=Listener,Name="Jo"}],
            Facts=[
                new(){Id="bound",Kind="condition",Label="The tether is in place.",KnownTo=[Actor]},
                new(){Id="released",Kind="event",Label="The tether came off.",KnownTo=[Actor]},
                new(){Id="shared",Kind="knowledge",Label="Jo has read the restriction.",KnownTo=[Listener]}],
            Situations=[new("strength",Actor,"Available effort"){InitialValue=2,Minimum=0,Maximum=8,KnownTo=[Actor]}],
            Scenarios=[
                new(){Id="early",Title="After the accident",Scene=Origin,InitialFacts=["bound"]},
                new(){Id="late",Title="A different route",Scene=Work,InitialFacts=["bound"]}],
            Scenes=[
                new(){Id=Origin,Chapter=1,Location="Office",Title="An assessment",ViewpointName="Finn",Passage=Injured,
                    Actions=[new(){Id="enter",To=Work,Label="Go to the platform",Passage="Finn left the office."}]},
                new(){Id=Work,Chapter=2,Location="Platform",Title="The crossing",ViewpointName="Finn",
                    People=[new(){Id=Listener,Name="Jo",SubjectName="Finn",CanConverse=true,HearsSpeech=true}],
                    Passage=Tether+" Jo stood at the valvir.",Exchanges=[rule],
                    World=new(){Body=new("porter","standing",2,4,[new(Rotate){FreeGrips=2,Effort=2}])},
                    Actions=[
                        new(){Id=Rotate,Label="Turn the valvir alone",Passage="Finn turned the valvir.",CapabilityRule=1},
                        new(){Id="unfasten",Label="Undo the tether",Passage="Finn undid the tether.",Add=["released"]},
                        new(){Id="show",Label="Show Jo the slip",Passage="Jo read the slip.",Add=["shared"]},
                        new(){Id="observe",Label="Demonstrate the effort",Passage="Jo watched the dial.",
                            SituationChanges=[new("strength"){Observe=true,KnownTo=[Actor,Listener]}]},
                        new(){Id="rest",Label="Rest beside the dial",Passage="The pointer rose a notch.",
                            SituationChanges=[new("strength"){Set=3,KnownTo=[Actor]}]},
                        new(){Id="leave",To="road",Label="Take the path down",Passage="Finn went on foot."}]},
                new(){Id="road",Chapter=3,Location="Road",Title="Below",ViewpointName="Finn",Ending=true,
                    Passage="The car was out of sight."}]
        };
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()).Book;
    }

    internal static void Run()
    {
        var book=Edition();
        var scene=book.FindScene(Work)!;
        var check=scene.Exchanges![0].Appraisal!.Capability!;
        static Reading Reload(Reading state)=>JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        CapabilityFinding Assess(Reading state,ClaimCapability? assess=null,string who=Listener) =>
            (assess ?? check).Evaluate(book,scene,state,who);
        bool Can(Reading state,string action)=>StoryEngine.Available(book,state).Any(a=>a.Id==action);
        Reading Speak(Reading state,string words)=>CharacterDialogue.Speak(book,state,Listener,words,null).State;
        Reading Act(Reading state,string action)=>StoryEngine.Apply(book,state,action);

        var both=Act(StoryEngine.Start(book,"early"),"enter");
        var late=StoryEngine.Start(book,"late");
        var freed=Act(late,"unfasten");
        var enduring=Reload(Act(both,"unfasten"));
        Check.That(Assess(both) is {Blocked:true,Temporary:true,Permanent:true,KnownBlocked:false} &&
            Assess(enduring) is {Blocked:true,Temporary:false,Permanent:true,KnownBlocked:false} &&
            Assess(late) is {Blocked:true,Temporary:true,Permanent:false} && !Assess(freed).Blocked,
            "a temporary restraint and a lasting limitation are independent, including across replay and a skipped episode");
        Check.That(!Can(enduring,Rotate) && !Can(late,Rotate) && Can(freed,Rotate) && Can(enduring,"leave") &&
            StoryEngine.ResolveCustom(book,enduring,"Turn the valvir alone")==null &&
            StoryEngine.ResolveCustom(book,freed,"Turn the valvir alone")==Rotate,
            "only the specific physical choice is blocked through both reader paths, even after the tether is removed");

        var unaware=Speak(enduring,Request);
        var told=Reload(Speak(enduring,Admission));
        var answer=Speak(told,Request);
        Check.That(SocialDynamics.Transcript(unaware)?.Detail=="“"+Refusal+"”" &&
            SocialDynamics.Transcript(answer)?.Detail=="“"+Dismissal+"”" &&
            Assess(told) is {KnownBlocked:true,KnownPermanent:false} && !Can(answer,Rotate) &&
            !Assess(told,who:"stranger").KnownBlocked && !Assess(freed).Blocked,
            "a real heard disclosure changes the listener’s answer without implying permanent knowledge or performing the act");
        var without=told with {CharacterMemories=told.CharacterMemories.Where(m=>m.Kind!="heard-from").ToList()};
        var fragment=told with {CharacterMemories=told.CharacterMemories.Select(m=>
            m.Kind=="heard-from" ? m with {Item="I cannot turn"} : m).ToList()};
        var report=told with {Turns=[..told.Turns.SkipLast(1),told.Turns[^1] with {ReportedSpeech=true}]};
        var hidden=told with {ExperienceHistory=[new(told.Revision,told.Minute,Work,Listener,"person","identity",
            "hidden","A porter"){SubjectId=Actor}]};
        Check.That(!Assess(without).KnownBlocked && !Assess(fragment).KnownBlocked && !Assess(report).KnownBlocked &&
            !Assess(hidden).KnownBlocked && !Assess(told with {Edition="elsewhere"}).Assessed &&
            !Assess(told with {Revision=told.Revision+1}).Assessed,
            "a fragment, unreceived words, a reported claim, or mismatched identity or history cannot supply knowledge");

        var current=new CapabilityLimit("ongoing",Tether){Situation=new("strength"){AtMost=3}};
        var strength=new ClaimCapability("raising",[current]);
        var observed=Reload(Act(late,"observe"));
        var changed=Act(observed,"rest");
        Check.That(Assess(late,strength) is {Blocked:true,Ongoing:true,KnownBlocked:false} &&
            Assess(observed,strength).KnownBlocked && Assess(changed,strength) is {Blocked:true,KnownBlocked:false},
            "an exact shared level can go stale while the current restriction still applies");
        var demand=new ClaimCapability("two-free-hands",[new("temporary",Tether){BodyAction=Rotate}]);
        var busy=freed with {BodyHistory=[new(freed.Revision,Actor,"porter","standing",null,0,1)]};
        Check.That(!Assess(freed,demand).Blocked && Assess(busy,demand) is {Blocked:true,KnownBlocked:false} &&
            !Can(busy,Rotate),"the same existing body demand determines both feasibility and actual action access");
        var admitted=new ClaimCapability("untie",[new("temporary",Tether,"bound","released"){DisclosureFact="shared"}]);
        var shared=Act(late,"show");
        Check.That(Assess(shared,admitted).KnownBlocked && !Assess(Act(shared,"unfasten"),admitted).KnownBlocked &&
            !Assess(shared with {Facts=["shared"]},admitted).Blocked,
            "a named disclosure does not create or preserve the physical restriction");

        var fact=new CapabilityLimit("temporary",Tether,"bound");
        Check.That(new ClaimCapability(Key,[new("permanent",Injured,SourceScene:Origin)]).Evaluate(book,scene,late,Listener)
                is {Blocked:true,Permanent:true,KnownBlocked:false} &&
            !new ClaimCapability(Key,[new("ongoing","The car was out of sight.",SourceScene:"road")]).Valid(book,scene) &&
            !new ClaimCapability(Key,[fact with {Duration="permanent",ReleaseFact="released"}]).Valid(book,scene) &&
            !new ClaimCapability(Key,[fact with {Fact="unknown"}]).Valid(book,scene) &&
            !new ClaimCapability(Key,[fact with {Evidence="An ungrounded guess."}]).Valid(book,scene) &&
            !new ClaimCapability(Key,[current with {Situation=new("strength"){AtMost=-1}}]).Valid(book,scene),
            "authoritative continuity can predate a start, while ungrounded, future or contradictory bindings fail validation");
        Console.WriteLine("Passed claim feasibility, independent physical limits, scoped disclosure, altered responses and replay.");
    }
}
