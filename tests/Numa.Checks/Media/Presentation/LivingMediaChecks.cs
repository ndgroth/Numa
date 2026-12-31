using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LivingMediaChecks
{
    internal static async Task RunAsync()
    {
        CheckStudio();
        CheckArtwork();
        await CheckPerformanceAsync();
        await CheckSoundAsync();
        CheckLight();
        Console.WriteLine("Passed reviewed room and portrait changes, heard approaches, doorway acoustics, delivery and local weather.");
    }

    private static void CheckStudio()
    {
        const string text="Iris stood beside the console.";
        var source=new ImportedBook("signal.md","fixture",1,[new(1,"Signal",[new("opening",1,1,text)])],[]);
        var evidence=new StudioEvidence("opening",text);
        var draft=new StudioDraft(new("Autumn","Radio room",["A console."],[],[evidence]),
            [new("iris","Iris",[],"The operator.","","",[evidence])],
            [new(1,1,"iris","Signal","Radio room",text,[],[],[evidence],[],
                [new("Sit down","Iris sat down.","",null,null,"",""),
                 new("Leave the console","Iris left the room.","",null,null,"","")])
            {
                World=new() { Body=new(new("operator","standing",2,3,[new("Sit down") { EndPosture="seated" }]),"source",evidence) },
                Media=new() { Voices=[new("iris","measured",new() { Posture="seated" })] }
            }]);
        var package=EditionCompiler.Rehearse(draft,source,["iris"]);
        Check.That(package.Book.FormatVersion==BookEdition.MediaStateFormat &&
            package.Book.Scenes.Single(s=>s.Media!=null).Media!.Voices.Single().When.Posture=="seated",
            "The Studio compiler must retain a reviewed condition through the package reader.");
    }

    private static void CheckArtwork()
    {
        const string quote="The tag rested on the shelf.";
        const string feeling="Embarrassed around Sol.";
        var vacant=new MediaCondition { Vacated=["tag"] };
        var seated=new MediaCondition { Posture="seated" };
        var unsettled=new MediaCondition { Feeling=feeling };
        // The review manifest is synthetic. No external files are opened.
        ReviewedImage Picture(string file,MediaCondition when,bool face=false) =>
            new(file,new string('a',64),["iris"],when,face ? "iris" : null);
        var station=new Scene
        {
            Id="desk", Title="The desk", Chapter=1, Location="Office", PlaceId="office",
            ViewpointId="iris",ViewpointName="Iris",People=[new() { Id="sol",Name="Sol" }],
            Passage=quote, AllowIncidentalItems=true,Surfaces=["shelf"], InitialPlacements=[new("tag","brass tag","shelf")],
            LocationClaims=[new("tag","office","shelf","entry",0,quote,"The shelf was empty.")],
            Media=new()
            {
                Images=[Picture("office.png",new()),Picture("empty.png",vacant),Picture("face.png",new(),true),
                    Picture("seated.png",seated,true),Picture("after.png",unsettled,true)]
            },
            World=new() { Body=new("operator","standing",2,3,[new("sit") { EndPosture="seated" }]) },
            Actions=[new() { Id="sit",Label="Sit down",Passage="Iris took a seat." },
                new() { Id="leave",Label="Leave",Passage="Iris left.",To="end" }]
        };
        var other=new Scene
        {
            Id="desk-side", Title="A question", Chapter=1, Location="Office", PlaceId="office",
            ViewpointId="sol",ViewpointName="Sol", People=[new() { Id="iris",Name="Iris",SubjectName="Sol" }],
            Passage="Iris raised a hand.", Actions=[
                new(){ Id="cut",Label="Cut in",Passage="Sol cut in.",
                    EmotionalEffect=new("iris",feeling,"I was about to speak.","Iris waited for Sol to finish.") },
                new(){ Id="switch",Label="Look across the desk",Passage="Sol turned.",To="desk" }]
        };
        var book=Edition([other,station]);
        var initial=StoryEngine.Start(book);
        var before=StoryEngine.Apply(book,initial,"switch");
        var after=StoryEngine.Apply(book,StoryEngine.Apply(book,initial,"cut"),"switch");
        string? Face(Reading state)=>DialogueCast.Portrait(station,state,"iris",null);
        Check.That(Face(before)=="face.png" && Face(after)=="after.png" &&
            Face(StoryEngine.Apply(book,before,"sit"))=="seated.png" &&
            Face(StoryEngine.Apply(book,after,"sit"))==null,"Never improvise an unapproved combination of posture and feeling.");
        var moved=before with { PersonalItems=[new(Guid.NewGuid(),"brass tag","iris","desk"){SourceId="tag"}] };
        Check.That(PassageLayout.Illustration(station,before)=="office.png" &&
            PassageLayout.Illustration(station,moved)=="empty.png","A changed location claim selects only its reviewed replacement.");
        var older=JsonSerializer.SerializeToNode(book,JsonSerializerOptions.Web)!;
        older["formatVersion"]=BookEdition.DeliberationFormat;
        Check.Throws<BookValidationException>(()=>StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(older),"{}"u8.ToArray()),
            "Older package versions must not silently ignore new media conditions.");
    }

    private static async Task CheckPerformanceAsync()
    {
        const string line="“All clear.”";
        var scene=new Scene
        {
            Id="platform",Title="The platform", Location="Hall",Chapter=1,ViewpointId="iris",ViewpointName="Iris",
            Passage=line, Speech=[new(0,line.Length,"iris")],People=[new() { Id="guest",Name="Kim" }],
            World=new()
            {
                Body=new("operator","standing",2,3,[new("lift") { Effort=3 }]),
                Reality=new() { Encounters=[new("visit","guest","enter","Kim entered the hall."){ActionId="invite"}] }
            },
            Actions=[new() { Id="invite", Label="Raise a flag", Passage="Iris raised a flag." },
                new() { Id="lift", Label="Lift the crate", Passage="Iris lifted the crate." },
                new() { Id="report", Label="Report", Passage=line,Speech=[new(0,line.Length,"iris")] },
                new() { Id="leave", Label="Leave", Passage="Iris departed.",To="end" }]
        };
        var book=Edition([scene]);
        var edition=Published(book);
        var original=PreviewNavigation.Open(edition,edition.StartReading(null));
        var enter=await PreviewNavigation.AdvanceAsync(edition,original,null,"Raise a flag",()=>null);
        var reply=await PreviewNavigation.AdvanceAsync(edition,enter,null,"Report",()=>null);
        var voice=PassageVoiceChecks.Directions(PassageLayout.Current(book,reply).First(p=>p.Speaker=="Iris"));
        var first=PassageVoiceChecks.Directions(PassageLayout.At(book,reply,0).First(p=>p.Speaker=="Iris"));
        Check.That(first.Key==voice.Key && first.Delivery=="neutral" && voice.Delivery=="indirect",
            "A witnessed entrance restrains the next line without recasting either actor or the recorded opening.");
        var unseen=reply.State with { ExperienceHistory=[..reply.State.ExperienceHistory.Select(e=>e with { Detail=null })] };
        Check.That(LineDelivery.FromReading(book,scene,unseen,"iris")!="indirect" &&
            LineDelivery.FromReading(book,scene,StoryEngine.Apply(book,original.State,"lift"),"iris")=="exhausted",
            "A hidden entrance cannot direct delivery. Exhaustion follows actual effort.");
        var careful=original.State with { ProfileEdits=[new("iris",null,"fear",1,0,90,true)] };
        var own=PassageLayout.Current(book,PreviewNavigation.Open(edition,careful)).First(p=>p.Speaker=="Iris");
        Check.That(PassageVoiceChecks.Directions(own) is { Delivery:"measured" } paced &&
            paced.Key==first.Key && !own.Voice.Contains("fear",StringComparison.Ordinal),
            "A reader profile can alter timing without disclosing the underlying trait.");
    }

    private static async Task CheckSoundAsync()
    {
        const string hint="Footsteps drew nearer.";
        var scene=new Scene
        {
            Id="booth",Title="Signal",Location="The office",ViewpointName="Iris",Chapter=1,
            Passage="A switch stood beside the door.",People=[new() { Id="keeper",Name="Kim" }],
            Actions=[new() { Id="call", Label="Press the switch", Passage="Iris pressed the switch." },
                new() { Id="leave",Label="Leave",Passage="Iris went out.",To="end" }]
        };
        var book=Edition([scene],new("relay",new("booth","call"),"keeper","booth","Fetch the dispatch.")
            { Delay=4, Add=["signal"], Hint=new(2,"hearing",hint,"switch stood") });
        var edition=Published(book);
        var start=PreviewNavigation.Open(edition,edition.StartReading(null));
        var called=await PreviewNavigation.AdvanceAsync(edition,start,"call",null,()=>null);
        var heard=await PreviewNavigation.AdvanceAsync(edition,called,null,"wait 2 minutes",()=>null);
        var frame=SoundFrame.FromReading(edition,heard);
        Check.That(!SoundFrame.FromReading(edition,called).Anchors.Any(a=>a.Cue=="footsteps") &&
            !SoundFrame.FromReading(edition,heard,0,1).Anchors.Any(a=>a.Cue=="footsteps") &&
            frame.Anchors.Count(a=>a.Cue=="footsteps")==1 &&
            SoundDirector.Local(frame).Positions?.GetValueOrDefault("footsteps") is { From.Metres:16,To.Metres:1 } &&
            !JsonSerializer.Serialize(frame).Contains("dispatch",StringComparison.Ordinal),
            "Only a heard approach on this page may place footsteps. The private destination stays hidden.");
        var voices=new SoundFrame("Office","","Voices murmured through the open door.",null,[],[],[],null,false);
        SoundPath? Position(string action)=>SoundDirector.Local(voices with { Outcome=action }).Positions?.GetValueOrDefault("murmur");
        Check.That(Position("The door closed.") is { Doorway:true,From.Material:"wood" } &&
            Position("The door opened.") is { Doorway:true,From.Material:"open" } &&
            Position("Iris imagined that the door might close.") is { From.Material:"open" },
            "Only a real change to the doorway can muffle the established voices.");
    }

    private static void CheckLight()
    {
        var timeline=new PassageTimeline(new(0,720),null,720);
        timeline.Restore("The rain was heavy. Iris lit a lamp.",sameWeather:true);
        Check.That(timeline.Read([new("The station remained quiet.",0)])[0] is { Light:"warm",Sky:"rain" },
            "A committed same-day observation in the same room keeps weather and lighting through an exchange.");
    }

    private static PublishedBook Published(BookEdition book)=>new(book,new(),"signal",new Dictionary<string,string>());
    private static BookEdition Edition(List<Scene> scenes, StoryEventRule? signal=null)
    {
        scenes.Add(new() { Id="end",Chapter=2,Title="Rest",Location="Pier",Passage="The tide was out.",Ending=true });
        var book=new BookEdition
        {
            Id="beacon",Edition="1.0",FormatVersion=BookEdition.MediaStateFormat,Title="Beacon",Author="Fixture",
            Cover="cover.png",Description="A watch at the station.",StartScene=scenes[0].Id,Scenes=scenes,
            IncidentalPolicy=new() { CommonObjects=["brass tag"] }, AllowIncidentalItems=true,
            Characters=[new() { Id="iris",Name="Iris" },new() { Id="sol",Name="Sol" }],
            NarrativeStyle=new() { Tense="Past",Perspective="Third person",Tone="Quiet" },
            Facts=signal==null ? [] : [new() { Id="signal",Kind="event",Label="The signal was sent." }],
            EventRules=signal==null ? [] : [signal]
        };
        book.Validate();
        return book;
    }
}
