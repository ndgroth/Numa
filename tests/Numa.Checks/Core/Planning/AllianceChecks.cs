using System.Text.Json;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AllianceChecks
{
    private const string Hall = "r32";
    private const string Judge = "p91";
    private const string East = "p48";
    private const string West = "p35";
    private const string Site = "Tala can assign a single loom to Ivo or Mae. Both wait beside the rack.";
    private const string Support = "I stand behind your decision.";
    private const string Betrayal = "I sold your drawings without asking.";
    private const string Pledge = "You have my backing.";
    private const string EastClue = "A length of saffron silk hangs on the loom.";
    private const string WestClue = "A length of indigo wool hangs on the loom.";
    private const string NeutralClue = "The loom carries a reserve tag.";

    private static BookEdition Fixture(int format=BookEdition.SocietyFormat)
    {
        static ScenePerson Person(string id,string name) =>
            new() { Id=id, Name=name, CanConverse=true, HearsSpeech=true, ObservesActions=true };
        static StoryAction Go(string id,string label,string to) =>
            new() { Id=id, Label=label, Passage="The bell rings.", To=to, Minutes=1,
                WitnessSummary="The bell rings." };
        static StoryEventRule Appeal(string id,string action,string speaker,bool betrayal=false) =>
            new(id,new(Hall,action),speaker,Hall,"Address the allocator.")
            {
                Delay=betrayal ? 4 : 2, Topic="loom", Evidence=Site, Permanent=true, Initiative=new(4),
                Exchange=[new(speaker,Judge,"say",betrayal ? Betrayal : Support)
                    { Intent=betrayal ? "betray" : "support" }]
            };
        var reserve = new StoryEventRule("t7",null,Judge,Hall,"Keep a spare loom.")
        {
            OnEntry=[Hall], PlanId="g8", Delay=8, Permanent=true, Evidence=Site, Topic="loom",
            Initiative=new(11), Discoveries=[new(Hall,NeutralClue)]
        };
        StoryEventRule Allocate(string id,string person,string rival,string clue) => reserve with
        {
            Id=id, Intention="Assign the loom.", Initiative=new(10) { Alignment=new(person,rival) },
            Exchange=[new(Judge,person,"say",Pledge) { Intent="support" }],
            Discoveries=[new(Hall,clue)]
        };
        return new()
        {
            Id="mill", Edition="1.0", Title="The last loom", Author="Writer", Cover="cover.jpg",
            FormatVersion=format, StartScene=Hall, Description="The mill at dawn.", IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
            Characters=[new() { Id=Judge,Name="Tala" },new() { Id=East,Name="Ivo" },new() { Id=West,Name="Mae" }],
            EventRules=[
                Appeal("s3","a17",East), Appeal("s6","a29",West),
                Appeal("z4","a61",East), Appeal("z5","a61",West),
                Appeal("b4","a74",East), Appeal("b5","a74",West), Appeal("b7","a74",East,true),
                reserve, Allocate("t4",East,West,EastClue), Allocate("t8",West,East,WestClue)
            ],
            Scenes=[
                new() { Id=Hall,Title="Workshop",ViewpointName="Lyn",Chapter=1,Location="Workshop",Passage=Site,
                    People=[Person(Judge,"Tala"),Person(East,"Ivo"),Person(West,"Mae")],
                    Actions=[Go("a17","Display the silk sample","r54"),Go("a29","Display the wool sample","r54"),
                        Go("a61","Display both samples","r54"),Go("a74","Display both samples and the invoice","r54"),
                        Go("a95","Leave the cases closed","r54")] },
                new() { Id="r54",Title="Riverside",ViewpointName="Lyn",Chapter=1,Location="River",Passage="I stand on the bank.",
                    Actions=[Go("a9","Return to the workshop",Hall),Go("a1","Follow Tala","r53")] },
                new() { Id="r53",Title="The bench",ViewpointId=Judge,ViewpointName="Tala",Chapter=1,
                    Location="Bench",Passage="I wait for a decision.",Actions=[Go("a3","Head for the bank","r54")] }
            ]
        };
    }

    internal static async Task RunAsync()
    {
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(Fixture(),JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
        var book = package.Book;
        var published = new PublishedBook(book,package.Guide,"mill",new Dictionary<string,string>());
        var start = PreviewNavigation.Open(published,package.StartReading());
        Task<SavedRun> Choose(SavedRun run,string action)
        {
            var choice = StoryEngine.Available(book,run.State).Single(a => a.Id == action);
            return PreviewNavigation.AdvanceAsync(published,run,null,choice.Label,() => null);
        }
        Task<SavedRun> Wait(SavedRun run,string words) =>
            PreviewNavigation.AdvanceAsync(published,run,null,words,() => null);
        static SavedRun Reload(SavedRun run) =>
            JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
        static string Winner(SavedRun run) =>
            run.State.Events.Single(e => e.InitialRule=="t7" && e.Outcome==EventOutcome.Applied).RuleId;

        var early = Reload(await Wait(await Choose(start,"a17"),"wait 3 minutes"));
        Check.That(SocialDynamics.Attitude(early.State,Judge,East).Loyalty == 1 &&
            SocialDynamics.Attitude(early.State,East,Judge).Loyalty == 0 &&
            SocialDynamics.Attitude(early.State,West,East).Loyalty == 0 &&
            early.State.Events.Any(e => e.InitialRule=="t7" && e.Outcome==EventOutcome.Pending),
            "direct support changes one listener, without recruiting the speaker or bystanders");
        var east = await Wait(early,"wait 6 minutes");
        var west = await Wait(await Choose(start,"a29"),"wait 9 minutes");
        var both = await Wait(await Choose(start,"a61"),"wait 9 minutes");
        var broken = await Wait(await Choose(start,"a74"),"wait 9 minutes");
        var quiet = await Wait(await Choose(start,"a95"),"wait 9 minutes");
        Check.That(Winner(east)=="t4" && Winner(west)=="t8" && Winner(both)=="t7" &&
            Winner(broken)=="t8" && Winner(quiet)=="t7" &&
            SocialDynamics.Attitude(broken.State,Judge,East).Resentment==1 &&
            SocialDynamics.Attitude(east.State,East,Judge).Loyalty==1 &&
            SocialDynamics.Attitude(east.State,West,Judge).Loyalty==0,
            "support, rivalry and betrayal change one off-screen allocation and the subsequent pledge");
        foreach (var (run,clue) in new[] { (east,EastClue), (broken,WestClue), (both,NeutralClue) })
        {
            Check.That(run.State.CharacterMemories.All(m => m.CharacterId!="protagonist" ||
                m.Item is not (Support or Pledge or Betrayal or EastClue or WestClue or NeutralClue)),
                "private discussions and distant work are not learned from another location");
            var returned = await Choose(Reload(run),"a9");
            Check.That(returned.State.CharacterMemories.Where(m => m.CharacterId=="protagonist" &&
                m.Item is EastClue or WestClue or NeutralClue).Select(m => m.Item).SequenceEqual([clue]) &&
                !returned.Moments.Any(m => m.Text.Contains(Support) || m.Text.Contains(Pledge) || m.Text.Contains(Betrayal)) &&
                returned.State.Events.Count == run.State.Events.Count,
                "returning reveals one durable result without replaying speech or repeating the decision");
        }
        var controlled = await Wait(await Choose(early,"a1"),"wait 6 minutes");
        Check.That(controlled.State.Events.All(e => e.InitialRule!="t7" || e.Outcome==EventOutcome.Cancelled) &&
            SocialDynamics.Attitude(controlled.State,East,Judge).Loyalty==0,
            "taking the decision maker's role preserves their agency");

        async Task<string> WithChange(SocialChange change) => Winner(await Wait(early with {
            State=early.State with { SocialHistory=[..early.State.SocialHistory,change] } },"wait 6 minutes"));
        var favor = new SocialChange(early.State.Revision,Hall,"q",Judge,West,"reaction")
            { Minute=early.State.Minute,Attitude=new(Loyalty:9) };
        Check.That(await WithChange(favor with { ActorId=East })=="t4" &&
            await WithChange(favor with { Revision=early.State.Revision+50 })=="t4" &&
            await WithChange(favor with { Minute=9 })=="t4" && await WithChange(favor)=="t8",
            "only the deciding actor's own current knowledge at the decision minute counts");
        Check.That(await WithChange(favor with { SubjectId=East,
                Attitude=new(Reputation:10) { Resentment=4 } })=="t7",
            "an established refusal still blocks backing someone with a strong public reputation");
        var masked = early.State with { ExperienceHistory=[..early.State.ExperienceHistory,
            new(early.State.Revision,early.State.Minute,Hall,Judge,"badge","identity","alias","A stranger")
                { SubjectId=East }] };
        Check.That(Winner(await Wait(early with { State=masked },"wait 6 minutes"))=="t7",
            "unrecognised parties cannot be used to pick a side");
        CheckValidation();
        Console.WriteLine("Passed off-screen alliances, conflicting loyalties, betrayal, privacy, role control and reload.");
    }

    private static void CheckValidation()
    {
        Check.Throws<BookValidationException>(Fixture(BookEdition.AgencyFormat).Validate,"alignment requires format 37");
        foreach (var invalid in new InitiativeAlignment[] { new(East,East),new(Judge,East),
            new(East,Judge),new(East,"missing"),new("protagonist",East) })
        {
            var book = Fixture();
            int index=book.EventRules.FindIndex(r => r.Id=="t4");
            book.EventRules[index]=book.EventRules[index] with { Initiative=new(10) { Alignment=invalid } };
            Check.Throws<BookValidationException>(book.Validate,"only distinct local parties can participate in alignment");
        }
    }
}
