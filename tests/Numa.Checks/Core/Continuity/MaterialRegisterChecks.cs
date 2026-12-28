using System.Security.Cryptography;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MaterialRegisterChecks
{
    private const string Name="velins";
    private const string Evidence="The velins were beyond the partition.";
    private const string Rhythm="Two unequal beats crossed the slate.";
    private const string Recognition="The short second beat reminded Enid of Mira's walk.";
    private const string Opening="Mira showed Enid the velins. "+Rhythm;

    internal static async Task RunAsync(string? source=null,string? edition=null)
    {
        if (source!=null && edition!=null)
        {
            var book=StoryPackage.Load(Path.GetFullPath(edition)).Book;
            using var index=JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(source,"index.json")));
            var file=index.RootElement.GetProperty("source").GetProperty("path").GetString()!;
            BookProjectFiles.CheckPath(file);
            await using var master=File.OpenRead(Path.Combine(source,file));
            var digest=Convert.ToHexString(await SHA256.HashDataAsync(master));
            var rehearsal=await ThemeRehearsal.LoadAsync(Path.Combine(source,"world-details","continuity","numa-responses.json"),
                book,digest,default);
            var notes=rehearsal.WardrobeNotes;
            var warnings=MaterialRegister.Conflicts(book,notes,default).ToArray();
            Console.WriteLine($"{book.Title} {book.Edition} · {notes.Count} observations in " +
                $"{notes.DistinctBy(n=>book.FindScene(n.SceneId)!.Chapter).Count()} chapters · " +
                $"{notes.Where(n=>n.Identified).DistinctBy(n=>n.Article.Key).Count()} article identities · " +
                $"{notes.Where(n=>n.ByClass).DistinctBy(n=>n.Article.Key).Count()} article classes · " +
                $"{notes.Count(n=>n.Unlinked)} unlinked details · {notes.Count(n=>n.Signal!=null)} sensory associations · " +
                $"{notes.Count(n=>n.Echo!=null)} cross-chapter comparisons · " +
                $"{warnings.Length} conflicts with compiled wearables.");
            foreach (var group in notes.Where(n=>n.Signal!=null).GroupBy(n=>n.Signal!.Sense))
                Console.WriteLine($"{group.Key} · {group.Count()}");
            Check.That(notes.Count>0 && warnings.Length==0,"the source and active edition must agree");
            if (notes.Any(n=>n.Echo!=null))
            {
                var review=new ThemeReview(null,null,null,book,null,null) { WardrobeNotes=notes };
                var comparisons=review.Entries(default).Where(r=>r.Kind.StartsWith("Material comparison · ",StringComparison.Ordinal)).ToArray();
                Check.That(comparisons.Length==notes.Count(n=>n.Echo!=null) &&
                    comparisons.All(c=>c.Evidence.Count()==2 && c.Chapters.First()<c.Chapters.Last() &&
                        c.Fields.Any(f=>f.Label=="Competing interpretation" && f.Value!=c.Summary)),
                    "the source register reaches the editorial review with both quotations and competing interpretations");
            }
        }
        Listening();
        Footing();
        Console.WriteLine("Passed cited register evidence, closed doors, familiarity, sound timing, posture, fatigue and surface changes.");
    }

    private static BookEdition Sounds(string barrier="door",bool carries=true,string signature="two-beats",
        int format=BookEdition.ThematicDevelopmentFormat,bool soundOnly=false)
    {
        var item=new Wearable("mira-pair",Name,Opening.Split('.')[0]) { WearerId="mira",Material="oak",
            Sound=new("hearing",Rhythm),Acoustics=new("slate","two-beats","heeltap") };
        var later=item with { Evidence=Evidence,Acoustics=new("slate",signature,"heeltap")
            { ThroughDoor=carries,FamiliarAfter=2 },
            Reminders=[new("evening",new("hearing",Recognition) { Evidence=Rhythm }),
                new("morning",new("hearing","The first demonstration came back to Enid.") { Evidence=Rhythm })] };
        static PhysicalDemand Noticed(string choice,string key,string text) => new(choice)
            { Wear=new("mira-pair") { Encounter=new(key,"hearing",text) { PartnerId="mira" } } };
        return new()
        {
            Id="grove",Edition="1.0",FormatVersion=format,Title="Grove",Author="Writer",Cover="cover.png",
            Description="On the slate.",StartScene="a",
            NarrativeStyle=new() { Tense="Present",Perspective="Third person",Tone="Quiet" },IncidentalPolicy=new(),
            Scenes=[
                new() { Id="a",Chapter=1,Title="Morning",Location="Landing",Passage=Opening,
                    ViewpointId="enid",ViewpointName="Enid",People=[new() { Id="mira",Name="Mira" }],
                    World=new() { Body=new("listener","Standing",2,4,[
                        Noticed("a7","morning","Enid heard the morning rhythm."),
                        Noticed("f6","evening","Mira repeated the rhythm at dusk.")]) { Wardrobe=[item] } },
                    Actions=[new() { Id="a7",Label="Hear the first demonstration",Passage="Enid heard the morning rhythm." },
                        new() { Id="f6",Label="Stay for the second demonstration",Passage="Mira repeated the rhythm at dusk." },
                        new() { Id="a9",Label="Leave the landing",Passage="Enid stepped inside.",To="b" }] },
                new() { Id="b",Chapter=2,Title="Night",Location="Room",Passage=Evidence+" "+Rhythm,
                    ViewpointId="enid",ViewpointName="Enid",People=[new() { Id="mira",Name="Mira" }],
                    World=new() { Body=new("listener","Standing",2,4,[
                        new("s1") { Wear=soundOnly ? new("mira-pair") { Senses=["hearing"] } :
                            new("mira-pair") { Recall="evening" } }]) { Wardrobe=[later] },
                        Social=new() { Attention=[new("enid",Evidence) { SpeakerId="mira",Barrier=barrier,Noise=["storm"] }] } },
                    Actions=[new() { Id="s1",Label=soundOnly ? "Count the beats" : "Recall Mira's demonstration",
                            Passage=soundOnly ? "Enid counted two." : "The interval was the same." },
                        new() { Id="close",Label="Wait in the room",Passage="Enid waited.",To="c" }] },
                new() { Id="c",Chapter=3,Title="End",Location="Room",Passage="It was late.",
                    ViewpointId="enid",ViewpointName="Enid",Ending=true }
            ]
        };
    }

    private static void Listening()
    {
        static Reading Enter(BookEdition book,params string[] steps)
        {
            var reading=StoryEngine.Start(book);
            foreach (var step in steps.Append("a9")) reading=StoryEngine.Apply(book,reading,step);
            return EditionPlaytest.Restore(reading);
        }
        static SoundFrame Frame(BookEdition book,Reading state)
        {
            var published=new PublishedBook(book,new(),"grove",new Dictionary<string,string>());
            return SoundFrame.FromReading(published,PreviewNavigation.Open(published,state));
        }
        var book=Sounds();
        var repeated=Enter(book,"f6","f6");
        var earned=Enter(book,"a7","f6");
        var site=book.Scenes[1];
        var anySound=Sounds(format:BookEdition.TreatmentFormat,soundOnly:true);
        var unknown=Enter(anySound);
        var wall=Sounds(barrier:"wall",format:BookEdition.TreatmentFormat,soundOnly:true);
        Check.That(StoryEngine.ResolveCustom(anySound,unknown,"Count the beats")=="s1" &&
            !Embodiment.Visible(anySound,anySound.Scenes[1],unknown).Contains(Recognition) &&
            StoryEngine.ResolveCustom(wall,Enter(wall),"Count the beats")==null,
            "a sound can support counting without identifying the wearer or seeing through the door");
        Check.Throws<BookValidationException>(Sounds(soundOnly:true).Validate,"a new sensory decision requires format 51");
        Check.That(!StoryEngine.Available(book,repeated).Any(a=>a.Id=="s1") &&
            StoryEngine.ResolveCustom(book,earned,"Recall Mira's demonstration")=="s1" &&
            Embodiment.Visible(book,site,earned).Contains(Recognition) &&
            !Embodiment.Visible(book,site,earned).Contains(Evidence) &&
            !Embodiment.Visible(book,site,repeated).Contains(Recognition),
            "familiarity comes from distinct encounters and the door remains opaque");
        var frame=Frame(book,earned);
        Check.That(frame.Anchors.Count(a=>a.Cue=="heeltap")==1 &&
            SoundDirector.Local(frame).Cues?.Any(c=>c.Clip=="heeltap" && c.Word==frame.Anchors.Single(a=>a.Cue=="heeltap").Word)==true &&
            !JsonSerializer.Serialize(frame).Contains("two-beats"),"time an unfamiliar physical sound locally without the signature key");
        foreach (var blocked in new[] {Sounds("wall"),Sounds(carries:false)})
        {
            var silent=Enter(blocked,"a7","f6");
            Check.That(SceneObservation.TryObserve(blocked,new(),silent,"listen")==null &&
                !Frame(blocked,silent).Anchors.Any(a=>a.Cue=="heeltap") &&
                StoryEngine.ResolveCustom(blocked,silent,"Recall Mira's demonstration")==null,
                "the ordinary hearing, sound and action paths agree when a barrier blocks the contact");
        }
        var storm=StoryEnvironment.Change(book,earned,new("Storm","Thunder nearby.","Thunder rolled.","rain","thunder",
            earned.Revision+1) { Kind="storm" }).State;
        Check.That(!Embodiment.Visible(book,site,storm).Contains(Recognition),"interfering sound blocks the inference");
        Check.Throws<BookValidationException>(Sounds(signature:"other").Validate,"a different sound cannot borrow familiarity");
        Check.Throws<BookValidationException>(Sounds(format:BookEdition.ThematicFormat).Validate,"preserve the previous version");
        var note=new WardrobeReference("b","heard",new("mira-pair",Name,Evidence),"passage","The door still blocks sight.")
            { Signal=new("sight","partition") };
        MaterialRegister.Validate(book,[note],default);
        Check.That(MaterialRegister.Conflicts(book,[note],default).Any(),"review missing material rather than claiming continuity");
        Check.Throws<InvalidDataException>(()=>MaterialRegister.Validate(book,[note,note],default),"duplicate observations");
        Check.Throws<InvalidDataException>(()=>MaterialRegister.Validate(book,[note with { Signal=new("hearing",Rhythm) }],default),
            "a sensory cue must be part of the cited detail");
        var prior=note with { SceneId="a",Use="seen",Article=note.Article with { Evidence="Mira showed Enid the velins." },
            Signal=null };
        var echo=new MaterialEcho("a",prior.Article.Key,prior.Article.Evidence,"recurrence",
            "The sound recalls the earlier demonstration.","The partition may alter the rhythm.");
        var later=note with { Echo=echo };
        MaterialRegister.Validate(book,[later,prior],default);
        Check.Throws<InvalidDataException>(()=>MaterialRegister.Validate(book,[later],default),
            "a chapter reference is insufficient without the earlier article quotation");
        Check.Throws<InvalidDataException>(()=>MaterialRegister.Validate(book,[prior,later with
            { Echo=echo with { EarlierScene="b",EarlierEvidence=Evidence } }],default),"a circular comparison has no history");
        Check.Throws<InvalidDataException>(()=>MaterialRegister.Validate(book,[prior,later with
            { Echo=echo with { Alternative=echo.Reading } }],default),"require two distinct interpretations");
        var group=new[]{prior,later}.Select(n=>n with { ByClass=true,Article=n.Article with { Category="quay shoes" } }).ToArray();
        Check.Throws<InvalidDataException>(()=>MaterialRegister.Validate(book,group,default),
            "a recurring class of articles cannot establish physical identity");
        MaterialRegister.Validate(book,[group[0],group[1] with { Echo=echo with { Relation="contrast" } }],default);
    }

    private static void Footing()
    {
        const string words="Her marlets stood on the stone. The ties were in reach.";
        const string step="Her stride shortened.";
        static PhysicalProfile Body(PhysicalDemand[] rules) => new("worker","Standing",2,6,rules)
        {
            Clothing="marlets",Wardrobe=[
                new("pair","marlets","Her marlets stood on the stone.") { Material="oak",HeelMm=145,PlatformMm=45,Outfit="marlets" },
                new("other","ties","The ties were in reach.") { Material="oak",HeelMm=100,PlatformMm=0,Outfit="ties" }]
        };
        static PhysicalDemand Walk(string action,WearFooting footing) => new(action)
        {
            Effort=1,Posture="Standing",Wear=new("pair") { Alternatives=["other"],MinimumRiseMm=100,
                Movement=new(words) { Footing=footing } }
        };
        var book=new BookEdition
        {
            Id="pass",Edition="1.0",FormatVersion=BookEdition.ThematicDevelopmentFormat,Title="Pass",Author="Writer",
            Cover="cover.png",Description="A narrow pass.",StartScene="a",
            NarrativeStyle=new() { Tense="Present",Perspective="Third person",Tone="Quiet" },IncidentalPolicy=new(),
            Scenes=[
                new() { Id="a",Chapter=1,Title="First step",Location="Pass",Passage=words,
                    World=new() { Body=Body([Walk("step",new("stone",step))]) },
                    Actions=[new() { Id="step",Label="Shorten the stride",Passage=step },
                        new() { Id="leave",Label="Enter the gallery",Passage="She entered.",To="b" }] },
                new() { Id="b",Chapter=2,Title="Grating",Location="Gallery",Passage=words,
                    World=new() { Body=Body([Walk("cross",new("stone",step) { RequiresGait=step,MaximumFatigue=1 }),
                        Walk("fit",new("stone","She moved freely.") { MaximumPlatformMm=35,MaximumHeelMm=120 }),
                        new("sit") { EndPosture="Seated" },new("change") { EndClothing="ties" }]) },
                    Actions=[new() { Id="cross",Label="Cross the lip",Passage="She crossed." },
                        new() { Id="fit",Label="Step into the slot",Passage="The heel cleared the rim." },
                        new() { Id="sit",Label="Sit down",Passage="She sat." },
                        new() { Id="change",Label="Change into ties",Passage="She put on the ties." },
                        new() { Id="leave",Label="Go home",Passage="She went home.",To="c" }] },
                new() { Id="c",Chapter=3,Title="End",Location="Home",Passage="It was late.",Ending=true }
            ]
        };
        var start=StoryEngine.Start(book);
        Reading Act(Reading s,string id)=>EditionPlaytest.Restore(StoryEngine.Apply(book,s,id));
        bool Can(Reading s,string id)=>StoryEngine.Available(book,s).Any(a=>a.Id==id);
        var entered=Act(Act(start,"step"),"leave");
        var changed=Act(entered,"change");
        Check.That(Can(entered,"cross") && !Can(Act(start,"leave"),"cross") &&
            !Can(Act(entered,"cross"),"cross") && !Can(Act(entered,"sit"),"cross") &&
            !Can(entered,"fit") && Can(changed,"fit") && !Can(changed,"cross") &&
            Embodiment.Visible(book,book.Scenes[1],entered).Contains(step) &&
            !Embodiment.Visible(book,book.Scenes[1],changed).Contains(step),
            "an earned gait crosses scenes and responds to fatigue, posture and absolute clearances independently of rise");
    }
}
