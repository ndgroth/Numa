using System.Text.Json;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Microsoft.AspNetCore.Http;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class WearableChecks
{
    private const string Appearance = "Alda wore the patent leather zels.";
    private const string Noise = "Her heels clicked slowly on marble.";
    private const string Canvas = "The canvas shoes had soft soles.";
    private const string Meaning = "Alda remembered the three knocks that used to open the archive.";
    private const string Listen = "Count the three knocks";
    private const string Answer = "Repeat the archive signal";
    private const string Remove = "Change into canvas shoes";
    private const string Reach = "Use the high latch";
    private const string Climb = "Climb the narrow ladder";

    private static Wearable Article() => new("working-pair","zels",Appearance)
    {
        Outfit="Work clothes", Material="patent leather", HeelMm=95, PlatformMm=25,
        Traits=new Dictionary<string,string> { ["Sole"]="cork", ["Fastening"]="braided tie" },
        Sound=new("hearing",Noise),
        Association=new("hearing",Meaning) { Evidence=Noise, When=new("taps","observed") }
    };

    private static (StoryPackage Package,string Actor) Compile()
    {
        string[] lines = ["Alda stopped beside the archive bell. She could count three knocks.",
            $"{Appearance} {Noise} {Canvas}", "Alda took the long way home."];
        var chapters = lines.Select((line,i) => new ImportedChapter(i+1,$"Day {i+1}",
            [new("bell-"+(i+1),i+1,i+1,line)])).ToArray();
        var source = new ImportedBook("Bells.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The bell","Writer","",["Alda"]));
        var actor = draft.Cast.Single(c => c.Name == "Alda").Id;
        static SceneChoice Local(string label, string outcome) => new(label,outcome,"",null,null,"","") { Local=true };
        var route = draft.Scenes.Where(s => s.Viewpoint == FullBookCompiler.BaselineId).ToList();
        foreach (var (index,line) in lines.Index())
        {
            var proof = new StudioEvidence($"bell-{index+1}",line);
            var choices = new List<SceneChoice> { new("Continue as Alda","I move on.","",null,null,"","") };
            CitedSceneWorld? world = null;
            if (index == 0)
            {
                choices.Add(Local(Listen,"The third knock followed the first two."));
                world = new() { Reality=new(new() { Impressions=[new("taps",actor,"clue","Three knocks.")
                    { ActionId=Listen,Sense="hearing" }] },"source",proof) };
            }
            if (index == 1)
            {
                choices.AddRange([Local(Reach,"I lifted the latch."),Local(Climb,"I climbed."),
                    Local(Answer,"I tapped three times."),Local(Remove,"I changed shoes.")]);
                var profile = new PhysicalProfile("climber","Standing",2,4,[
                    new(Reach) { Wear=new("working-pair") { Alternatives=["flats"],MinimumRiseMm=70 },Effort=1 },
                    new(Climb) { Wear=new("working-pair") { Alternatives=["flats"],MaximumRiseMm=69 } },
                    new(Answer) { Wear=new("working-pair") { NeedsAssociation=true } },
                    new(Remove) { Clothing="Work clothes", EndClothing="Canvas shoes" }
                ]) { Clothing="Work clothes",Wardrobe=[Article(),new("flats","canvas shoes",Canvas)
                    { Material="canvas",Outfit="Canvas shoes",HeelMm=0,PlatformMm=0 }] };
                world = new() { Body=new(profile,"source",proof) };
            }
            route.Add(new(index+1,index+1,actor,chapters[index].Title,"Archive",line,[],[],[proof],[],choices)
                { World=world,SourceContext=line });
        }
        var site=route.Single(s=>s.Viewpoint==actor && s.Chapter==2);
        var reviewed=WardrobeEdit.Apply(site,new FormCollection(new()
        {
            ["articleEdit"]="yes",["articleMode"]="revise",["articleKey"]="working-pair",
            ["articleMaterial"]="patent leather",["articleHeel"]="95",["articlePlatform"]="25"
        }));
        Check.That(reviewed?.Body?.Rule.Wardrobe?.First() is { EffectiveRiseMm:70,Association.Text:Meaning },
            "editorial changes preserve conditional associations");
        route[route.IndexOf(site)]=site with {World=reviewed};
        var manuscript = draft with { Scenes=route };
        var restored = JsonSerializer.Deserialize<StudioDraft>(
            JsonSerializer.SerializeToUtf8Bytes(manuscript,StudioWorkspace.Json),StudioWorkspace.Json)!;
        var settings = restored.Scenes.Single(s => s.Viewpoint == actor && s.Chapter == 2);
        Check.That(SceneWorldPreparation.Problem(settings,settings.World!,new(restored),
            SceneWorldPreparation.Items(settings),id => id == "bell-2" ? lines[1] : null) == null &&
            settings.World!.ReviewDetails(settings).Any(d => d.Description.Contains("Effective rise 70 mm") &&
                d.Description.Contains(Answer) && d.Description.Contains("patent leather")),
            "Studio preserves the authored dimensions, evidence and local choices through draft serialization");
        return (EditionCompiler.Rehearse(restored,source,[actor]),actor);
    }

    internal static async Task RunAsync()
    {
        var (package,actor) = Compile();
        var book = package.Book;
        var start = package.StartReading($"as-{actor}");
        string? Find(Reading state,string command) => StoryEngine.ResolveCustom(book,state,command);
        Reading Act(Reading state,string command) => EditionPlaytest.Restore(StoryEngine.Apply(book,state,Find(state,command)!));
        Reading Continue(Reading state) => Act(state,"Continue as Alda");
        var skipped = Continue(start);
        var heard = Continue(Act(start,Listen));
        var scene = book.FindScene(heard.SceneId)!;
        var eligible = StoryEngine.Available(book,heard);
        Check.That(book.FormatVersion == BookEdition.EncounterFormat &&
            scene.World?.Body?.Wardrobe is [{ EffectiveRiseMm:70,Material:"patent leather" },{ EffectiveRiseMm:0 }] &&
            Find(heard,Reach) != null && Find(heard,Climb) == null && eligible.All(a => a.Label != Climb) &&
            Act(heard,Reach).BodyHistory.Last().Fatigue == 1,
            "a 95 mm heel on a 25 mm platform gives exactly 70 mm of rise for typed and suggested choices");
        Check.That(Find(skipped,Answer) == null && Find(heard,Answer) == eligible.Single(a => a.Label == Answer).Id &&
            !PassageSafety.Allows(book,scene,skipped,Meaning) && PassageSafety.Allows(book,scene,heard,Meaning) &&
            Embodiment.Visible(book,scene,heard).Contains(Meaning) && !Embodiment.Visible(book,scene,skipped).Contains(Meaning),
            "the observation is personal to the played route and is not guessed from the material");
        Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book,skipped,Find(heard,Answer)!),
            "committing another history's association by ID fails");
        var listening = SceneObservation.TryObserve(book,package.Guide,heard,"listen");
        Check.That(listening is { } result && result.Action.Passage.Contains(Meaning) &&
            result.State.CharacterMemories.Any(m => m.CharacterId == actor && m.Item.Contains(Meaning)) &&
            SoundDirector.SourceSoundCues(result.Action.Passage).Any(c => c.Cue == "heels"),
            "an earned association and audible contact reach the ordinary observation, memory and sound paths");
        var changed = Act(heard,Remove);
        Check.That(Find(changed,Answer) == null && Find(changed,Reach) == null &&
            SceneObservation.TryObserve(book,package.Guide,heard,"inspect zels")?.Action.Passage == Appearance &&
            SceneObservation.TryObserve(book,package.Guide,changed,"inspect zels") == null &&
            SceneObservation.TryObserve(book,package.Guide,changed,"look around")?.Action.Passage == Canvas &&
            Find(changed,Climb) != null &&
            SceneObservation.TryObserve(book,package.Guide,changed,"listen") == null &&
            !PassageSafety.Allows(book,scene,changed,Noise) &&
            !PassageSafety.Allows(book,scene,changed,Appearance) &&
            Embodiment.Visible(book,scene,changed).Contains("Canvas shoes") &&
            Find(heard,Answer) != null && Continue(changed).SceneId != scene.Id,
            "an outfit change survives reload, silences the cue, leaves the earlier branch intact and keeps an exit");
        CheckInventory();
        await WearEncounterChecks.RunAsync();
        Console.WriteLine("Passed wearable compilation, custody, sensory association, materials, dimensions, observer and branch checks.");
    }

    private static void CheckInventory()
    {
        const string words="The work gloves are plain.";
        const string worker="worker";
        const string porter="porter";
        static BookEdition Edition(string secondMaterial="latex",int version=BookEdition.EncounterFormat,bool blind=false)
        {
            PhysicalProfile Body(string material,bool other=false) => new("craft","Upright",2,5,
                other ? [] : [new("cast") { FreeGrips=2,Wear=new("pair") },new("remove") { EndClothing="Bare hands" }])
            {
                Clothing="Work clothes",
                Wardrobe=[new("pair","gloves",words) { Material=material,ItemId="kit",WearerId=worker,Outfit=other ? null : "Work clothes",
                    Association=other ? new("sight","I thought of yesterday's shift.") { Evidence=words } : null }]
            };
            return new()
            {
                Id="foundry",Edition="1.0",FormatVersion=version,Title="Foundry",Author="Writer",Cover="cover.png",
                Description="The last cast.",StartScene="stove",IncidentalPolicy=new(),
                NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
                Scenes=[
                    new() { Id="stove",Title="Casting",Chapter=1,Location="Foundry",Passage=words,
                        ViewpointId=worker,ViewpointName="Arden",People=[new() { Id=porter,Name="Wren" }],
                        Possessions=[new("kit","gloves",worker)],World=new() { Body=Body("latex") },
                        Actions=[
                            new() { Id="cast",Label="Lift the mould",Passage="I raise it." },
                            new() { Id="remove",Label="Remove the gloves",Passage="I hold the gloves in my hand." },
                            new() { Id="give",Label="Give the gloves to Wren",Passage="I hand them over.",
                                Handoff=new("kit",worker,porter) },
                            new() { Id="leave",Label="Wait outside",To="road",Passage="I walk out." }
                        ] },
                    new() { Id="road",Title="Outside",Chapter=2,Location="Road",Passage=words,
                        ViewpointId=porter,ViewpointName="Wren",People=[new() { Id=worker,Name="Arden" }],
                        Possessions=[new("kit","gloves",worker)],World=new()
                            { Body=Body(secondMaterial,true),Senses=blind ? ["hearing"] : null },
                        Media=new() { Images=[new("worker.jpg",new string('a',64),[worker],new() { Wearing=["pair"] })] },
                        Actions=[new() { Id="leave",Label="Head home",To="home",Passage="I leave." }] },
                    new() { Id="home",Title="Home",Chapter=3,Location="Home",Passage="The day ends.",
                        ViewpointId=porter,ViewpointName="Wren",Ending=true }
                ]
            };
        }
        foreach (var material in new[] {"leather","patent leather","PVC","silk","quorin"})
            Check.Throws<BookValidationException>(Edition(material).Validate,"a single article cannot silently change material");
        Check.Throws<BookValidationException>(Edition(version:BookEdition.RelationshipOutlookFormat).Validate,
            "earlier editions cannot silently accept a new physical condition");
        var book = Edition();
        var start = StoryEngine.Start(book);
        var given = EditionPlaytest.Restore(StoryEngine.Apply(book,start,"give"));
        var retained = StoryEngine.Apply(book,start,"leave");
        var moved = StoryEngine.Apply(book,given,"leave");
        var changed = StoryEngine.Apply(book,EditionPlaytest.Restore(StoryEngine.Apply(book,start,"remove")),"leave");
        var road = book.Scenes[1];
        string? Illustration(Reading state) => road.Media!.Image(road,state,null,"default.jpg");
        var blind = Edition(blind:true);
        var unseen = StoryEngine.Apply(blind,StoryEngine.Start(blind),"leave");
        Check.That(StoryEngine.Available(book,start).Any(a => a.Id == "cast") &&
            StoryEngine.Available(book,given).All(a => a.Id != "cast") &&
            !Embodiment.Visible(book,book.Scenes[0],start).Any(s => s.Contains("shift")) &&
            Embodiment.Visible(book,book.Scenes[1],retained).Any(s => s.Contains("shift")) &&
            !Embodiment.Visible(book,book.Scenes[1],moved).Any(s => s.Contains("shift")) &&
            !Embodiment.Visible(book,road,changed).Any(s => s.Contains("shift")) &&
            Illustration(retained)=="worker.jpg" && Illustration(changed)==null && Illustration(moved)==null &&
            !Embodiment.Visible(blind,blind.Scenes[1],unseen).Any(s => s.Contains("shift")),
            "worn articles leave grips free, and a handoff survives viewpoint change without implying continued wear");
    }
}
