using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class HistoryScopeChecks
{
    private const string Scope = "alternate";
    private const string Speech = "“Keep the chain.”";

    private static StoryAction Choice(string id,string? to) => new()
    {
        Id=id,Label="Choose "+id,Passage="The chain shifts.",To=to
    };

    private static Scene Place(string id,int chapter,string? scope,params StoryAction[] actions) => new()
    {
        Id=id,Location="The lock",Title="Rope and chain",ViewpointId="ivo",ViewpointName="Ivo",
        Chapter=chapter,HistoryScope=scope,Ending=actions.Length==0,Actions=[.. actions],
        ViewpointPortrait=id=="pier" ? "before.jpg" : null, Passage=Speech,
        Speech=[new(0,Speech.Length,"ivo")]
    };

    private static BookEdition Edition(int version=BookEdition.HistoryFormat) => new()
    {
        FormatVersion=version,Id="sluice",Edition="1.0",Title="The lock",Author="Writer",
        Description="Two outcomes at one site.",Cover="cover.jpg",StartScene="pier",
        NarrativeStyle=new(){Tense="Present",Perspective="Third",Tone="Quiet"},IncidentalPolicy=new(),
        Characters=[new(){Id="ivo",Name="Ivo",ReadingVoice=new(){Register=24,Changes=[new(2,88)]}}],
        Scenes=[
            Place("pier",1,null,Choice("open","expected"),Choice("hold","changed")),
            Place("changed",2,Scope,Choice("cross","next")),
            Place("next",3,Scope,Choice("moor","south")),
            Place("south",4,Scope),
            Place("expected",2,null,Choice("sail","sea")),
            Place("sea",4,null)
        ],
        Rules=[
            new(){Locations=["The lock"],Action=Choice("board","expected")},
            new(){Action=Choice("watch",null)},
            new(){Scenes=["changed"],Action=Choice("wait",null)}
        ]
    };

    internal static async Task RunAsync()
    {
        var book=Edition();
        var opening=StoryEngine.Start(book);
        var alternate=StoryEngine.Apply(book,opening,"hold");
        var restored=JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(alternate))!;
        var edition=new PublishedBook(book,new WorldGuide(),"scope",new Dictionary<string,string>());
        var options=StoryEngine.Available(book,restored);
        Check.That(options.Any(a=>a.Id=="wait") && options.All(a=>a.Id is not ("board" or "watch")) &&
            StoryEngine.ResolveCustom(book,restored,"Choose board")==null &&
            !StoryEngine.NamesPreparedAction(book,restored,"Choose board") &&
            StoryEngine.Suggest(book,restored).All(a=>a.Id is not ("board" or "watch")),
            "a location rule or universal action cannot escape an alternate route, but an approved local rule survives");
        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,restored,"board"),
            "an action recorded before commitment cannot be replayed after commitment");
        var preview=PreviewNavigation.Open(edition,restored);
        await Check.ThrowsAsync<InvalidOperationException>(()=>PreviewNavigation.AdvanceAsync(
            edition,preview,"board",null,()=>null),"Studio cannot submit a stale location action");
        Check.That(StoryEngine.Apply(book,opening,"board").SceneId=="expected" &&
            StoryEngine.ResolveCustom(book,opening,"Choose watch")=="watch" &&
            StoryEngine.Apply(book,restored,"cross").SceneId=="next","a skipped commitment keeps its unmodified global rules");

        var canonical=StoryEngine.Apply(book,opening,"open");
        book.FindScene("expected")!.ReaderPortraits=new Dictionary<string,(string,bool)> { ["ivo"]=("after.jpg",true) };
        var firstBlock=PassageLayout.Current(book,preview).Single(b=>b.Speaker=="Ivo");
        var otherBlock=PassageLayout.Current(book,PreviewNavigation.Open(edition,canonical)).Single(b=>b.Speaker=="Ivo");
        Check.That(firstBlock.Portrait=="before.jpg" && otherBlock.Portrait=="after.jpg" &&
            JsonSerializer.Deserialize<JsonElement>(firstBlock.Voice).GetProperty("register").GetInt32()==24 &&
            JsonSerializer.Deserialize<JsonElement>(otherBlock.Voice).GetProperty("register").GetInt32()==88,
            "a later chapter cannot impose the original outcome's portrait or voice on the changed history");

        Check.That(ChapterReplay.Targets(book).All(s=>s.HistoryScope==null) &&
            ChapterReplay.Plan(book,2,"ivo",scenario=>new EditionOpening(book).Start(scenario),default) is {Actions:["open"]} &&
            ChapterReplay.Plan(book,3,"ivo",_=>opening,default)==null &&
            edition.Coverage("ivo").Scenes==2,
            "chapter navigation and the opening chart use original scenes even when alternate scenes come first");

        void Invalid(Action<BookEdition> change)
        {
            var broken=Edition();
            change(broken);
            Check.Throws<BookValidationException>(broken.Validate,"a history cannot be entered or left through a shortcut");
        }
        Invalid(b=>b.Scenarios.Add(new(){Id="shortcut",Title="Shortcut",Scene="changed"}));
        Invalid(b=>b.Scenes[1].Actions.Add(Choice("slip","expected")));
        Invalid(b=>b.Scenes[0].Actions.Add(Choice("parallel","next")));
        Invalid(b=>b.Rules.Add(new(){Scenes=["next"],Action=Choice("unwind","sea")}));
        Invalid(b=>b.Rules.Add(new(){Action=Choice("jump","changed")}));
        Invalid(b=>b.Scenes[2]=Place("next",3,"another",Choice("moor","south")));
        Check.Throws<BookValidationException>(()=>Edition(BookEdition.SimulationFormat).Validate(),
            "a pre-30 package cannot silently opt into history scopes");
        var legacy=Edition(BookEdition.SimulationFormat);
        legacy.Scenes[1]=Place("changed",2,null,Choice("cross","next"));
        legacy.Scenes[2]=Place("next",3,null,Choice("moor","south"));
        legacy.Scenes[3]=Place("south",4,null);
        var unscoped=StoryEngine.Apply(legacy,StoryEngine.Start(legacy),"hold");
        Check.That(StoryEngine.ResolveCustom(legacy,unscoped,"Choose board")=="board",
            "legacy scenes retain the original edition-wide rule semantics");
        Travel();
        Console.WriteLine("Passed history scope, cross-route rejection, chapter navigation, voice and portrait continuity.");
    }

    private static void Travel()
    {
        var book=Edition();
        static StoryAction Walk(string id,string destination) => new()
        {
            Id=id,Label="Walk "+id,Passage="Ivo walked.",To=destination,Minutes=3
        };
        book.Scenes[0].Actions.Add(Walk("west","jetty"));
        book.Scenes.Add(Place("jetty",1,null,Walk("east","pier")));
        book.Scenes[4].Actions.Add(Walk("north","lodge"));
        book.Scenes.Add(Place("lodge",2,null,Walk("back","expected")));
        book.Scenes[2]=new Scene
        {
            Id="next",Title="The hillside",Location="The lodge",Chapter=3,
            ViewpointId="ivo",ViewpointName="Ivo",HistoryScope=Scope,
            Passage="Ivo reached the lodge.",Actions=[Choice("moor","south")]
        };
        var start=StoryEngine.Start(book);
        var changed=StoryEngine.Apply(book,start,"hold");
        var a=new MapPoint(48,2);
        var b=new MapPoint(48,2.001);
        var c=new MapPoint(48.001,2);
        var map=new StoryGeography
        {
            Version=1,Credit="The lock",
            Places=[new("a","Lock","town",a),new("b","Jetty","landmark",b),new("c","Lodge","landmark",c)],
            Scenes=[new("pier","a"){KnownPlaces=["b","c"]},new("expected","a"),new("jetty","b"),new("lodge","c"),new("next","c")],
            Journeys=[new("pier","west","walk",120){Path=[a,b]},new("jetty","east","walk",120){Path=[b,a]},
                new("expected","north","walk",240){Path=[a,c]},new("lodge","back","walk",240){Path=[c,a]}]
        };
        map.Validate(book);
        var here=map.EarlierSite(book,book.FindScene(changed.SceneId)!)!;
        Check.That(here?.SceneId=="pier" && map.WalksFrom(book,changed,here).Single().PlaceId=="b",
            "a known public walk survives commitment, but a newly opened source route cannot be borrowed");
        var displaced=StoryEngine.Apply(book,changed,"cross");
        var current=map.At(displaced.SceneId)!;
        Check.That(current.PlaceId=="c" && !map.WalksFrom(book,displaced,current).Any() &&
            !map.WalksFrom(book,displaced,here!).Any(),
            "a newly reached site keeps its own map point and cannot depart from the old location");
    }
}
