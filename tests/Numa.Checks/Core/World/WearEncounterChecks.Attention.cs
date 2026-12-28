using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class WearEncounterChecks
{
    private const string Concentrate="Follow the braid with a finger";
    private const string Avert="Turn away from the braid";
    private const string Reopen="Let the sleeve fall";
    private const string Decide="Ask which signal it was";
    private const string Compare="Compare the knots";
    private const string Omit="Keep the sleeve covered";
    private const string Listen="Concentrate on the buckle";
    private const string Study="Read the slate";
    private const string CheckRail="Check the rail";
    private const string Tighten="Adjust the seam";
    private const string Braid="The quorin braid ran along her sleeve.";
    private const string Buckle="A buckle hung from her quorin belt.";
    private const string Tick="The buckle tapped against its clasp.";
    private const string Expected="She wondered if Asa would come when she called.";
    private const string Uneasy="She dreaded finding the old signal there again.";
    private const string Absorbed="Each turn of the braid held her for a moment longer.";
    private const string Caution="The sound took her back to the warning on the landing.";
    private const string FocusWords="She followed a strand to its end.";
    private const string Prompt="The slate was still on the rail.";
    private const string Room="Asa was waiting. "+Braid+" "+Buckle+" "+Prompt;
    private const string Competing="signals-at-quay";

    private static AdaptedScene FocusScene(int chapter,SceneChoice leave)
    {
        var here=new StudioEvidence("p"+chapter,Room);
        static SceneChoice Local(string title,string outcome) => new(title,outcome,"",null,null,"","") { Local=true };
        var scene=new AdaptedScene(chapter,chapter,"vera","Visit "+chapter,"Landing",Room,["asa"],[],[here],[],
            [Local(Answer,"Vera called to Asa."),Local(Warn,"She tested the rope."),
             Local(Concentrate,FocusWords),Local(Avert,"She kept her gaze on the water."),
             Local(Reopen,"She let go of her sleeve."),Local(Decide,"She asked Asa to count again."),
             Local(Compare,"She held the knots together."),Local(Omit,"She folded her arms."),
             Local(Listen,"She waited for a second tap."),Local(Study,"Vera read the notice."),
             Local(CheckRail,"A second knot lay beneath the rail."),Local(Tighten,"She caught the thread."),
             leave])
        {
            Participants=[new("asa",true,null,[here]) { HearsSpeech=true,CanConverse=true }],
            World=new()
            {
                Reality=new(new() { Impressions=[
                    new("slate","vera","clue","The crossing had been postponed.") { ActionId=Study },
                    new("rail","vera","clue","The knot had been tied again.") { ActionId=CheckRail }
                ] },"inferred",here)
            }
        };
        void Set(string key,string origin,string mode,string? action,string evidence,
            params (string Name,string Value)[] extra)
        {
            var form=new Dictionary<string,StringValues>
            {
                ["articleEdit"]="yes",["articleMode"]=mode=="reminder" ? "add" : "revise",
                ["profileKey"]="walker",["profileEvidence"]="0",["profileGrips"]="2",["profileEndurance"]="5",
                ["profilePosture"]="Standing",["articleKey"]=key,["articleRule"]=mode,["articleAction"]=action,
                ["articleEvidence"]=evidence,["articleEncounter"]=origin
            };
            foreach (var (name,value) in extra) form["article"+name]=value;
            scene=scene with { World=WardrobeEdit.Apply(scene,new FormCollection(form)) };
        }
        Set("trim","first","reminder",Answer,Braid,("Name","braid"),("Quote",Braid),("Material","braided quorin"),
            ("Scope","material"),("Recollection",Expected),("Group",Competing));
        Set("belt","second","reminder",Warn,Buckle,("Name","buckle"),("Quote",Buckle),("Material","braided quorin"),
            ("Scope","material"),("Sense","hearing"),("Sound",Tick),("Recollection",Caution),("Group",Competing));
        Set("trim","first","association",null,Prompt,("Association","aversion"),("State","present"),
            ("Feelings","fear,embarrassment"),("Pull","reluctant"),("Recollection",Uneasy),
            ("Trigger","slate"),("TriggerState","observed"));
        Set("trim","first","association",Tighten,Prompt,("Association","captured"),("State","present"),
            ("Feelings","fascination,apprehension"),("Earlier","second"),("Pull","drawn"),("Recollection",Absorbed),
            ("Trigger","rail"),("TriggerState","observed"));
        foreach (var (action,kind) in new[]{ (Concentrate,"focus"),(Avert,"avoid"),(Reopen,"release"),
            (Decide,"uncertain"),(Compare,"focused"),(Omit,"avoided"),(Listen,"focus") })
        {
            var words=scene.Choices.Single(c=>c.Label==action).Outcome;
            Set(action==Listen ? "belt" : "trim",action==Listen ? "second" : "first","attention",action,words,
                ("Attention",kind),("AttentionMinutes",kind is "focus" or "avoid" ? "4" : ""));
        }
        var body=scene.World!.Body!;
        return scene with { World=scene.World with { Body=body with { Rule=body.Rule with
        {
            Wardrobe=body.Rule.Wardrobe!.Select(item=>item.Key=="belt" ?
                item with { Sound=new("hearing",Tick) { BlockedBy=["rain"],Evidence=Buckle } } : item).ToArray()
        } } } };
    }

    private static async Task AttentionAsync(ImportedBook source,StudioDraft draft)
    {
        source=source with { PageCount=3,Chapters=[source.Chapters[0],
            new(2,"The path",[new("p2",2,2,Room)]),new(3,"Return",[new("p3",3,3,Room)])] };
        var opening=draft.Scenes[0];
        var local=FocusScene(2,opening.Choices.Last());
        var next=FocusScene(3,opening.Choices.Last());
        var compiled=draft with { Scenes=[opening,local,next] };
        var problems=EditionCompiler.Check(compiled,source,["vera"]);
        Check.That(problems.Count==0,string.Join(" ",problems));
        var package=EditionCompiler.Rehearse(compiled,source,["vera"]);
        var book=package.Book;
        var start=package.StartReading(book.Scenarios.Single().Id);
        bool Can(Reading run,string name) => StoryEngine.ResolveCustom(book,run,name)!=null;
        Reading Act(Reading run,string name) => EditionPlaytest.Restore(StoryEngine.Apply(book,run,
            StoryEngine.Available(book,run).Single(a=>a.Label==name).Id));
        bool Seen(Reading run,string words) => Embodiment.Visible(book,book.FindScene(run.SceneId)!,run).Contains(words);
        var skipped=Act(start,Depart);
        var single=Act(Act(start,Invite),Depart);
        var both=Act(Act(Act(start,Invite),Change),Depart);
        var reversed=Act(Act(Act(start,Change),Invite),Depart);
        Check.That(book.FormatVersion==BookEdition.AttentionFormat && !Can(skipped,Concentrate) &&
            !Can(skipped,Avert) && !Can(skipped,Decide) && Seen(skipped,Tick) && Seen(skipped,Braid) &&
            Can(single,Answer) && !Can(single,Compare) && !Can(single,Decide) && Seen(single,Expected) &&
            Can(both,Decide) && Can(reversed,Decide) && !Can(both,Answer) && !Can(both,Warn) &&
            !Seen(both,Caution) && !Seen(both,Expected) && !PassageSafety.Allows(book,book.FindScene(both.SceneId)!,both,Caution),
            "only earned and perceptible associations compete, with no arbitrary ordering of equally strong reminders");
        var chosen=Act(both,Concentrate);
        var averted=Act(both,Avert);
        var restored=Act(Act(chosen,Depart),Compare);
        Check.That(StoryEngine.Suggest(book,both) is { Count:<=4 } menu && menu.Any(c=>c.Label==Depart) &&
            menu.Any(c=>c.Label is Concentrate or Avert or Decide or Listen) &&
            menu.All(c=>c.Label is not (Compare or Answer or Warn or Omit)) &&
            SceneObservation.TryObserve(book,package.Guide,chosen,"look around")?.Action.Passage.StartsWith(Expected)==true,
            "a short offline menu and a bounded survey reflect only the active personal associations");
        Check.That(Seen(chosen,Expected) && !Seen(chosen,Caution) && !Can(chosen,Concentrate) &&
            Can(chosen,Answer) && Can(chosen,Compare) && !Can(chosen,Omit) && !Can(chosen,Decide) &&
            !Seen(averted,Expected) && Seen(averted,Caution) && Seen(averted,Braid) &&
            Can(averted,Omit) && Can(averted,Warn) && !Can(averted,Answer) &&
            Can(Act(chosen,Reopen),Decide) && restored.Turns[^1].Wear is { EarlierRevision:1,AttentionRevision:4 } &&
            Act(averted,Warn).Turns[^1].Wear is { EarlierRevision:2,AttentionRevision:4 } &&
            Act(averted,Omit).Turns[^1].Wear is { EarlierRevision:1,AttentionRevision:4 },
            "automatic notice differs from focusing or looking away, including a saved decision in another chapter");
        var altered=chosen with { Turns=[..chosen.Turns.Take(3),chosen.Turns[3] with { Passage="She stepped away." }] };
        var forged=chosen with { Turns=[..chosen.Turns.Take(3),chosen.Turns[3] with { Label="Something else" }] };
        Check.That(!Can(altered,Compare) && !Can(forged,Compare) &&
            !Can(PhysicalItems.Wait(book,chosen,"wait 4 minutes")!.Value.State,Compare) &&
            Can(PhysicalItems.Wait(book,chosen,"wait 3 minutes")!.Value.State,Compare),
            "focus requires the actual recorded outcome and expires at the authored time");
        var hearing=Act(chosen,Listen);
        var rain=StoryEnvironment.Change(book,hearing,new("Rain","The landing is wet.","Rain begins.","rain",null,
            hearing.Revision+1) { Kind="rain" }).State;
        Check.That(Can(hearing,Warn) && !Can(hearing,Compare) && !Can(hearing,Answer) &&
            SceneObservation.TryObserve(book,package.Guide,hearing,"listen")?.Action.Passage.Contains(Caution)==true &&
            !Seen(rain,Tick) && !Seen(rain,Caution) && !Can(rain,Warn) && !Can(rain,Listen) && Can(rain,Answer),
            "a newly selected sound can displace an image, but an inaudible sound cannot monopolise attention");
        var wary=Act(reversed,Study);
        var absorbed=Act(wary,CheckRail);
        Check.That(!Seen(wary,Uneasy) && Seen(wary,Caution) && !Can(wary,Answer) &&
            Seen(Act(wary,Concentrate),Uneasy) && Seen(absorbed,Absorbed) && !Seen(absorbed,Caution) &&
            !Can(absorbed,Compare) && Can(absorbed,Tighten) && !Can(Act(both,CheckRail),Tighten) &&
            !Can(Act(Act(single,Study),CheckRail),Tighten),
            "ambivalence can draw or repel attention as independent experiences change the meaning of the same material");
        using (var stub=new ProviderStub())
        using (var client=new HttpClient(stub))
        {
            var (writer,_)=ProviderStub.Services(client,true);
            var title=new PublishedBook(book,package.Guide,"landing",new Dictionary<string,string>());
            async Task<string> PromptFor(Reading state)
            {
                _=await writer.IsPlausiblePickupAsync(title,state,new("paper",null));
                return stub.LastInput.ToString();
            }
            var undecided=await PromptFor(both);
            var clear=await PromptFor(chosen);
            var other=await PromptFor(averted);
            Check.That(stub.Calls==3 && !undecided.Contains(Expected) && !undecided.Contains(Caution) &&
                clear.Contains(Expected) && !clear.Contains(Caution) && other.Contains(Caution) && !other.Contains(Expected) &&
                !new[]{undecided,clear,other}.Any(value=>value.Contains(Competing) || value.Contains("fascination")),
                "provider requests omit rival interpretations, feeling labels and the private grouping");
        }
        await AttentionReaderAsync(book);
        var editor=await ParticipationChecks.EditPrivateSceneAsync(compiled,source,1,new()
        {
            ["articleEdit"]="yes",["articleMode"]="revise",["articleRule"]="attention",
            ["articleKey"]="trim",["articleAction"]=Concentrate,["articleEvidence"]=FocusWords,
            ["articleEncounter"]="first",["articleAttention"]="focus",["articleAttentionMinutes"]="7"
        });
        Check.That(editor.Form.Contains("Competing details") && editor.Reopened.Contains("For 7 min") &&
            editor.Book.FormatVersion==BookEdition.AttentionFormat,
            "the Studio form saves a timed attention decision with a local rehearsal");
        Console.WriteLine("Passed competing sensory associations, ambiguity, focus, avoidance, weather, elapsed time and saved causes.");
    }

    private static async Task AttentionReaderAsync(BookEdition book)
    {
        var temp=Directory.CreateTempSubdirectory("numa-clothing-attention-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("walker"),writer,menus);
            var start=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            Task<ReadingView> Act(ReadingView v,string label)=>reader.CustomAsync(v.Id,v.Revision,label,v.SubmissionId);
            var both=await Act(await Act(await Act(start,Invite),Change),Depart);
            var chosen=await Act(both,Concentrate);
            var followed=await Act(await reader.GetAsync(chosen.Id),Compare);
            var trace=reader.ReviewDecisions(followed).Trace(5);
            var other=await Act(await reader.ForkAsync(followed.Id,both.Revision),Avert);
            var fork=await Act(other,Omit);
            var shift=reader.ReviewDecisions(await Act(fork,Warn)).Trace(6);
            bool Can(ReadingView view,string choice)=>StoryEngine.ResolveCustom(book,view.Snapshot!.Save.State,choice)!=null;
            Check.That(trace.Steps.Select(s=>s.Turn).SequenceEqual([1,4,5]) &&
                shift.Steps.Select(s=>s.Turn).SequenceEqual([1,2,4,6]) &&
                trace.Steps.Last().Reason.Contains("attention") && !Can(fork,Compare) &&
                !Can(followed,Omit) && Can(fork,Warn) && !Can(followed,Warn) && provider.Calls==0,
                "the offline reader keeps the true attention decision in the journal and restores it separately on forks");
        }
        finally { temp.Delete(true); }
    }
}
