using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;

namespace Numa.Checks;

internal static partial class WearEncounterChecks
{
    private static void Associations(ImportedBook source,StudioDraft draft)
    {
        const string mixed="The warning and the invitation both came back to Vera.";
        const string gone="The quiet after taking them off felt strange.";
        const string ready="She expected to have to make the crossing again.";
        const string resumed="The familiar weight steadied her, though she still dreaded the crossing.";
        static SceneChoice Local(string title,string outcome) => new(title,outcome,"",null,null,"","") { Local=true };
        static AdaptedScene Tracked(AdaptedScene scene)
        {
            var body=scene.World!.Body!;
            var profile=body.Rule with { Clothing="Velins",Endurance=12,
                Wardrobe=[body.Rule.Wardrobe!.Single() with { Outfit="Velins" }] };
            return scene with { World=scene.World with { Body=body with { Rule=profile } } };
        }
        var first=Tracked(draft.Scenes[0]);
        var second=Tracked(draft.Scenes[1]);
        var original=second.World!.Body!;
        second=second with
        {
            Choices=[..second.Choices, Local("Rest in slippers","Vera changed into slippers."),
                Local("Put the pair back on","Vera fastened both shoes."),Local("Read the weather board","A second crossing was due."),
                Local("Consider both signals","Vera weighed both memories."),Local("Listen to the silence","She stood still."),
                Local("Plan the return","She sketched out a route."),Local("Test the fit","She checked the knot.")],
            World=second.World with
            {
                Body=original with { Rule=original.Rule with { Demands=[..original.Rule.Demands,
                    new("Rest in slippers") { Clothing="Velins",EndClothing="Slippers" },
                    new("Put the pair back on") { Clothing="Slippers",EndClothing="Velins" }] } },
                Reality=new(new() { Impressions=[new("weather","vera","clue","The board calls for another crossing.")
                    { ActionId="Read the weather board",Sense="sight" }] },"inferred",second.Evidence[0])
            }
        };
        void Link(string state,string text,string label,string feelings)
        {
            var fields=new Dictionary<string,StringValues>
            {
                ["articleEdit"]="yes",["articleMode"]="revise",["articleKey"]=Key,["articleRule"]="association",
                ["articleAction"]=label,["articleEvidence"]=Crossing,["articleSense"]="sight",["articleEncounter"]="second",
                ["articleAssociation"]=state+"-decision",["articleState"]=state,["articleFeelings"]=feelings,
                ["articleRecollection"]=text,["articleEarlier"]="first"
            };
            if (state=="expected")
            {
                fields["articleTrigger"]="weather";
                fields["articleTriggerState"]="observed";
                fields["articleWindow"]="15";
            }
            second=second with { World=WardrobeEdit.Apply(second,new FormCollection(fields)) };
        }
        Link("present",mixed,"Consider both signals","attraction,fear");
        Link("missing",gone,"Listen to the silence","relief,uncertainty");
        Link("expected",ready,"Plan the return","anticipation");
        Link("returned",resumed,"Test the fit","familiarity,apprehension");
        second=second with {World=WardrobeEdit.Apply(second,new FormCollection(new()
        {
            ["articleEdit"]="yes",["articleMode"]="revise",["articleKey"]=Key,["articleRule"]="movement",
            ["articleAction"]=Walk,["articleEvidence"]=Crossing,["articleGait"]="She took short steps.",
            ["articleSurface"]="granite",["articleEffort"]="3",["articlePracticeAfter"]="2",
            ["articlePracticeWithin"]="5",["articlePracticeCost"]="1",["articlePracticeQuote"]=Crossing
        }))};
        var updated=draft with { Scenes=[first,second] };
        var problems=EditionCompiler.Check(updated,source,["vera"]);
        Check.That(problems.Count==0,string.Join(" ",problems));
        var package=EditionCompiler.Rehearse(updated,source,["vera"]);
        var book=package.Book;
        var start=package.StartReading(book.Scenarios.Single().Id);
        bool Can(Reading run,string name) => StoryEngine.ResolveCustom(book,run,name)!=null;
        Reading Act(Reading run,string name) => EditionPlaytest.Restore(StoryEngine.Apply(book,run,
            StoryEngine.Available(book,run).Single(a=>a.Label==name).Id));
        var old=Act(Act(start,Change),Depart);
        var recalled=Act(Act(Act(start,Invite),Change),Depart);
        var scene=book.FindScene(recalled.SceneId)!;
        bool Seen(Reading run,string words) => Embodiment.Visible(book,scene,run).Contains(words);
        Check.That(book.FormatVersion==BookEdition.MotiveFormat && !Can(old,"Consider both signals") &&
            !PassageSafety.Allows(book,scene,old,mixed) && Can(recalled,"Consider both signals") && Seen(recalled,mixed) &&
            !Embodiment.Visible(book,scene,recalled).Any(x=>x.Contains("attraction")) &&
            !Can(recalled,"Listen to the silence"),"ambivalence needs both observed choices and labels stay private");
        var removed=Act(recalled,"Rest in slippers");
        var expected=Act(removed,"Read the weather board");
        var returned=Act(expected,"Put the pair back on");
        Check.That(Seen(removed,gone) && !Seen(removed,Noise) && !Can(removed,Walk) && !Can(removed,"Plan the return") &&
            Can(removed,"Listen to the silence") && Can(expected,"Plan the return") && Seen(expected,ready) &&
            !Seen(expected,gone) && !Seen(expected,Noise) && !Can(expected,"Test the fit") &&
            Seen(returned,resumed) && Seen(returned,Noise) && Can(returned,"Test the fit") &&
            !Can(returned,"Listen to the silence") && !Seen(returned,mixed) &&
            !Can(PhysicalItems.Wait(book,expected,"wait 16 minutes")!.Value.State,"Plan the return") &&
            Act(expected,"Plan the return").Turns[^1].Wear is { EarlierRevision:2,PrecedingRevision:1 },
            "absence, a fresh cue, expiry and restored clothing have different effects after reload");
        var twice=Act(Act(recalled,Walk),Walk);
        var lapse=PhysicalItems.Wait(book,twice,"wait 6 minutes")!.Value.State;
        var change=Act(Act(twice,"Rest in slippers"),"Put the pair back on");
        Check.That(twice.BodyHistory[^1].Fatigue==6 && Act(twice,Walk).BodyHistory[^1].Fatigue==7 &&
            Act(lapse,Walk).BodyHistory[^1].Fatigue==9 && Act(change,Walk).BodyHistory[^1].Fatigue==9,
            "short-term adaptation requires the same article, surface and gait within the cited interval");
        Console.WriteLine("Passed changing associations, anticipation, removal, return, timed adaptation and intervening choices.");
    }
}
