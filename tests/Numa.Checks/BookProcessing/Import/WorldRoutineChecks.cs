using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class WorldRoutineChecks
{
    private const string Balance = "The market board showed 7 veks.";
    private const string Duty = "Daro used the punch to debit 2 veks every 5 minutes for 3 rounds except in fog.";
    private const string Counter = Balance + " " + Duty + " Ira received each balance on the pager.";
    private const string Pay = "Ira paid 2 veks.";

    internal static async Task RunAsync()
    {
        await ImportAsync();
        Offsite();
        Journeys();
        Console.WriteLine("Passed cited market routines, remote reports, missed shifts, weather, custody and connecting public walks.");
    }

    private static async Task ImportAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-service-");
        try
        {
            var citation = new StudioEvidence("morning",Counter);
            var source = new ImportedBook("quay.md","quay",1,[new(1,"Quay",[new("morning",1,1,Counter)])],[]);
            var episode = new AdaptedScene(1,1,"ira","At the stall","Market",Counter,["daro"],[],[citation],[],
            [
                new SceneChoice("Pay the levy",Pay,"",null,null,"",""){Local=true},
                new SceneChoice("Leave","Ira left.","",null,null,"","")
            ]);
            var draft = new StudioDraft(new("A trading town","Town",["Only local currency."],[],[citation]),
                [new("ira","Ira",[],"A courier.","","",[citation]),new("daro","Daro",[],"An agent.","","",[citation])],
                [episode]) { Literary=new(1,source.Sha256,1,1,Counter.Length,
                    [new(1,citation,"routine","source","PRIVATE",["Ira","Daro"],"Ira",3)]) };
            var provider = new Planner();
            var cache = Path.Combine(root.FullName,"cache");
            var adapted = await WorldPreparation.EnrichAsync(draft,source,provider,cache,fallbackToSource:true);
            Check.That(provider.Reviewed && adapted.Scenes[0].SituationEvidence?.Single().Routine is { Delta:-2 },
                "a verified recurring duty is imported with the local world");
            var cached = await WorldPreparation.EnrichAsync(draft,source,StudioModelCalls.CacheOnly,cache,fallbackToSource:true);
            var path = Path.Combine(root.FullName,"market");
            EditionCompiler.Write(path,"market","1.0","The market","Author",cached,source,["ira"]);
            var package = StoryPackage.Load(path);
            var book = package.Book;
            var start = package.StartReading("as-ira");
            Check.That(book.FormatVersion >= BookEdition.SimulationFormat && book.EventRules.Single().Routine != null &&
                start.Events.Count == 1, "routine survives offline reuse, package binding and direct opening");
            var run = PhysicalItems.Wait(book,start,"wait 10 minutes")!.Value.State;
            Check.That(run.SituationHistory.Last().Value == 3 && run.Events.Count(e=>e.Outcome==EventOutcome.Applied)==2,
                "time advances two debits before a private payment");
            var paid = StoryEngine.Apply(book,run,StoryEngine.ResolveCustom(book,run,"Pay the levy")!);
            Check.That(paid.SituationHistory.Last().Value == 1 && StoryEngine.ResolveCustom(book,paid,"Pay the levy")==null &&
                StoryEngine.Available(book,paid).Any(a=>a.To!=null), "insufficient funds remove only the purchase");
            var invalid = adapted.Scenes[0].SituationEvidence!.Single();
            Check.That(SituationPreparation.Problem(episode,invalid with { Routine=invalid.Routine! with { EveryMinutes=9 } })!=null &&
                SituationPreparation.Problem(episode,invalid with { Routine=invalid.Routine! with { ReceiverId="imagined",ReceiverSense="sight" } })!=null,
                "uncited timing and invented receivers are rejected");
        }
        finally {root.Delete(true);}
    }

    private sealed class Planner : IStoryProvider
    {
        public bool Enabled => true;
        internal bool Reviewed;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Check.That(!JsonSerializer.Serialize(input).Contains("PRIVATE"), "no private analysis in world preparation");
            if (prompt.Contains("NUMA_WORLD_REVIEW"))
            {
                Reviewed=prompt.Contains("routine independently");
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {accepted=true,reason=""}));
            }
            Check.That(prompt.Contains("everyMinutes"), "the import asks about recurring changes");
            var observation=new CitedSituation("levy","Market dues","local credit",new("morning",Counter),
                Value:7,Unit:"veks",CounterpartyId:"daro",Minimum:0,Wording:new(Balance,"Ira checked the board."),
                Updates:[new(0,Pay,Delta:-2)]) {Routine=new("every 5 minutes",-2,"sight",5,Occurrences:3,ClosedBy:"fog")};
            var plan = new {scenes=new[] {new { scene=0,elements=Array.Empty<object>(),situations=new[]{observation} }}};
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(plan,JsonSerializerOptions.Web));
        }
    }

    internal static BookEdition Edition(bool receive = false, string sense = "sight", int format = BookEdition.SimulationFormat)
    {
        Scene At(string id, string name, params StoryAction[] actions) => new()
        {
            Id=id, Title=name, Location=name, Chapter=1, ViewpointId="ira", ViewpointName="Ira",
            Passage="Ira checked the flag.", Actions=[..actions]
        };
        StoryAction Step(string key,string target,int minutes) => new()
            {Id=key,To=target,Label="Walk to "+target,Passage="Ira walked.",Minutes=minutes};
        return new()
        {
            Id="estuary", Edition="1.0", Title="The market", Author="Author", Cover="cover.jpg",
            FormatVersion=format, StartScene="stall", Description="A day in the port.",
            NarrativeStyle=new(){Tense="Past",Perspective="Third person",Tone="Quiet"}, IncidentalPolicy=new(),
            Situations=[new("fees","ira","Balance"){Minimum=0,Unit="veks"}],
            EventRules=[new("duty",null,"daro","stall","Debit the scheduled fee.")
            {
                OnEntry=["stall"], Delay=5,Evidence=Duty,Recurrence=new("market",5,3),
                Routine=new(sense,"punch","fog",receive ? "pager" : null,receive ? "sight" : null),
                SituationChanges=[new("fees"){Delta=-2,KnownTo=["daro"]}]
            }],
            Scenes=[
                new(){Id="stall",Title="Board",Location="The stall",Chapter=1,ViewpointId="ira",ViewpointName="Ira",
                    Passage=Counter,People=[new(){Id="daro",Name="Daro",SubjectName="Ira",ObservesActions=true,HearsSpeech=true}],
                    SituationChanges=[new("fees"){Initialize=7}], Possessions=[new("punch","punch","daro"),new("pager","pager","ira")],
                    Actions=[Step("leave","bank",11),Step("finish","home",0),Step("paths","road",0),
                        new(){Id="order",Label="Order a replacement",Passage="Ira paid 4 veks.",Minutes=11,
                            SituationChanges=[new("fees"){Delta=-4}] }]},
                At("bank","The bank",Step("return","stall",1),Step("exit","home",1)),
                At("road","The stall",Step("one","quay",3),Step("out","home",1)),
                At("quay","The quay",Step("back","road",3),Step("two","pier",5)),
                At("pier","The pier",Step("west","quay",5)),
                new(){Id="home",Title="Home",Location="The hill",ViewpointId="ira",ViewpointName="Ira",Chapter=2,
                    Passage="Ira was home.",Ending=true}
            ]
        };
    }

    private static void Offsite()
    {
        var book = Edition();
        var start=StoryEngine.Start(book);
        Check.That(!StoryEngine.Available(book,start).Any(a=>a.Id=="order") &&
            StoryEngine.ResolveCustom(book,start,"Order a replacement")==null &&
            start.SituationHistory.Count==1 && start.Events.Single().Outcome == EventOutcome.Pending,
            "a long order cannot spend money due before completion or change the parent reading");
        var away=StoryEngine.Apply(book,start,"leave");
        Check.That(away.SituationHistory.Last().Value==3 && Situations.Last(away,"fees","ira")?.Value==7 &&
            Situations.Last(away,"fees","daro")?.Value==3,"leaving does not disclose stock changed in transit");
        var reload = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(away))!;
        var home=StoryEngine.Apply(book,reload,"return");
        Check.That(home.SituationHistory.Last() is {Observation:true,Value:3} &&
            home.Events.Count==3,"return reveals the current posted balance without starting another clock");
        var again=StoryEngine.Apply(book,StoryEngine.Apply(book,home,"leave"),"return");
        Check.That(again.Events.Count==3 && Situations.Last(again,"fees","ira")?.Value==1,
            "a completed duty does not restart on a further visit");
        var audio=Edition(sense:"hearing");
        var missed = StoryEngine.Apply(audio,StoryEngine.Apply(audio,StoryEngine.Start(audio),"leave"),"return");
        Check.That(Situations.Last(missed,"fees","ira")?.Value==7,"missed speech is never replayed as a visible posting");
        var remote=Edition(receive:true);
        var carrying=StoryEngine.Start(remote);
        var notified=StoryEngine.Apply(remote,carrying,"leave");
        Check.That(Situations.Last(notified,"fees","ira")?.Value==3,"an explicitly cited channel reports while travelling");
        var lost=carrying with { PersonalItems=carrying.PersonalItems.Where(i=>i.SourceId!="pager").ToList() };
        Check.That(Situations.Last(StoryEngine.Apply(remote,lost,"leave"),"fees","ira")?.Value==7,
            "a missing receiver prevents a private broadcast");
        var absent=start with { PersonalItems=start.PersonalItems.Select(i=>i.SourceId=="punch"?i with { HolderId="ira"}:i).ToList() };
        Check.That(StoryEngine.Apply(book,absent,"leave").Events.Count(e=>e.Outcome==EventOutcome.Cancelled)==2,
            "a worker without the tool cannot make the change");
        var fog=start with {Environment=new("Fog","Fog","Fog",null,null,1){Kind="fog"}};
        Check.That(StoryEngine.Apply(book,fog,"order").SituationHistory.Last().Value==3,
            "an established closure leaves enough for a competing transaction");
        var delayed=StoryEngine.Apply(book,fog,"leave");
        var clear=PhysicalItems.Wait(book,delayed with {Environment=null},"wait 5 minutes")!.Value.State;
        Check.That(clear.Events.Last().Outcome==EventOutcome.Applied && clear.SituationHistory.Last().Value==5,
            "missed slots stay missed and the next eligible shift runs after a closure");
        Check.Throws<BookValidationException>(Edition(format:28).Validate,"routine data requires format 29");
    }

    private static void Journeys()
    {
        var book=Edition();
        var start=StoryEngine.Start(book);
        var a=new MapPoint(48,2);
        var b=new MapPoint(48.001,2);
        var c=new MapPoint(48.002,2);
        var map=new StoryGeography
        {
            Version=1,Credit="The port map",
            Places=[new("a","Market","town",a),new("b","Quay","waterfront",b),new("c","Pier","landmark",c)],
            Scenes=[new("stall","a"){KnownPlaces=["b","c"]},new("road","a"),new("quay","b"),new("pier","c")],
            Journeys=[new("road","one","walk",120){Path=[a,b]},new("quay","back","walk",120){Path=[b,a]},
                new("quay","two","walk",220){Path=[b,c]},new("pier","west","walk",220){Path=[c,b]}]
        };
        map.Validate(book);
        var site=map.At("stall")!;
        var walk=map.WalksFrom(book,start,site).Single(w=>w.PlaceId=="c");
        Check.That(walk.Minutes==8 && walk.Metres==340 && walk.Path.SequenceEqual([a,b,c]),
            "a known public junction combines two independently reversible paths");
        var visit=map.Walk(book,start,site,walk.ActionId);
        Check.That(visit.Minute==8 && Situations.Last(visit,"fees","ira")?.Value==7 && Situations.Last(visit,"fees")?.Value==5,
            "walking advances the market without making a visitor an eyewitness");
        var back=ReadingWorld.Available(book,book.FindScene("stall")!,visit).Single(a=>a.WorldAction?.Kind=="back");
        var restored=ReadingWorld.Perform(book,visit,back.Id);
        Check.That(restored.Minute==16 && Situations.Last(restored,"fees","ira")?.Value==1,
            "the return clock and posted amount reflect both legs");
    }
}
