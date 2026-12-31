using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;

namespace Numa.Checks;

internal static class NarrativeThreadChecks
{
    private const string Source = "The gate closes at noon.";
    private const string Promise = "I promise to bring the parcel.";
    private const string Expiry = "The parcel missed the boat.";

    internal static Task RunAsync()
    {
        var book = new BookEdition
        {
            Id="dispatch", Edition="1.0", Title="The crossing", Author="Writer", FormatVersion=12,
            Description="A riverside errand.", StartScene="dock", Cover="cover.png", IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
            Arcs=[new() { Id="track", Title="The launch", ReaderVisible=true,
                Beats=[new() { Id="deck", Title="At the quay", Scenes=["dock"] }] }],
            Scenes=[
                new() { Id="dock", Chapter=1, Title="Dock", Location="Wharf", ViewpointName="Sal", Passage=Source,
                    Actions=[
                        new() { Id="ask", Label="Make a promise", Passage=Promise },
                        new() { Id="look", Label="Look at the gate", Passage="I look at the gate." },
                        new() { Id="check", Label="Check the time", Passage="I read the clock." },
                        new() { Id="give", Label="Deliver the parcel", Passage="I deliver it." },
                        new() { Id="stay", Label="Stay here", Passage="I wait." },
                        new() { Id="tie", Label="Tie the rope", Passage="I tie the rope.",
                            ArcChanges=[new("track","internal-stage","progress","Private annotation")
                                { KnownTo=["protagonist"], ReaderLabel="The rope is secure." }] },
                        new() { Id="delay", Label="Watch the tide", Passage="I watch.", Minutes=30 },
                        new() { Id="go", Label="Leave", Passage="I walk home.", To="road" }
                    ],
                    World=new() { Narrative=[
                        new("private-key","ask","seed",Source,Promise) { WithinMinutes=30, OnExpiry=Expiry },
                        new("private-key","look","remind",Source,"The gate stands open."),
                        new("private-key","check","remind",Source,"Time is running short."),
                        new("private-key","give","resolve",Source,"I have kept my word.")
                    ] }
                },
                new() { Id="road", Chapter=2, Title="Road", Location="Road", Passage="A quiet path.", Ending=true }
            ]
        };
        var start=StoryEngine.Start(book);
        Reading Act(Reading state,string id) => StoryEngine.Apply(book,state,id);
        IReadOnlyList<NarrativeThread> At(Reading state) =>
            NarrativeThreads.Snapshot(book,book.FindScene(state.SceneId)!,state);
        Check.That(At(start).Count == 0,"An unselected action introduced a narrative thread.");
        var seed=Act(start,"ask");
        Check.That(At(seed) is [{ State:NarrativeThreadState.Introduced, Label:Promise, Open:true }] &&
            !JsonSerializer.Serialize(At(seed)).Contains(Expiry),"The seed exposed a possible future consequence.");
        var untouched=Act(start,"stay");
        Check.That(At(untouched with { ExperienceHistory=seed.ExperienceHistory }).Count == 0 &&
            At(start with { ExperienceHistory=seed.ExperienceHistory }).Count == 0,
            "An unplayed or future receipt became a thread.");
        var developed=Act(seed,"look");
        Check.That(At(developed) is [{ State:NarrativeThreadState.Developing, Developments:1 }],
            "The witnessed reminder was lost.");
        var quiet=developed;
        for (int i=0;i<8;i++) quiet=Act(quiet,"stay");
        var reload=JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(quiet))!;
        Check.That(At(quiet) is [{ State:NarrativeThreadState.Dormant, Open:true }] && At(quiet).SequenceEqual(At(reload)),
            "An unresolved thread changed across reload.");
        var renewed=Act(reload,"check");
        Check.That(At(renewed) is [{ State:NarrativeThreadState.Resurfacing, Developments:2 }],
            "A new receipt after a quiet interval must resurface the thread.");
        var delivered=Act(renewed,"give");
        var late=Act(quiet with { Id=Guid.NewGuid() },"delay");
        Check.That(At(delivered) is [{ State:NarrativeThreadState.Resolved, Missed:false, Open:false }] &&
            At(late) is [{ State:NarrativeThreadState.Resolved, Missed:true, Development:Expiry }] &&
            At(quiet).Single().Open && !JsonSerializer.Serialize(At(late)).Contains("private-key"),
            "A missed deadline or private key crossed between forks.");
        var exit=Act(seed,"go");
        var split=book.WithProfileIdentities(new Dictionary<string, IReadOnlyDictionary<int,string>>
            { ["protagonist"]=new Dictionary<int,string> { [1]="first",[2]="second" } });
        Check.That(At(exit).Count==1 && NarrativeThreads.Snapshot(split,split.FindScene("road")!,exit).Count==0,
            "A replacement viewpoint inherited the original person's thread.");

        var arc=At(Act(start,"tie"));
        Check.That(arc is [{ Kind:"arc", Label:"The launch", Development:"The rope is secure." }] &&
            !JsonSerializer.Serialize(arc).Contains("internal-stage") && !JsonSerializer.Serialize(arc).Contains("Private annotation"),
            "A reader-facing arc included a private citation or stage key.");
        Reading Control(Reading reading,string command) =>
            ReaderIntentions.Control(book,reading,command,StoryEngine.Available(book,reading))!.Value.State;
        var goal=Control(start,"goal: find the private envelope");
        Check.That(At(goal) is [{ Kind:"intention", Open:true }] && !JsonSerializer.Serialize(At(goal)).Contains("envelope") &&
            At(Control(goal,"cancel intention 1")) is [{ Kind:"intention", Open:false }],
            "A withdrawn intention remained open or exposed free-form instructions.");

        var agreement=new Agreement(1,"lee","protagonist","carry the bag",null,"accepted")
            { Created=1, Audience=["lee","protagonist"] };
        var accepted=new SocialChange(1,"dock","loan","protagonist","lee","negotiation") { Promise=agreement };
        var fulfilled=accepted with { Revision=2, Promise=agreement with { Status="fulfilled", Audience=["lee"] } };
        var later=Act(untouched,"stay");
        Check.That(At(later with {SocialHistory=[accepted,fulfilled]}) is [{ Kind:"agreement", Open:true }] &&
            At(later with { SocialHistory=[accepted,fulfilled with { Promise=agreement with { Status="fulfilled" } }] })
                is [{ Kind:"agreement", Open:false }], "A private resolution was disclosed to the creditor.");
        return Task.CompletedTask;
    }
}
