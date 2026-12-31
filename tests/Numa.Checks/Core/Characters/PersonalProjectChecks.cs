using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class PersonalProjectChecks
{
    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    internal static Task RunAsync()
    {
        Routines();
        Strategies();
        Commitments();
        return Task.CompletedTask;
    }

    private static void Routines()
    {
        var book=WorldRoutineChecks.Edition();
        var room=book.Scenes[0];
        room.People[0]=new() { Id="daro", Name="Daro", SubjectName="Ira", CanConverse=true,
            ObservesActions=true, HearsSpeech=true };
        room.Actions.Add(new() { Id="read",Label="Inspect the board",Passage="Ira checks the board.",Minutes=11 });
        room.Actions.Add(new() { Id="pause",Label="Wait for an answer",Passage="Ira waits.",Minutes=1 });
        book=book.WithProfileBaseline([new("daro","ira","authority",1,0,81)]);
        var initial=StoryEngine.Start(book);
        IReadOnlyList<PersonalProject> Plans(Reading state) => ProfileTimeline.Projects(book,state,"daro","ira");
        Check.That(Plans(initial).Count==0,"A pending schedule was called an actual personal project.");
        var home=StoryEngine.Apply(book,StoryEngine.Apply(book,initial,"leave"),"return");
        var working=Plans(Reload(home)).Single(p=>p.Goal=="maintain routine");
        Check.That(working is { Status:"active",Started:1,Progress:2,Deadline:15 } && working.UnderPressure(home.Minute) &&
            Plans(home with { SituationHistory=[] }).Count==0 &&
            Plans(home with { Directives=[new(home.Revision,"ira","freedom","guided")] }).Count==0,
            "The routine ignored corroborating work, its deadline, or the choice of narrative freedom.");
        var completed=StoryEngine.Apply(book,StoryEngine.Apply(book,home,"leave"),"return");
        Check.That(Plans(completed).Any(p=>p is {Status:"completed", Progress:3} && !p.UnderPressure(completed.Minute)) &&
            Plans(home).Single()==working,"Finishing work changed an earlier fork or lost completed steps.");

        var deprived=initial with { PersonalItems=initial.PersonalItems.Select(i =>
            i.SourceId=="punch" ? i with { HolderId="ira" } : i).ToList() };
        var blocked=StoryEngine.Apply(book,deprived,"read");
        var concern=Plans(blocked).Single(p=>p.Goal=="maintain routine");
        Check.That(concern is { Status:"blocked", Progress:0, Deadline:15 } && concern.UnderPressure(blocked.Minute) &&
            !JsonSerializer.Serialize(concern).Contains("punch"),
            "Noticing a missing tool disclosed its identity or implied productive work.");
        var answer=StoryEngine.Apply(book,Reload(blocked),"pause");
        var normal=StoryEngine.Apply(book,StoryEngine.Apply(book,initial,"read"),"pause");
        Check.That(SocialDynamics.Transcript(answer)?.ProfileReaction?.Objective=="recover-tool" &&
            SocialDynamics.Transcript(normal)?.ProfileReaction?.Objective=="authority" &&
            ProfileTimeline.Consciousness(book,answer,"daro","ira")!.Projects.Any(p=>p is
                { Status:"adapting",Strategy:"seek help",Updated:2,Progress:0 }) &&
            answer.PersonalItems.Single(i=>i.SourceId=="punch").HolderId=="ira",
            "The blocked project should change which eligible initiative wins, without transferring the tool.");
        var missed=StoryEngine.Apply(book,blocked,"read");
        Check.That(Plans(missed).Any(p=>p is {Status:"failed",Progress:0}),
            "A concluded sequence of witnessed missed shifts stayed active.");
    }

    private static void Strategies()
    {
        var book=ProfileMemoryChecks.Room(true);
        var room=book.Scenes[0];
        room.People.Add(new() { Id="ori",Name="Ori" });
        book.Characters.Add(new() { Id="ori",Name="Ori" });
        book.EventRules.Add(new("first-route",null,"liv",room.Id,"Private assignment")
        {
            OnEntry=[room.Id],Delay=1,Permanent=true,Evidence=room.Passage,
            Initiative=new(10) { Alignment=new("kim","ori") },
            Strategy=new("private-plan","start","second-stage",3) { Cost=1 }
        });
        book.EventRules.Add(new("second-route",null,"liv",room.Id,"Private completion")
        {
            AfterEvent="first-route",Delay=1,Permanent=true,Evidence=room.Passage,
            Initiative=new(10) { AfterResult="completed" },
            Strategy=new("private-plan","second-stage","finished",3)
        });
        book=book.WithProfileBaseline([]);
        var seed=StoryEngine.Start(book);
        var first=StoryEngine.Apply(book,seed,"b7");
        var second=StoryEngine.Apply(book,Reload(first),"b7");
        var earlier=ProfileTimeline.Projects(book,first,"liv","ori");
        Check.That(earlier is [{Status:"adapting",Relationship:"competition",Progress:1}] &&
            ProfileTimeline.Projects(book,first,"liv","kim") is [{ Relationship:"cooperation" }] &&
            ProfileTimeline.Projects(book,second,"liv","ori") is [{Status:"completed",Started:1,Updated:2,Progress:2}] &&
            ProfileTimeline.Projects(book,first with {Events=[]},"liv","ori").Count==0 &&
            !JsonSerializer.Serialize(earlier).Contains("private",StringComparison.OrdinalIgnoreCase),
            "A strategy lost its verified stage, supporting party or rival, or exposed private plan material.");
        var later=StoryEngine.Apply(book,Reload(first),"w2");
        var identity=book.WithProfileIdentities(new Dictionary<string,IReadOnlyDictionary<int,string>>
            { ["liv"]=new Dictionary<int,string> { [1]="original",[2]="replacement" } });
        Check.That(ProfileTimeline.Projects(book,later,"liv","ori").Count>0 &&
            ProfileTimeline.Projects(identity,later,"liv","ori").Count==0,
            "A real cross-chapter project vanished or passed to a replacement character.");
    }

    private static void Commitments()
    {
        var book=ProfileMemoryChecks.Room().WithProfileBaseline([]);
        var start=StoryEngine.Start(book);
        var offer=CharacterDialogue.Speak(book,start,"liv","I will check the gate within 10 minutes.",null).State;
        var accepted=Negotiations.Hear(book,book.Scenes[0],offer,"liv","sol","I accept.");
        var duty=ProfileTimeline.Projects(book,Reload(accepted),"sol","liv");
        Check.That(duty.Any(p=>p.Goal=="honour commitment" && p.Relationship=="cooperation" &&
            p.UnderPressure(accepted.Minute)) && !JsonSerializer.Serialize(duty).Contains("gate") &&
            ProfileTimeline.Projects(book,offer,"sol","liv").All(p=>p.Goal!="honour commitment") &&
            ProfileTimeline.Projects(book,accepted with { CharacterMemories=[] },"sol","liv").Count==0,
            "A bare offer, missing exchange or raw term became a commitment.");
    }
}
