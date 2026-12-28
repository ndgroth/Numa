using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class HistoryReturnChecks
{
    internal static Task RunAsync()
    {
        var book = Harbour();
        var start = StoryEngine.Start(book);
        Reading Walk(Reading state,string command) => StoryEngine.Apply(book,state,command);
        static Reading Reload(Reading state) =>
            JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state,JsonSerializerOptions.Web),
                JsonSerializerOptions.Web)!;
        var ordinary = Walk(Walk(start,"oak"),"beech");
        var claimed = StoryAudit.Check(book,start,Walk(start,"ochre"));
        var choice = Reload(Walk(claimed,"jasper"));
        Check.That(choice.SceneId == "far" && choice.Facts.Contains("ledger") &&
            StoryEngine.ResolveCustom(book,choice,"Call on the pilot") == "jade" &&
            StoryEngine.Suggest(book,choice).Any(a => a.Id == "jade") &&
            StoryEngine.Available(book,choice).Any(a => a.Id == "stay"),
            "The reviewed return and the local ending are both real choices after reload.");
        var home = Reload(Walk(choice,"jade"));
        Check.That(home.SceneId == ordinary.SceneId && home.Minute == 9 && home.Facts.Contains("ledger") &&
            !home.Facts.Contains("paid") && ordinary.Facts.Contains("paid") &&
            StoryEngine.Available(book,home).All(a => a.Id != "collect") &&
            StoryEngine.Available(book,ordinary).Any(a => a.Id == "collect") &&
            Walk(home,"leave").SceneId == "end" && Walk(choice,"stay").SceneId == "aside",
            "Both histories reach the same later source scene without inheriting an unmade payment.");
        Check.That(Walk(Reload(Walk(Walk(start,"ochre"),"jasper")),"jade").SceneId == "wharf" &&
            Walk(Walk(Reload(claimed),"jasper"),"jade").SceneId == "wharf",
            "Core-only replay and a resumed prefix preserve the intervention independently of reader audit data.");
        var exit = book.FindScene("far")!.Actions.Single(a => a.HistoryReturn != null);
        var commit = choice.Turns[0];
        var passage = choice.Turns[1];
        void Denied(Reading attempt)
        {
            Check.That(StoryEngine.ResolveCustom(book,attempt,"Call on the pilot") == null &&
                StoryEngine.Available(book,attempt).All(a => a.Id!="jade") &&
                StoryEngine.Suggest(book,attempt).All(a => a.Id!="jade"),
                "A fabricated or stale history cannot advertise a return.");
            Check.Throws<InvalidOperationException>(() => Walk(attempt,"jade"),"Unavailable action was submitted.");
            Check.Throws<InvalidOperationException>(() => StoryEngine.ApplyResolved(book,attempt,exit),
                "A direct call cannot bypass the history receipt.");
        }
        Denied(choice with { Facts=[] });
        Denied(start with { SceneId="far",Facts=["ledger"] });
        Denied(choice with { Turns=[commit with { ActionId="oak" },passage] });
        Denied(choice with { Turns=[commit with { Passage="A different result." },passage] });
        Denied(choice with { Turns=[commit with { Audit=commit.Audit! with { Changes=[] } },passage] });
        Denied(choice with { Turns=[commit with { Minute=1 },passage] });
        Denied(choice with { Turns=[commit,passage with { FromSceneId="wharf" }] });
        Denied(choice with { Turns=[commit,passage with { ActionId="unlisted" }] });
        Denied(choice with { Turns=[commit,passage with { Label="A different act" }] });
        Denied(choice with { Turns=[commit,passage with { Passage="An offer from an absent person." }] });
        Denied(choice with { Minute=4,Turns=[commit,passage with { Minute=4 }] });
        Check.Throws<InvalidOperationException>(()=>Walk(choice with { Revision=1 },"jade"),
            "a stale revision is rejected before resolving the return");
        Check.Throws<InvalidOperationException>(() => StoryEngine.ApplyResolved(book,choice,new StoryAction
            { Id="jade",Label=exit.Label,To="wharf",Passage=exit.Passage }),
            "A caller cannot remove the rejoin guard and supply a new transition.");

        var timed = Harbour("timed");
        var branch = StoryEngine.Apply(timed,StoryEngine.Start(timed),"ochre");
        var waiting = StoryEngine.Apply(timed,branch,"jasper");
        Check.That(waiting.Events.Any(e => e.Outcome == EventOutcome.Pending) &&
            StoryEngine.Available(timed,waiting).All(a => a.Id!="jade") &&
            StoryEngine.Available(timed,Reload(StoryEngine.Apply(timed,waiting,"watch"))).Any(a => a.Id=="jade"),
            "An unfinished local event must settle before the branch can rejoin.");
        foreach (var mode in new[] { "old","scope","wrong-commit","missing-guard","other-actor","injected","initial",
            "cleared","duplicate","same-chapter","different-site","different-place","no-ending","link-only",
            "source","rule","unmarked","wrong-entry","internal-exit","orphan" })
            Check.Throws<BookValidationException>(() => Harbour(mode).Validate(),$"Unsafe return {mode} must be rejected.");
        var legacy = Harbour("legacy");
        Check.That(StoryEngine.Apply(legacy,StoryEngine.Start(legacy),"ochre").SceneId=="detour",
            "Earlier formats continue to support their closed alternative histories.");
        Console.WriteLine("Passed guarded source rejoin, optional separate ending, time, provenance, skip, reload and legacy checks.");
        return Task.CompletedTask;
    }

    private static BookEdition Harbour(string mode="normal")
    {
        HistoryReturn marker = new(new("origin",mode=="wrong-commit" ? "oak" : "ochre"),"ledger");
        Scene At(string id,int chapter,List<StoryAction> actions,bool scoped=false,bool ending=false) => new()
        {
            Id=id,Chapter=chapter,Title="The harbour",ViewpointName="Pia",
            ViewpointId=id=="wharf" && mode=="other-actor" ? "milo" : "protagonist",
            Location=id=="wharf" && mode=="different-site" ? "Hill" : "Harbour",
            PlaceId=id=="wharf" && mode=="different-place" ? "jetty" : null,
            HistoryScope=scoped ? "fork" : null,Ending=ending,Passage="The harbour is still.",
            SourceEntryOffset=id=="wharf" && mode=="source" ? 1 : null,Actions=actions
        };
        var entry = At("origin",1,[
            new() { Id="oak",Label="Pay the dues",Passage="I paid the porter.",Add=["paid"],To="town",
                HistoryReturn=mode=="scope" ? marker : null },
            new() { Id="ochre",Label="Keep the coin",Passage="I declined.",Minutes=2,To="detour",Add=["ledger"],
                Forbids=mode=="wrong-entry" ? [] : ["ledger"] }
        ]);
        var north = At("town",2,[new() { Id="beech",Label="Take the ferry",Passage="The boat left.",
            To=mode=="orphan" ? "end" : "wharf",Add=mode=="duplicate" ? ["ledger"] : [] }]);
        var next = At("detour",2,[new() { Id="jasper",Label="Walk around the bay",Passage="I circled the bay.",
            To="far",Minutes=3,Remove=mode=="cleared" ? ["ledger"] : [] }],true);
        var exit = At("far",3,[],true);
        if (mode!="no-ending")
            exit.Actions.Add(new() { Id="stay",Label="Settle here",Passage="I chose to settle.",To="aside" });
        if (mode!="legacy")
            exit.Actions.Add(new() { Id="jade",Label="Call on the pilot",Passage="We met by the quay.",Minutes=4,
                To=mode=="internal-exit" ? "aside" : "wharf",Requires=mode=="missing-guard" ? [] : ["ledger"],
                HistoryReturn=mode=="unmarked" ? null : marker,Add=mode=="injected" ? ["paid"] : [] });
        if (mode=="timed")
        {
            next.People.Add(new() { Id="porter",Name="Ren" });
            exit.Actions.Add(new() { Id="watch",Label="Watch the tide",Passage="A boat went by.",Minutes=2 });
        }
        return new()
        {
            Id="harbour",Edition="1.0",Title="Along the bay",Author="Writer",Cover="cover.png",Description="A narrow bay.",
            FormatVersion=mode is "legacy" or "old" ? BookEdition.PsychologyFormat : BookEdition.FutureFormat,
            StartScene="origin",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Past",Perspective="First person",Tone="Quiet" },
            Facts=[
                new() { Id="ledger",Kind="event",Label="Intervention",KnownTo=["protagonist"] },
                new() { Id="paid",Kind="event",Label="I paid." }
            ],
            Scenes=mode=="link-only" ? [At("origin",1,[new() { Id="lone",Label="Go",Passage="I went.",
                To="end",HistoryReturn=marker,Requires=["ledger"] }]),At("end",4,[],ending:true)] :
                [entry,north,next,exit,At("aside",3,[],true,true),
                At("wharf",mode=="same-chapter" ? 3 : 4,[
                    new() { Id="collect",Label="Collect the receipt",Passage="I collected a receipt.",Requires=["paid"],To="end" },
                    new() { Id="leave",Label="Leave the bay",Passage="I left.",To="end" }
                ]),At("end",5,[],ending:true)],
            Scenarios=mode=="initial" ? [new() { Id="s",Title="Entrance",Scene="origin",InitialFacts=["ledger"] }] : [],
            Rules=mode=="rule" ? [new() { Scenes=["far"],Action=new() { Id="transfer",Label="Sail over",Passage="I sailed.",
                To="wharf",HistoryReturn=marker,Requires=["ledger"] } }] : [],
            EventRules=mode=="timed" ? [new("ring",new("origin","ochre"),"porter","detour","Call the porter.")
                { Delay=4,Discoveries=[new("detour","The bell rang.")] }] : []
        };
    }
}
