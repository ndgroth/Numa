using System.Text.Json;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ObservationQualityChecks
{
    private const string First = "A fine scratch marks the brass disc.";
    private const string Second = "Two strips of paper hang above the workbench.";
    private const string Next = "A narrow stripe runs along the copper pipe.";

    private static BookEdition Edition(string passage,SceneWorld? world=null,bool narrator=false) => new()
    {
        Id="workbench",Edition="1.0",FormatVersion=12,Title="Lines",Author="Writer",
        Description="An afternoon",Cover="cover.png",StartScene="bench",
        NarrativeStyle=new() { Tense="Present",Perspective="Third person",Tone="Quiet" },IncidentalPolicy=new(),
        Facts=[new() { Id="ready",Kind="event",Label="The work has begun.",ReaderVisible=true }],
        Scenes=[
            new() { Id="bench",Title="The bench",Chapter=1,Location="Workshop",ViewpointName="Iva",Passage=passage,
                ViewpointId=narrator ? "source-narrator" : "protagonist",
                People=narrator ? [] : [new() { Id="eli",Name="Eli",CanConverse=true,SubjectName="Iva" }],World=world,
                InitialPlacements=world?.OutOfReach.Count>0 ? [new("disc","brass disc","shelf")] : [],
                Surfaces=["shelf"],
                Actions=[
                    new() { Id="begin",Label="Begin work",Passage=Next,Add=["ready"],Minutes=1 },
                    new() { Id="unlock",Label="Examine the register",Passage="A page turns.",Requires=["ready"] },
                    new() { Id="go",Label="Go home",Passage="Iva leaves.",To="home" }
                ] },
            new() { Id="home",Title="Home",Location="Home",Passage="A blue ribbon hangs by the window.",Ending=true }
        ]
    };

    internal static async Task RunAsync()
    {
        CheckEvidence();
        await CheckReader();
        Console.WriteLine("Passed bilingual grounded observations, ambiguous targets, access checks and zero-call study playback.");
    }

    private static void CheckEvidence()
    {
        var scene = Edition(First+" "+Second+" Eli waits by the rail.");
        var start = StoryEngine.Start(scene);
        (StoryAction Action,Reading State)? Read(string input,string? visible=null) =>
            SceneObservation.TryObserve(scene,new(),start,input,visible);
        foreach (var request in new[] { "I examine the brass disc closely.", "Take a closer look at the disc",
            "Inspect the brass disc for a scratch", "What do I notice about the disc?", "Examining the brass disc" })
        {
            var result=Read(request);
            Check.That(result?.Action.Id==WorldStudy.ActionId && result.Value.State.Studies.Single() is
                { Source:"passage",Evidence:First,Interpretation:null } &&
                result.Value.State.Facts.Count==0 && result.Value.State.Minute==0 &&
                result.Value.State.PersonalItems.Count==0 && !result.Value.Action.Passage.Contains("workbench"),
                $"a visual request uses the exact local sentence and no extra effects ({request})");
        }
        Check.That(Read("Watch Eli")?.State.Studies.Single().Evidence=="Eli waits by the rail." &&
            Read("Inspect the copper pipe",Next)?.State.Studies.Single().Evidence==Next && Read("Inspect the disc",Next)==null,
            "a present person or a detail on the current page can be observed without using earlier wording");
        foreach (var request in new[] { "Don't inspect the disc", "Never inspect the disc", "Look at the blue disc",
            "Examine the brass", "Examine the scratchpad", "Examine marks", "Study hangs", "Study the",
            "Inspect the disc and turn it", "Examine the disc without looking", "Open the disc",
            "Look inside the disc", "Inspect under the disc", "Study the disc for a hidden code", "Study the disc for a code",
            "Examine the disc through a wall", "Study the disc or the paper", "Imagine a disc", "Study it",
            "Inspect the blue ribbon", "Analyze the source of the noise", "Inspect the disc for marks",
            "Évite de regarder le disque", "Je n’examine pas le disque", "Inspect the disc; leave" })
            Check.That(Read(request)==null,$"no partial acceptance of an unsupported instruction ({request})");
        foreach (var passage in new[] { "The brass disc is missing.", "Iva remembers a brass disc on the table.",
            "“The brass disc hangs above the door,” Eli said.", "If a brass disc hung above the door, it would shine.",
            "A brass disc might rest on the table.", "The brass disc is not on the table.",
            "A brass disc is hidden on the shelf.", "The brass disc is a story.", "Paper hangs on the shelf." })
            Check.That(Read("Inspect the brass disc",passage)==null,"imagined, quoted, uncertain or absent details are unavailable");

        const string french="Une étoile argentée brille sur le volet.";
        foreach (var request in new[] { "J’examine l’étoile.", "Regarder attentivement le volet", "Observer cette étoile argentée de près",
            "Je voudrais étudier l'étoile", "Scrute l’étoile en détail" })
            Check.That(Read(request,french)?.State.Studies.Single().Evidence==french,
                $"French articles, contractions and modifiers keep the exact evidence ({request})");
        Check.That(Read("Regarder le horizon","Une lumière brille à l’horizon.")!=null &&
            Read("Guetter les billes","Une secousse fait rouler les billes.")?.State.Studies.Count==1 &&
            Read("Inspecter la passerelle","Une passerelle dépasse du quai.")?.State.Studies.Count==1 &&
            Read("Watch the flags","Two white flags flutter above the quay.")!=null &&
            Read("Observe the flags","The white flags flutter above the quay.")!=null &&
            Read("Observer le volet","Le volet ne se trouve pas sur le mur.")==null &&
            Read("Observer le volet et le fermer",french)==null &&
            Read("Observer le volet","Elle rêvait du volet sur le mur.")==null,
            "French elision, negation, imagined details and multiple actions are distinct");

        void Ambiguous(string text,string request)
        {
            try { Read(request,text); throw new InvalidOperationException("The response chose a target without clarification."); }
            catch (ClarificationNeeded choice)
            {
                Check.That(choice.Options.Count==2 && choice.Options.Distinct().Count()==2 &&
                    choice.Options.All(option=>Read(option,text)?.State.Studies.Count==1),
                    "clarification returns two usable requests drawn only from the visible text");
            }
        }
        Ambiguous("A red lamp glows. A blue lamp hangs beside it.","Inspect the lamp");
        Ambiguous("La lampe rouge clignote. La lampe bleue brille.","Examiner la lampe");
        Ambiguous("A lamp on the shelf glows. A lamp on the desk flickers.","Watch the lamp");
        Check.That(start.Revision==0 && start.Studies.Count==0,"clarification leaves the reading untouched");

        var blind=Edition(First,new() { Senses=["hearing"],Perceptions=[new("hearing","Le vent siffle.")] });
        var blindStart=StoryEngine.Start(blind);
        Check.Throws<InvalidOperationException>(()=>SceneObservation.TryObserve(blind,new(),blindStart,"I study the disc"),
            "visible prose cannot restore missing sight");
        Check.That(SceneObservation.TryObserve(blind,new(),blindStart,"Écouter attentivement.")?.Action.Passage=="Le vent siffle.",
            "a French listening request can use an established audible cue");
        var blocked=Edition(First,new() { OutOfReach=["disc"] });
        var blockedState=StoryEngine.Start(blocked);
        Check.That(SceneObservation.TryObserve(blocked,new(),blockedState,"I inspect the brass disc closely")==null &&
            SceneObservation.TryObserve(blocked,new(),blockedState,"Inspect the brass disc")==null,
            "a reach restriction also applies to the free wording");
        var duplicate=Edition("The shelf is white.");
        duplicate.Scenes[0].InitialPlacements.AddRange([new("red","red lamp","shelf"),new("blue","blue lamp","shelf")]);
        var pieces=StoryEngine.Start(duplicate);
        Check.Throws<ClarificationNeeded>(()=>SceneObservation.TryObserve(duplicate,new(),pieces,"Inspect the lamp"),
            "two distinct visible props also require clarification");
        Check.That(SceneObservation.TryObserve(duplicate,new(),pieces,"Examine red lamp") is { } red &&
            !red.Action.Passage.Contains("blue"),"a qualified inspection singles out its object");
        var distant = start with { PersonalItems=[new(Guid.NewGuid(),"brass disc",null,"bench") { Placement=new("scene:home","shelf","on") }] };
        Check.That(SceneObservation.TryObserve(scene,new(),distant,"I study the brass disc")==null,
            "a previously observed object in another room is unavailable");

        var guide=new WorldGuide { Entries=[new() { Name="brass disc",Id="disc",Status="established",PublicFrom=2,
            Kind="object",Description="A concealed seal marks the disc.",Source="Later",Tags=["scene:bench"] }] };
        Check.That(SceneObservation.TryObserve(scene,guide,start,"I study the disc")==null &&
            Read("Study the register","The register lies beside the lamp.")==null,
            "unpublished guide entries and an authored inspection with requirements stay protected");
        var source=Edition(First+"\n\n"+Second,narrator:true);
        source.Scenes[0].Interventions.Add(new("stop",First.Length,"begin"));
        var sourceState=StoryEngine.Start(source);
        Check.That(SceneObservation.TryObserve(source,new(),sourceState,"Study the workbench",First)==null &&
            SceneObservation.TryObserve(source,new(),sourceState,"Look around")==null &&
            SceneObservation.TryObserve(source,new(),sourceState,"Look around",First)==null &&
            StoryEngine.Apply(source,sourceState,"begin",First.Length).Revision==1,
            "source markers never supply unread wording to the fallback");
    }

    private static async Task CheckReader()
    {
        var temp=Directory.CreateTempSubdirectory("numa-observation-");
        try
        {
            var book=Edition(First+" "+Second);
            var assets=temp.CreateSubdirectory("assets");
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,book.Cover));
            await File.WriteAllBytesAsync(Path.Combine(temp.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(temp.FullName,"world.json"),"""{"entries":[]}""");
            var catalog=new BookCatalog(temp.FullName);
            var store=new MemoryStore();
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,true);
            var (offline,local)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,store,new TestIdentity("focus"),writer,menus);
            var resume=new ReaderLibrary(catalog,store,new TestIdentity("focus"),offline,local);
            var start=await resume.StartAsync(book.Id);
            var calls=provider.Calls;
            var study=await reader.CustomAsync(start.Id,start.Revision,"Inspect the brass disc for a scratch",start.SubmissionId);
            var replay=await reader.CustomAsync(start.Id,start.Revision,"Inspect the brass disc for a scratch",start.SubmissionId);
            Check.That(provider.Calls==calls && study.Revision==1 && replay.Revision==1 &&
                study.Paragraphs.Single().Contains(First) && (await resume.GetAsync(start.Id)).Paragraphs.SequenceEqual(study.Paragraphs),
                "the live-enabled reader cites and replays literal observations without provider calls");
            var work=await resume.CustomAsync(start.Id,study.Revision,"Begin work");
            var current=await resume.CustomAsync(start.Id,work.Revision,"Take a closer look at the pipe");
            Check.That(current.Paragraphs.Single().Contains(Next),"the reader uses the latest displayed outcome");
            await Check.ThrowsAsync<InvalidOperationException>(()=>resume.CustomAsync(start.Id,current.Revision,"Study the disc"),
                "a later study cannot silently use a previous passage");
            var published=catalog.Current(book.Id);
            var preview=PreviewNavigation.Open(published,published.StartReading(null));
            var found=await PreviewNavigation.AdvanceAsync(published,preview,null,"I examine the disc",()=>writer);
            Check.That(found.State.Studies.Single().Evidence==First && provider.Calls==calls,
                "Studio uses the same zero-call path");
        }
        finally { temp.Delete(true); }
    }
}
