using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class InitiativePsychologyChecks
{
    private const string Yard = "s7", Worker = "z8", First = "m3", Second = "t5";
    private const string Memory = "I had almost forgotten the first flight.";
    private const string Site = "Uma can keep the spare engine or assign it to Taro or Neve.";
    private const string Result = "Taro's small engine is on the launch trolley.";

    internal static Task RunAsync()
    {
        var book = Build();
        var start = StoryEngine.Start(book);
        Reading Act(Reading state,string action) => StoryEngine.Apply(book,state,action);
        static Reading Reload(Reading state) =>
            JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        static string Winner(Reading state) => state.Events.Single(e =>
            e.InitialRule=="r9" && e.Outcome==EventOutcome.Applied).RuleId;
        var before = Act(start,"q1");
        var shown = Reload(Act(before,"u8"));
        var skipped = Reload(Act(before,"b1"));
        Check.That(shown.Events.Any(e => e.InitialRule=="r9" && e.Outcome==EventOutcome.Pending) &&
            CharacterDeliberation.Profile(book,book.ScenesById[Yard],shown,Worker,First) is
                { Aim:"support",EmotionallySignificant:true },
            "A specific witnessed encounter arrives while the independent decision is still pending.");
        var acted = Act(shown,"x8");
        Check.That(Winner(acted)=="k1" && Winner(Act(skipped,"x8"))=="r9" &&
            Winner(Act(Reload(shown),"x8"))=="k1",
            "An unsettled encounter strengthens a compatible objective after scheduling and survives reload.");
        Check.That(acted.CharacterMemories.All(m => m.CharacterId!="protagonist" ||
            m.Item is not (Result or Memory)) &&
            Act(Reload(acted),"c9").CharacterMemories.Any(m => m.CharacterId=="protagonist" && m.Item==Result),
            "Private motives stay off-screen and only the visible result is discovered on return.");

        string After(Func<CharacterMemory,CharacterMemory> alter) =>
            Winner(Act(shown with { CharacterMemories=shown.CharacterMemories.Select(m =>
                m.Kind=="emotional-encounter" ? alter(m) : m).ToList() },"x8"));
        Check.That(After(m => m with { FollowedUp=true })=="r9" &&
            After(m => m with { CharacterId=Second })=="r9" &&
            After(m => m with { SubjectId=Second })=="r9" &&
            After(m => m with { TriggerActionId="b1" })=="r9" &&
            After(m => m with { Item="A different private reaction." })=="r9" &&
            After(m => m with { Confidential=true })=="r9" &&
            After(m => m with { ReceivedAt=9 })=="r9" &&
            After(m => m with { Revision=99 })=="r9",
            "Settled, misattributed and future memories cannot influence an earlier decision in a long turn.");
        var wrong = Act(shown with { Directives=[new(shown.Revision,"protagonist","freedom","faithful")] },"x8");
        Check.That(Winner(wrong)=="r9" &&
            Act(shown,"f1").Events.Any(e => e.InitialRule=="r9" && e.Outcome==EventOutcome.Cancelled),
            "The original ranking survives faithful mode and the reader retains control of the planner.");
        var shifted = new SocialChange(shown.Revision,Yard,"w7",Worker,Second,"reaction")
            { Minute=shown.Minute,Attitude=new(Loyalty:4) };
        string Weigh(SocialChange change) => Winner(Act(shown with { SocialHistory=[change] },"x8"));
        Check.That(Weigh(shifted)=="g4" && Weigh(shifted with { Minute=9 })=="k1" &&
            Weigh(shifted with { ActorId=First })=="k1" &&
            Weigh(shifted with { SubjectId=First,Attitude=new(Reputation:8) { Resentment=4 } })=="r9",
            "New loyalties can reverse a pending choice. Hidden opinions and an established refusal retain their boundaries.");

        static string Play(BookEdition edition)
        {
            var state = StoryEngine.Start(edition);
            foreach (var id in new[] { "q1","u8","x8" }) state = StoryEngine.Apply(edition,state,id);
            return Winner(state);
        }
        Check.That(Play(Build(BookEdition.SocietyFormat))=="r9" &&
            Play(Build(aim:null))=="r9" && Play(Build(rival:true))=="r9" &&
            Play(Build(cost:10))=="r9",
            "Unspecified emotions do not assign allegiance, conflicting aims cancel and older editions retain their ranking.");
        var backing = book.EventsById["k1"];
        var expensive = backing.Initiative! with { Cost=10 };
        Check.That(expensive.Score(book,backing,shown)==0 &&
            backing.Initiative!.Score(book,backing with { PlanId=null },shown)==10,
            "A personal motive cannot finance an exhausted option or inflate an uncontested initiative.");
        Check.That(Play(Build(aim:"probe",inquiry:true))=="k1" &&
            Play(Build(aim:"distance",inquiry:true))=="r9" &&
            Play(Build(aim:null,inquiry:true))=="r9",
            "A local aim to consult a source can outweigh the independent inspection without looking up their answer.");
        Console.WriteLine("Passed independent planning with witnessed emotion, competing loyalties, privacy, reload and role control.");
        return Task.CompletedTask;
    }

    private static BookEdition Build(int version=BookEdition.PsychologyFormat,string? aim="support",
        bool rival=false,int cost=0,bool inquiry=false)
    {
        static ScenePerson Person(string id,string name) =>
            new() { Id=id,Name=name,CanConverse=true,HearsSpeech=true,ObservesActions=true };
        var policies = new List<ResponsePolicy>();
        if (aim != null) policies.Add(new(Worker,First,aim));
        if (rival) policies.Add(new(Worker,Second,"support"));
        var reserve = new StoryEventRule("r9",null,Worker,Yard,"Leave the engine in reserve.")
        {
            OnEntry=[Yard],Delay=7,Permanent=true,PlanId="a4",Topic="engine",Evidence=Site,
            Initiative=new(11),Discoveries=[new(Yard,"The spare engine remains in its crate.")]
        };
        var book = new BookEdition
        {
            Id="flight",Edition="1.0",FormatVersion=version,Title="The airfield",Author="Writer",
            Cover="cover.png",StartScene=Yard,Description="The last engine.",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Characters=[new() { Id=Worker,Name="Uma" },new() { Id=First,Name="Taro" },new() { Id=Second,Name="Neve" }],
            EventRules=[
                reserve,
                reserve with { Id="k1",Intention="Help the first pilot.",Discoveries=[new(Yard,Result)],
                    Initiative=new(10) { Alignment=new(First,Second),Cost=cost } },
                reserve with { Id="g4",Intention="Help the other pilot.",Discoveries=[new(Yard,"Neve has the engine.")],
                    Initiative=new(10) { Alignment=new(Second,First) } }
            ],
            Scenes=[
                new() { Id=Yard,Title="The hangar",Location="Hangar",Chapter=1,Passage=Site,ViewpointName="Al",
                    People=[Person(Worker,"Uma"),Person(First,"Taro"),Person(Second,"Neve")],
                    ResponsePolicies=policies.Count==0 ? null : policies,
                    Actions=[new() { Id="q1",Label="Follow the pilot",Passage="Taro approaches the desk.",Minutes=1,To="y2" }] },
                new() { Id="y2",Title="The desk",Location="Office",Chapter=1,Passage="Uma waits at the desk.",
                    ViewpointId=First,ViewpointName="Taro",People=[Person(Worker,"Uma")],
                    Actions=[
                        new() { Id="u8",Label="Show the log",Passage="I point to the first entry.",Minutes=1,To="b6",
                            EmotionalEffect=new(Worker,"Moved",Memory,"Uma studies the entry.") },
                        new() { Id="b1",Label="Close the log",Passage="I shut the book.",Minutes=1,To="b6" }] },
                new() { Id="b6",Title="The fields",Location="Field",Chapter=2,Passage="I watch the sky.",ViewpointName="Al",
                    Actions=[
                        new() { Id="x8",Label="Finish the checklist",Passage="The list is complete.",Minutes=10 },
                        new() { Id="c9",Label="Return to the hangar",Passage="I walk back.",To=Yard },
                        new() { Id="f1",Label="Follow Uma",Passage="Uma waits in the car.",To="w3",Minutes=10 }] },
                new() { Id="w3",Title="The car",Location="Car",Chapter=2,Passage="I close the door.",Ending=true,
                    ViewpointId=Worker,ViewpointName="Uma" }
            ]
        };
        if (inquiry)
        {
            const string question = "Which engine is available?";
            book.EventRules.Clear();
            book.EventRules.Add(reserve with
            {
                Intention="Inspect the engine.",Discoveries=[],
                Initiative=new(10) { Inquiry=new("engine",question) { Sense="sight",Observation=Site } }
            });
            book.EventRules.Add(reserve with
            {
                Id="k1",Intention="Consult the pilot.",Discoveries=[],
                Initiative=new(10) { Inquiry=new("engine",question) { SourceId=First } }
            });
        }
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()).Book;
    }
}
