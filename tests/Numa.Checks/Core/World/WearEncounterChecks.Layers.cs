using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;

namespace Numa.Checks;

internal static partial class WearEncounterChecks
{
    private static async Task LayersAsync(ImportedBook source,StudioDraft draft)
    {
        const string wrap="The new ankle wraps were braided quorin.";
        const string image="The notice showed a sketch of the velins.";
        const string touch="Her fingers found the knot.";
        const string smell="The fibres retained a trace of resin.";
        const string dry="She caught the sharp scent of pitch.";
        const string doubt="The braid might have been another invitation.";
        const string revised="The knot and the smell brought back the warning before the invitation.";
        const string site="Vera remembered how dangerous this landing had been.";
        const string drawing="The drawing reminded her of the old signal.";
        const string other="She remembered when she had worn the other pair.";
        const string pictureAction="Compare the sketch";
        const string placeAction="Check the landing";
        const string tactileAction="Feel for the knot";
        const string later="Asa returned with Vera. "+wrap+" "+image+" "+touch+" "+smell;
        source=source with { Chapters=[source.Chapters[0],new(2,"The path",[new("p2",2,2,later)])] };
        var here=new StudioEvidence("p2",later);
        static SceneChoice Local(string title,string outcome) => new(title,outcome,"",null,null,"","") { Local=true };
        var opening=draft.Scenes[0];
        var next=new AdaptedScene(2,2,"vera","Day 2","Landing",later,["asa"],[],[here],[],
            [Local(Answer,"Vera asked if she had understood."),Local(Warn,"Vera inspected the line."),
             Local(placeAction,"She looked for the gap."),Local(pictureAction,"She read the date below the sketch."),
             Local(tactileAction,"The end was still knotted."),opening.Choices.Last()])
            { Participants=[new("asa",true,null,[here]) { HearsSpeech=true,CanConverse=true }] };
        static AdaptedScene Save(AdaptedScene current,string key,params (string Name,string Value)[] changes)
        {
            var form=new Dictionary<string,StringValues>
            {
                ["articleEdit"]="yes",["articleMode"]="revise",["articleKey"]=key,["profileKey"]="walker",
                ["profileEvidence"]="0",["profileGrips"]="2",["profileEndurance"]="5",["profilePosture"]="Standing"
            };
            foreach (var (name,value) in changes) form["article"+name]=value;
            return current with { World=WardrobeEdit.Apply(current,new FormCollection(form)) };
        }
        opening=Save(opening,Key,("Category","landing gear"));
        next=Save(next,"cord",("Mode","add"),("Name","ankle wraps"),("Quote",wrap),("Material","braided quorin"),
            ("Category","landing gear"),("Rule","sensation"),("Sense","touch"),("Evidence",touch),("Action",tactileAction));
        next=Save(next,"cord",("Rule","sensation"),("Sense","smell"),("Evidence",smell),("BlockedBy","rain"),("Recollection",dry));
        next=Save(next,"cord",("Rule","reminder"),("Scope","material"),("Encounter","first"),("Evidence",wrap),
            ("Recollection",doubt));
        next=Save(next,"cord",("Rule","association"),("Encounter","first"),("Evidence",wrap),("Recollection",revised),
            ("Association","correction"),("State","present"),("Feelings","apprehension,attraction"),("Earlier","second"),
            ("Senses","touch, smell"),("Action",Warn));
        next=Save(next,"cord",("Rule","reminder"),("Encounter","first"),("Evidence",wrap),("Recollection",doubt),
            ("Unresolved","yes"),("Action",Answer));
        next=Save(next,"cord",("Rule","reminder"),("Scope","setting"),("Encounter","second"),("Evidence",wrap),
            ("Recollection",site),("Action",placeAction));
        next=Save(next,Key,("Mode","add"),("Name","velins"),("Quote",image),("Material","braided quorin"),
            ("Category","landing gear"),("Pictured","yes"),("Rule","reminder"),("Encounter","first"),("Evidence",image),
            ("Recollection",drawing));
        next=Save(next,Key,("Rule","association"),("State","image"),("Association","picture"),("Feelings","curiosity"),
            ("Encounter","first"),("Evidence",image),("Recollection",other),("Action",pictureAction));
        StudioDraft With(AdaptedScene scene) => draft with { Scenes=[opening,scene] };
        var problems=EditionCompiler.Check(With(next),source,["vera"]);
        Check.That(problems.Count==0,string.Join(" ",problems));
        var package=EditionCompiler.Rehearse(With(next),source,["vera"]);
        var book=package.Book;
        var start=package.StartReading(book.Scenarios.Single().Id);
        bool Can(Reading run,string name) => StoryEngine.ResolveCustom(book,run,name)!=null;
        Reading Act(Reading run,string name) => EditionPlaytest.Restore(StoryEngine.Apply(book,run,
            StoryEngine.Available(book,run).Single(a=>a.Label==name).Id));
        var skipped=Act(start,Depart);
        var known=Act(Act(start,Invite),Depart);
        var changed=Act(Act(Act(start,Change),Invite),Depart);
        var reversed=Act(Act(Act(start,Invite),Change),Depart);
        var scene=book.FindScene(changed.SceneId)!;
        bool Visible(Reading reading,string text) => Embodiment.Visible(book,scene,reading).Contains(text);
        Check.That(book.FormatVersion==BookEdition.TreatmentFormat && Can(skipped,tactileAction) &&
            !Can(skipped,Answer) && !Can(skipped,placeAction) && !Can(skipped,pictureAction) &&
            Can(known,Answer) && Visible(known,doubt) && !Visible(known,revised) && !Can(known,Warn) &&
            Can(changed,Warn) && !Can(changed,Answer) && Visible(changed,site) && Visible(changed,revised) &&
            !PassageSafety.Allows(book,scene,changed,doubt) && !PassageSafety.Allows(book,scene,known,revised) &&
            Can(reversed,Answer) && Can(reversed,placeAction) && !Can(reversed,Warn) &&
            StoryEngine.Suggest(book,changed).Any(a=>a.Label==Warn) &&
            Act(changed,Warn).Turns[^1].Wear is { EarlierRevision:2,PrecedingRevision:1 },
            "independent place and material memories require the correct observer, order and corroboration");
        var rain=StoryEnvironment.Change(book,changed,new("Rain","The path is wet.","Rain begins.","rain",null,
            changed.Revision+1) { Kind="rain" }).State;
        Check.That(Can(rain,Answer) && !Can(rain,Warn) && Can(rain,tactileAction) && Visible(rain,touch) &&
            !Visible(rain,dry) && !PassageSafety.Allows(book,scene,rain,dry) &&
            SceneObservation.TryObserve(book,package.Guide,changed,"use smell")?.Action.Passage==dry &&
            SceneObservation.TryObserve(book,package.Guide,rain,"smell")==null &&
            Can(StoryEnvironment.Change(book,rain,null).State,Warn),
            "a blocked sensation removes support for the revised interpretation and its choice");
        Check.That(Can(changed,pictureAction) && Visible(changed,other) && !Wardrobe.Visible(scene,changed,Key) &&
            SceneObservation.TryObserve(book,package.Guide,changed,"inspect velins")?.Action.Passage.Contains(other)==true &&
            !Visible(changed,Noise) && !Visible(changed,drawing),
            "an image supports visual recall without supplying a worn article or its sound");
        Check.Throws<InvalidDataException>(()=>Save(next,Key,("Sound",Noise)),"a picture cannot make a sound");
        Check.Throws<InvalidDataException>(()=>Save(next,Key,("Rule","movement"),("Evidence",image),("Effort","1"),
            ("Action",pictureAction)),"a picture cannot modify the cost of walking");
        Check.Throws<BookValidationException>(()=>EditionCompiler.Rehearse(With(Save(next,"cord",("Material","resin"))),
            source,["vera"]),"distinct materials do not transfer the memory");
        Check.Throws<BookValidationException>(()=>EditionCompiler.Rehearse(With(next with { Location="Elsewhere" }),
            source,["vera"]),"a setting association cannot borrow a different location");
        static AdaptedScene Tracked(AdaptedScene current)
        {
            var profile=current.World!.Body!;
            var body=profile.Rule with
            {
                Clothing="ordinary",
                Wardrobe=profile.Rule.Wardrobe!.Select(item=>item.Key=="cord" ? item with { Outfit="wraps" } : item).ToArray()
            };
            if (current.Chapter==2)
            {
                current=current with { Choices=[..current.Choices,Local("Sit by the rail","She sat."),
                    Local("Tie the wraps","She tied the cords."),Local("Untie the wraps","She set them aside.")] };
                body=body with { Demands=[..body.Demands,new("Sit by the rail") { EndPosture="Seated" },
                    new("Tie the wraps") { EndClothing="wraps" },new("Untie the wraps") { EndClothing="ordinary" }] };
            }
            return current with { World=current.World with { Body=profile with { Rule=body } } };
        }
        var noWraps=Save(Tracked(next),"cord",("Rule","association"),("State","missing"),("Association","absent"),
            ("Encounter","first"),("Evidence",wrap),("Feelings","relief"),("Recollection","She missed the old knot."),
            ("Action",Answer));
        var track=EditionCompiler.Rehearse(draft with { Scenes=[Tracked(opening),noWraps] },source,["vera"]);
        var run=track.StartReading(track.Book.Scenarios.Single().Id);
        foreach (var step in new[]{Invite,Depart,"Sit by the rail","Tie the wraps","Untie the wraps"})
        {
            run=EditionPlaytest.Restore(StoryEngine.Apply(track.Book,run,StoryEngine.ResolveCustom(track.Book,run,step)!));
            Check.That((StoryEngine.ResolveCustom(track.Book,run,Answer)!=null)==(step=="Untie the wraps"),
                "a material memory and a posture change do not establish removal of a never-worn article");
        }
        foreach (var scope in new[]{"class","wearer"})
        {
            var linked=Save(next,"cord",("Rule","reminder"),("Scope",scope),("Encounter","first"),
                ("Evidence",wrap),("Recollection",doubt),("Material","resin"));
            var variant=EditionCompiler.Rehearse(With(linked),source,["vera"]);
            var at=variant.StartReading(variant.Book.Scenarios.Single().Id);
            foreach (var step in new[]{Invite,Depart})
                at=StoryEngine.Apply(variant.Book,at,StoryEngine.ResolveCustom(variant.Book,at,step)!);
            Check.That(StoryEngine.ResolveCustom(variant.Book,at,Answer)!=null,"an independently linked "+scope+" can carry a memory");
            if (scope=="class")
                Check.Throws<BookValidationException>(()=>EditionCompiler.Rehearse(With(Save(linked,"cord",("Category","unrelated"))),
                    source,["vera"]),"a similar name does not establish a shared class");
        }
        await JournalAsync(book);
        Console.WriteLine("Passed layered article, material, class, wearer, setting and image recall with sensory revision.");
    }
}
