using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CharacterReasoningChecks
{
    private static Reading Reload(Reading state)=>JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(state))!;

    internal static async Task RunAsync()
    {
        Observers();
        Peers();
        await ConversationAsync();
        Console.WriteLine("Passed observer-specific revisions, offstage refusals, private dialogue continuity and consultation.");
    }

    private static void Observers()
    {
        var source=ProfileMemoryChecks.Room(true);
        var json=JsonSerializer.SerializeToNode(source,JsonSerializerOptions.Web)!;
        var pier=json["scenes"]![0]!;
        pier["people"]![1]!["observesActions"]=true;
        var experiences=pier["world"]!["social"]!["experiences"]!.AsArray();
        foreach (var id in new[]{"q7","r8"})
            experiences.Add(JsonSerializer.SerializeToNode(new SocialExperience(id,"kim","A reassuring choice.") {Trust=1},
                JsonSerializerOptions.Web));
        foreach (var id in new[]{"help","assist"})
        {
            pier["actions"]!.AsArray().Add(JsonSerializer.SerializeToNode(new StoryAction
                {Id=id,Label="Offer "+id,Passage="Sol holds the line.",WitnessSummary="Sol offers help."},JsonSerializerOptions.Web));
            experiences.Add(JsonSerializer.SerializeToNode(new SocialExperience(id,"liv","Sol offers help.") {Trust=1},
                JsonSerializerOptions.Web));
        }
        var book=json.Deserialize<BookEdition>(JsonSerializerOptions.Web)!.WithProfileBaseline([]);
        var start=StoryEngine.Start(book);
        var once=StoryEngine.Apply(book,start,"q7");
        var twice=StoryEngine.Apply(book,once,"r8");
        ReaderExpectation? Outlook(Reading state,string who="liv")=>ProfileTimeline.Expectation(book,state,who,"sol");
        var wary=ProfileTimeline.Interpretations(book,twice,"liv","sol");
        var trusting=ProfileTimeline.Interpretations(book,twice,"kim","sol");
        Check.That(wary.First().Impulse=="verify" && trusting.First().Impulse=="listen" &&
            Outlook(once)==null && Outlook(twice) is {Expected:"a need for caution",Samples:2} &&
            Outlook(twice,"kim")?.Expected=="cooperation" && Outlook(Reload(twice))==Outlook(twice),
            "The same conduct could not produce two different personal expectations.");
        var surprise=StoryEngine.Apply(book,twice,"help");
        var changed=StoryEngine.Apply(book,Reload(surprise),"assist");
        var edition=new PublishedBook(book,new(),"two-observers",new Dictionary<string,string>());
        var journal=new[]{start,once,twice,surprise,changed}.Select(s=>ReaderTurn.Open(edition,s,[]).Moments[0]).ToList();
        var fork=ReaderLibrary.ForkSnapshot(new(changed,edition.Digest,journal,[]),2).State;
        Check.That(Outlook(surprise) is {Status:"challenged",Confidence:<60} &&
            Outlook(changed) is {Expected:"cooperation",Status:"revised",ChallengedAt:3} &&
            ProfileTimeline.Interpretations(book,changed,"liv","sol").Any(i=>i.RevisitedAt==3) &&
            fork.Id!=changed.Id && Outlook(Reload(fork))==Outlook(twice) &&
            Outlook(twice with { CharacterMemories=twice.CharacterMemories.Where(m=>m.CharacterId!="liv").ToList() })==null,
            "Contradictory experience, a different branch or missing observations leaked between witnesses.");
    }

    private static void Peers()
    {
        const string passage="Two stewards are discussing a night shift.";
        const string declined="Non, mon quart est terminé.";
        const string accepted="Oui, je peux rester.";
        StoryEventRule Appeal(string id,int delay,int resistance)=>new(id,null,"guide","cabin","Arrange a shift.")
        {
            Delay=delay,OnEntry=["cabin"],Evidence=passage,Topic="shift",Exchange=[
                new("guide","mate","say","Peux-tu rester ce soir ?") {Intent="persuade",Resistance=resistance},
                new("mate","guide","say",declined) {IfResponse="refused"},
                new("mate","guide","say",accepted) {IfResponse="accepted"}]
        };
        var book=new BookEdition
        {
            Id="tides",Edition="1.0",Title="Late work",Author="Fixture",Cover="cover.png",Description="A night shift.",
            FormatVersion=BookEdition.DeliberationFormat,StartScene="cabin",IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},
            Characters=[new(){Id="guide",Name="Kit"},new(){Id="mate",Name="Liv"},new(){Id="lee",Name="Lee"}],
            EventRules=[Appeal("first",2,1),Appeal("second",4,0)],
            Scenes=[
                new() { Id="cabin",Chapter=1,Location="Cabin",Title="Deck",ViewpointId="lee",ViewpointName="Lee",
                    Passage=passage,People=[new(){Id="guide",Name="Kit",CanConverse=true,HearsSpeech=true},
                        new(){Id="mate",Name="Liv",CanConverse=true,HearsSpeech=true}],
                    Actions=[new(){Id="cross",Label="Go outside",Passage="I leave.",To="pier",Minutes=6}] },
                new(){Id="pier",Chapter=2,Location="Pier",Title="Pier",ViewpointId="lee",ViewpointName="Lee",
                    Passage="The sea is calm.",Actions=[new(){Id="return",Label="Return",Passage="I go back.",To="cabin"},
                        new(){Id="home",Label="Go home",Passage="I leave.",To="end"}]},
                new(){Id="end",Chapter=3,Location="Home",Title="Home",ViewpointId="lee",ViewpointName="Lee",
                    Passage="The door is open.",Ending=true}
            ]
        }.WithProfileBaseline([]);
        var start=StoryEngine.Start(book);
        var away=Reload(StoryEngine.Apply(book,start,"cross"));
        var actual=ProfileTimeline.Timeline(book,away,"mate");
        Check.That(actual is [{Minute:2,Result:"refused",Exchanges:2},{Minute:4,Result:"refused",Exchanges:2}] &&
            !away.CharacterMemories.Any(m=>m.CharacterId=="lee" && m.Item.Contains("quart",StringComparison.Ordinal)) &&
            !away.CharacterMemories.Any(m=>m.Item==accepted) && !JsonSerializer.Serialize(actual).Contains("quart") &&
            ProfileTimeline.Timeline(book,start,"mate").Count==0,
            "A second request lost the earlier refusal during a long wait or disclosed offstage words.");
        Reading Wait(Reading state,int minutes)=>PhysicalItems.Wait(book,state,$"wait {minutes} minutes")!.Value.State;
        var midway=Reload(Wait(start,3));
        var full=Wait(midway,3);
        var noReceipt=Wait(midway with {CharacterMemories=midway.CharacterMemories.Where(m=>m.Item!=declined).ToList()},3);
        Check.That(ProfileTimeline.Timeline(book,full,"mate").Select(a=>a.Result).SequenceEqual(actual.Select(a=>a.Result)) &&
            noReceipt.CharacterMemories.Any(m=>m.Item==accepted) &&
            ProfileTimeline.Timeline(book,full,"lee").Count==0,
            "A split wait changed the simulation or a missing refusal still affected a later invitation.");
        const string appeal="Peux-tu vérifier le registre ?";
        var later=CharacterDialogue.Speak(book,full,"mate",appeal,null).State;
        var site=book.FindScene(later.SceneId)!;
        Check.That(ProfileTimeline.AssessRequest(book,site,later,site.People.Single(p=>p.Id=="mate"),appeal)
            is {Constraint:"recent exchange",Decision:SocialDecision.Clarify} &&
            SocialDynamics.Transcript(later) is {Response:"clarifying"} &&
            !SocialDynamics.Transcript(later)!.Detail!.Contains("quart",StringComparison.Ordinal),
            "The earlier conversation was ignored or its private subject leaked into the later reply.");
    }

    private static async Task ConversationAsync()
    {
        var book=ProfileMemoryChecks.Room().WithProfileBaseline([new("liv","sol","trust",1,0,80)]);
        var start=StoryEngine.Start(book);
        const string question="Could you help me?";
        var heard=CharacterDialogue.Speak(book,start,"liv",question,null).State;
        var edition=new PublishedBook(book,new(),"reader-perspective",new Dictionary<string,string>());
        var host=new AiExecutor();
        var job=new ReadingJob("reader",heard.Id,heard.Revision,edition.Digest,Guid.NewGuid());
        using var scope=new ReadingWork(job,executor:host);
        var hint=await StoryWriter.DeliveryStanceAsync(edition,book.Scenes[0],heard,"liv",question);
        var trace=host.Activity.Snapshot(job.Owner,heard.Id,edition.Digest);
        Check.That(!hint.Contains(question,StringComparison.Ordinal) && !hint.Contains("Liv",StringComparison.Ordinal) &&
            new[]{AgentRole.Interpretation,AgentRole.Expectations,AgentRole.Conversation,AgentRole.Resistance,
                AgentRole.ParallelActivity,AgentRole.PeerDialogue}.All(role=>trace.Any(e=>e.Recipient==AgentNames.Display(role)
                    && e.Status==AgentExchangeStatus.Answered && e.ParentId!=null)) &&
            host.ActiveCount==0 && await StoryWriter.DeliveryStanceAsync(edition,book.Scenes[0],heard,"liv","unheard")=="" ,
            "The listener consulted a wrong reading, exported private speech or bypassed its evidence specialists.");
        var ordinary=ProfileMemoryChecks.Room().WithProfileBaseline([]);
        var state=StoryEngine.Start(ordinary);
        const string neutral="The water looks still.";
        var statement=CharacterDialogue.Speak(ordinary,state,"liv",neutral,null).State;
        var plain=new PublishedBook(ordinary,new(),"neutral-delivery",new Dictionary<string,string>());
        using (new ReadingWork(new("reader",statement.Id,statement.Revision,plain.Digest,Guid.NewGuid()),executor:host))
        {
            var advice=await StoryWriter.DeliveryStanceAsync(plain,ordinary.Scenes[0],statement,"liv",neutral);
            var observed=host.Activity.Snapshot("reader",statement.Id,plain.Digest);
            Check.That(ProfileTimeline.ConsciousDirection(ordinary,statement,"liv","sol")==null &&
                new[]{AgentRole.Emotions,AgentRole.Propagation,AgentRole.Relationships}.All(role=>observed.Any(e=>
                    e.Sender==AgentNames.Display(AgentRole.Social) && e.Recipient==AgentNames.Display(role) &&
                    e.Status==AgentExchangeStatus.Answered)) && !advice.Contains(neutral,StringComparison.Ordinal) &&
                host.Snapshot("reader",statement.Id,plain.Digest).Count==0,
                "A neutral stance prevented independent delivery checks, exposed the line or invoked a model.");
        }
        var first=StoryEngine.Available(ordinary,state).Single(a=>a.Interaction?.Target=="liv");
        var reply=Reload(StoryEngine.Apply(ordinary,state,first.Id));
        var follow=StoryEngine.Available(ordinary,reply).Single(a=>a.Interaction?.Target=="liv");
        var continued=StoryEngine.Apply(ordinary,reply,follow.Id);
        Check.That(ProfileTimeline.Consciousness(ordinary,reply,"liv","sol")?.Conversation is
            {Exchanges:1,CanContinue:true,Channel:"speech"} &&
            ProfileTimeline.Consciousness(ordinary,continued,"liv","sol")?.Conversation is {Exchanges:2,CanContinue:false} &&
            continued.Revision==2 && !continued.Facts.Any() &&
            StoryEngine.Available(ordinary,reply with {Directives=[new(1,"sol","freedom","faithful")]})
                .All(a=>a.Id!=follow.Id),"A continuation escaped the actual exchange or reopened itself indefinitely.");
        var dock=CommunicationChecks.Book();
        var opened=StoryEngine.Start(dock);
        var signal=StoryEngine.Available(dock,opened).Single(a=>a.Interaction?.Target=="spark");
        var signed=Reload(StoryEngine.Apply(dock,opened,signal.Id));
        Check.That(SocialInteractions.Conversation(dock,dock.Scenes[0],signed,"spark") is
            {Channel:"signal",CanContinue:false} && SocialInteractions.Conversation(dock,dock.Scenes[0],
                signed with {CharacterMemories=signed.CharacterMemories.Where(m=>m.Kind!="observed-signal").ToList()},
                "spark")==null,"An undelivered gesture or a nonverbal reply became permission to speak.");
    }
}
