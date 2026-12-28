using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class CharacterOutlookChecks
{
    private const string Topic = "carillon";
    private const string Question = "What can you tell me about the carillon?";
    private const string Key = "practice-scale";
    private const string Opening = "Ena finds new confidence in her work on the carillon.";
    private const string Return = "At dawn, Ena feels more certain of herself at the carillon.";

    private static StoryAction Go(string id,string label,string? to=null) =>
        new() { Id=id,Label=label,To=to,Passage="Another chime rings out." };

    private static BookEdition Edition(string dimension="confidence",bool linked=true,string? peer=null,
        string? aim=null,bool duplicate=false)
    {
        var (opening,later) = dimension switch
        {
            "fear" => ("The carillon frightens Ena more with each note.","Ena dreads the carillon even more today."),
            "boundary" => ("Ena refuses to play the carillon under orders.","Ena stands firmer in her refusal to play the carillon."),
            "loyalty" => ("Ena feels a growing loyalty to Rin at the carillon.","At the carillon Ena is more devoted to Rin than ever."),
            "suspicion" => ("Ena grows suspicious of Rin at the carillon.","Rin's missing key deepens Ena's suspicion at the carillon."),
            "respect" => ("Ena gains respect for Rin at the carillon.","Ena respects Rin even more after the carillon performance."),
            "desire" => ("At the carillon Ena finds herself drawn to Rin.","Ena wants Rin beside her at the carillon more than ever."),
            "risk" => ("Ena no longer takes chances at the carillon.","Ena is even less inclined to risk a wrong note on the carillon."),
            "assertiveness" => ("Ena speaks up for her part at the carillon.","Ena insists more firmly on her place at the carillon."),
            _ => (Opening,Return)
        };
        static ScenePerson Person(string id,string name) =>
            new() { Id=id,Name=name,CanConverse=true,HearsSpeech=true,ObservesActions=true };
        Scene Visit(int chapter,string id,string quote,string? change,List<StoryAction> actions,SceneWorld? world=null)
        {
            return new()
            {
                Id=id,Chapter=chapter,Title="Bell tower",Location="The tower",ViewpointId="ena",ViewpointName="Ena",
                People=[Person("rin","Rin"),Person("sam","Sam")],Passage=quote,Actions=actions,World=world,
                Perspectives=change == null ? [] : [new(Topic,dimension+"-"+(dimension=="risk" ? "falls" : change),quote,peer)
                    { ExperienceKey=linked && id=="yard" ? Key : null }]
            };
        }
        Scene AskAt(string id,string person,string name) => new()
        {
            Id=id,Chapter=80,Title="Reunion",Location="Concert hall",ViewpointId=person,ViewpointName=name,
            Passage=$"{name} stands beside Ena.",People=[Person("ena","Ena")],
            ResponsePolicies=aim == null ? null : [new("ena",person,aim)],
            Actions=[Go("leave","Leave the hall","end")]
        };
        var world = !linked ? null : dimension == "confidence" ? new SceneWorld
        {
            Development=[new(Key,dimension,"Ena needs guidance.","Ena can lead the rehearsal.")
                { Threshold=3,Experiences=[new("try",1)] }]
        } : new SceneWorld
        {
            Reality=new() { Dispositions=[new(Key,"ena",dimension,"Ena sits still.","Ena steps away.")
                { Experiences=[new("try",1)] }] }
        };
        var book = new BookEdition
        {
            FormatVersion=dimension=="desire" ? BookEdition.EncounterFormat : PerspectiveEvidence.ExtendedOutlook(dimension+"-rises") ?
                BookEdition.RelationshipOutlookFormat : BookEdition.OutlookFormat,
            Id="tower",Edition="1.0",Title="The bell tower",Author="Writer",
            Cover="cover.jpg",Description="A rehearsal.",StartScene="yard",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="Third",Tone="Quiet" },
            Characters=[new() { Id="ena",Name="Ena" },new() { Id="rin",Name="Rin" },new() { Id="sam",Name="Sam" }],
            Scenes=[
                Visit(1,"yard",opening,"rises",[Go("try","Practise a scale"),Go("walk","Cross the yard","hall")],world),
                Visit(3,"hall","Ena sets her books on the table.",null,[
                    new() { Id="lead",Label="Lead the rehearsal",To="belfry",Passage="The group gathers.",
                        PerspectiveRequires=new("yard",0) },
                    Go("listen","Join the audience","belfry")]),
                Visit(7,"belfry",duplicate ? opening : later,"rises",[Go("climb","Climb the steps","landing")]),
                Visit(12,"landing","Ena comes to the landing.",null,[
                    Go("depart","Go to the concert hall","reunion"),Go("visit","Go with Sam","visitor"),
                    Go("stay","Stay for a second rehearsal","room")]),
                Visit(24,"room","Ena falters at the carillon and loses some of her confidence.","falls",
                    [Go("stop","Go downstairs","reunion"),Go("start","Begin again","stairs")]),
                Visit(56,"stairs","Ena feels less confident about the carillon than ever.","falls",
                    [Go("finish","Return downstairs","reunion")]),
                AskAt("reunion","rin","Rin"),AskAt("visitor","sam","Sam"),
                new() { Id="end",Chapter=81,Title="Home",Location="The street",Passage="The doors close.",
                    Ending=true,ViewpointId="rin",ViewpointName="Rin" }
            ]
        };
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()).Book;
    }

    private static async Task<SavedRun> ReachAsync(BookEdition book,params string[] steps)
    {
        var published=new PublishedBook(book,new(),"tower",new Dictionary<string,string>());
        var run = PreviewNavigation.Open(published,StoryEngine.Start(book));
        foreach (var id in steps)
            run = await PreviewNavigation.AdvanceAsync(published,run,id,null,() => null);
        return JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
    }

    private static SocialChange? Ask(BookEdition book,Reading state,string words=Question) =>
        SocialDynamics.Transcript(CharacterDialogue.Speak(book,state,"ena",words,null).State);
    private static IReadOnlyList<OutlookTrend> Trends(BookEdition book,Reading state) =>
        OutlookHistory.For(book,book.FindScene(state.SceneId)!,state);

    internal static async Task RunAsync()
    {
        var book = Edition();
        var yard = book.FindScene("yard")!;
        var linked = yard.Perspectives.Single();
        Check.That(OutlookHistory.CanLink(yard,linked) &&
            !OutlookHistory.CanLink(yard,linked with { ExperienceKey="another-scale" }) &&
            !OutlookHistory.CanLink(yard,linked with { Kind="confidence-falls" }) &&
            !OutlookHistory.CanLink(yard,linked with { Kind="fear-rises" }) &&
            !OutlookHistory.CanLink(yard,linked with { TowardId="rin" }),
            "only a personal, same-direction change on this actor's local scale can be linked");
        var opening = (await ReachAsync(book)).State;
        Check.That(OutlookHistory.For(book,yard,opening,1).Count==0,
            "a visible quotation cannot stand in for a future experience");
        var skipped = (await ReachAsync(book,"walk")).State;
        var practised = (await ReachAsync(book,"try","walk")).State;
        bool CanLead(Reading state) => StoryEngine.Available(book,state).Any(a => a.Id == "lead");
        Check.That(Trends(book,skipped).Count == 0 && !CanLead(skipped) && CanLead(practised) &&
            Trends(book,practised) is [{ Dimension:"confidence",Balance:1,Sustained:false }],
            "an action-dependent observation needs both the passage and its actual change on this route");
        var forgotten = practised with { DevelopmentHistory=[] };
        var unobserved = practised with
        {
            Turns=practised.Turns.Select(t=>t.ActionId=="try" ? t with { ObservedPerspectives=0 } : t).ToList()
        };
        Check.That(!CanLead(forgotten) && !CanLead(unobserved) && !CanLead(practised with
            { Turns=practised.Turns.Select(t => t.ActionId=="try" ? t with { ActionId="walk" } : t).ToList() }),
            "missing proof, partial text and a substituted choice cannot earn a prerequisite");

        var confident = (await ReachAsync(book,"try","try","walk","listen","climb")).State;
        Check.That(Trends(book,confident) is [{ Balance:2,Direction:1,Sustained:true,
            Evidence:[{ Chapter:1, Quote:Opening },{ Chapter:7, Quote:Return }] }],
            "rehearsing twice in one chapter contributes a single step and a later chapter can reinforce it");
        var counter = (await ReachAsync(book,"try","walk","listen","climb","stay","start")).State;
        Check.That(Trends(book,counter) is [{ Balance:1,Sustained:false,Evidence.Count:3 }] &&
            OutlookHistory.For(book,book.FindScene("stairs")!,counter,1) is [{ Direction:0,Sustained:false,Evidence.Count:4 }],
            "opposing observations soften and can balance earlier evidence only when read");
        var duplicate = Edition(duplicate:true);
        Check.That(Trends(duplicate,(await ReachAsync(duplicate,"try","walk","listen","climb")).State)
            is [{ Evidence.Count:1,Sustained:false }],"another visit to the same words cannot create a disposition");

        var trained = (await ReachAsync(book,"try","walk","listen","climb","depart")).State;
        var untrained = (await ReachAsync(book,"walk","listen","climb","depart")).State;
        var unsettled = (await ReachAsync(book,"try","walk","listen","climb","stay","stop")).State;
        Check.That(Trends(book,trained).Count == 0 && Ask(book,trained) is { DeliberateReply:true,Response:"inviting" } answer &&
            !answer.Detail!.Contains(Key) && !answer.Detail.Contains(Opening) &&
            Ask(book,untrained)?.DeliberateReply != true && Ask(book,unsettled)?.DeliberateReply != true &&
            Ask(book,trained,"What about the clock?")?.DeliberateReply != true &&
            Ask(book,trained with { Directives=[new(0,"rin","freedom","faithful")] })?.DeliberateReply != true,
            "the same question in chapter eighty follows the speaker's own path without disclosing their private history");

        await CheckDimensionsAsync();
        await CheckCompanionAsync();
        Console.WriteLine("Passed gradual outlook, repeated practice, skipped choices, reversals, private dialogue and reload.");
    }

    private static async Task CheckCompanionAsync()
    {
        static ScenePerson Musician() => new()
        {
            Id="ena",Name="Ena",ObservesActions=true,HearsSpeech=true,CanConverse=true
        };
        static Scene Rehearsal(string id,int chapter,string text,string to) => new()
        {
            Id=id,Chapter=chapter,Title="Rehearsal",Location="The tower",ViewpointId="rin",ViewpointName="Rin",
            Passage=text,People=[Musician()],
            Perspectives=[new(Topic,"confidence-rises",text) { ParticipantId="ena",ExperienceKey=Key }],
            World=new() { Development=[new(Key,"confidence","Ena looks to Rin.","Ena can lead the rehearsal.")
                { ActorId="ena",Threshold=3,Experiences=[new("show",1)] }] },
            Actions=[
                new() { Id="show",Label="Show the rhythm",Passage="Rin taps a rhythm.",To=to,
                    WitnessSummary="Rin taps a rhythm.",Minutes=1 },
                Go("pass","Set the score aside",to)
            ]
        };
        var source = new BookEdition
        {
            FormatVersion=BookEdition.OutlookFormat,Id="chimes",Edition="1.0",Title="The lesson",Author="Writer",
            Cover="cover.jpg",Description="A music lesson.",StartScene="first",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="Third",Tone="Quiet" },
            Characters=[new() { Id="ena",Name="Ena" },new() { Id="rin",Name="Rin" }],
            Scenes=[
                Rehearsal("first",1,"Ena begins to find her feet at the carillon.","second"),
                Rehearsal("second",14,"Ena plays the carillon with growing assurance.","later"),
                new() { Id="later",Chapter=80,Title="Concert",Location="The hall",ViewpointId="rin",ViewpointName="Rin",
                    Passage="Rin stands beside Ena.",People=[Musician()],Actions=[Go("leave","Go outside","end")] },
                new() { Id="end",Chapter=81,Title="Home",Location="The street",Passage="The doors close.",
                    Ending=true,ViewpointId="rin",ViewpointName="Rin" }
            ]
        };
        var book = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(source,JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()).Book;
        var saved = await ReachAsync(book,"show","show");
        var trained = saved.State;
        var later = book.FindScene("later")!;
        var skipped = (await ReachAsync(book,"pass","show")).State;
        var missing = trained with { DevelopmentHistory=trained.DevelopmentHistory.Skip(1).ToList() };
        var undelivered = trained with
        {
            CharacterMemories=trained.CharacterMemories.Where(m => m.CharacterId != "ena" || m.Revision != 1).ToList()
        };
        var disguised = trained with
        {
            ExperienceHistory=[..trained.ExperienceHistory,
                new(1,0,"first","rin","ena","identity","alias","A stranger") { SubjectId="ena" },
                new(2,1,"second","rin","ena","identity","recognized","Ena") { SubjectId="ena" }]
        };
        Check.That(book.Scenes.All(s => s.ViewpointId == "rin") && Trends(book,trained).Count == 0 &&
            PerspectiveHistory.For(book,later,trained,"rin").All(r => r.Evidence.ParticipantId == null) &&
            PerspectiveHistory.For(book,later,trained,"ena").Count(r => r.Evidence.ParticipantId == "ena") == 2 &&
            Ask(book,trained) is { DeliberateReply:true,Response:"inviting" } answer &&
            !answer.Detail!.Contains(Key) && !answer.Detail.Contains("assurance") &&
            new[] { skipped,missing,undelivered,disguised }.All(s => Ask(book,s)?.DeliberateReply != true),
            "a companion can learn on the reader's route only from received, earned and recognised experiences");
        var first = book.FindScene("first")!;
        var opening = StoryEngine.Start(book);
        var hidden = opening with { ExperienceHistory=[new(0,0,"first","rin","ena","identity","alias","A stranger")
            { SubjectId="ena" }] };
        Check.That(PerspectiveHistory.Observed(book,first,opening) == 1 && PerspectiveHistory.Observed(book,first,hidden) == 0,
            "a companion concealed at the time cannot be credited later");
    }

    private static async Task CheckDimensionsAsync()
    {
        foreach (var (dimension,response) in new[] {
            ("fear","deferred"),("boundary","refused"),("risk","clarifying"),("assertiveness","clarifying"),("loyalty","inviting"),
            ("respect","inviting"),("suspicion","clarifying"),("desire","clarifying") })
        {
            bool directed = dimension=="loyalty" || PerspectiveEvidence.NeedsCounterpart(dimension+"-rises");
            var book = Edition(dimension,linked:dimension is "fear" or "boundary",peer:directed ? "rin" : null);
            var state = (await ReachAsync(book,"try","walk","listen","climb","depart")).State;
            Check.That(Ask(book,state) is { DeliberateReply:true } answer && answer.Response == response,
                $"a sustained change in {dimension} affects an improvised reply");
            if (dimension == "risk")
                Check.That(Ask(book,state)?.Detail?.Contains("What could go wrong?")==true,
                    "repeated caution can lead a speaker to ask about risk");
            if (dimension is "fear" or "boundary")
            {
                var cleared = state with { ExperienceHistory=state.ExperienceHistory.Where(e=>e.Kind!="disposition").ToList() };
                Check.That(Ask(book,cleared)?.DeliberateReply != true,
                    "a selected action cannot stand in for an absent disposition receipt");
            }
            if (directed)
            {
                var stranger = (await ReachAsync(book,"try","walk","listen","climb","visit")).State;
                Check.That(Ask(book,stranger)?.DeliberateReply != true && Ask(book,state with
                    { ExperienceHistory=[..state.ExperienceHistory,new(1,0,"yard","ena","rin","identity","unknown","A stranger")
                        { SubjectId="rin" }] })?.DeliberateReply != true,
                    "a new listener or an unrecognised visitor cannot inherit directed loyalty");
            }
        }
        Check.Throws<BookValidationException>(()=>Edition("suspicion",linked:false),
            "a directed change requires a distinct person at the scene");
        var cautious = Edition("risk",linked:false,aim:"distance");
        var run = (await ReachAsync(cautious,"walk","listen","climb","depart")).State;
        Check.That(Ask(cautious,run)?.Response == "refused","an authored boundary retains precedence");
    }
}
