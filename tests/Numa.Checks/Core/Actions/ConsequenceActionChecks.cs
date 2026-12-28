using System.Text.Json;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConsequenceActionChecks
{
    private const string Detail="The brass plate shows two tide lines.";
    private static PublishedBook Edition()
    {
        static StoryAction Leave(string id,string label,string to)=>new(){Id=id,Label=label,Passage="A short walk.",To=to};
        var book=new BookEdition
        {
            Id="tides",Edition="1.0",FormatVersion=12,StartScene="quay",Title="West",Author="Fixture",
            Description="One afternoon.",Cover="cover.png",IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense="Present",Perspective="Third person",Tone="Quiet"},
            Characters=[
                new(){Id="protagonist",Name="Camille",Communication=new(){Speaks=["Lume"]}},
                new(){Id="ren",Name="Ren",Communication=new(){Speaks=["Lume"]}},
                new(){Id="avi",Name="Avi",Communication=new(){Speaks=["Tor"]}}],
            Scenes=[
                new(){Id="quay",Title="Departure",Location="Quay",ViewpointName="Camille",Chapter=1,
                    Passage="A brass plate hangs above the table. A token lies on the table.",
                    AllowIncidentalItems=true,Surfaces=["table"],Containers=["pouch"],
                    InitialPlacements=[new("token","token","table")],
                    Actions=[Leave("walk","Walk to the cabin","cabin"),Leave("change","Follow Ren","bank"),
                        Leave("watch","Walk to the tower","tower")]},
                new(){Id="cabin",Title="Arrival",Location="Cabin",ViewpointName="Camille",Chapter=2,
                    Passage="Ren and Avi are here.",People=[
                        new(){Id="ren",Name="Ren",SubjectName="Camille",CanConverse=true,HearsSpeech=true},
                        new(){Id="avi",Name="Avi",SubjectName="Camille",CanConverse=true,HearsSpeech=true}],
                    Actions=[Leave("depart","Go home","home")]},
                new(){Id="bank",Title="Arrival",Location="Bank",ViewpointName="Ren",ViewpointId="ren",
                    Chapter=2,Passage="The water is calm.", Actions=[Leave("finish","Go home","home")]},
                new(){Id="tower",Title="Tower",Location="Tower",ViewpointName="Camille",Chapter=2,
                    World=new(){Senses=["sight"]},Passage="The walls are thick.",Actions=[Leave("return","Go home","home")]},
                new(){Id="home",Title="Home",Location="Home",ViewpointName="Camille",Chapter=3,
                    Passage="The journey is over.",Ending=true}
            ]
        };
        var guide=new WorldGuide{Entries=[new(){Id="tides",PublicFrom=1,Chapters=[1],Source="Chapter one",Name="Plate",
            Kind="object",InspectAs="the brass plate",Status="established",Tags=["scene:quay"],Description=Detail}]};
        static byte[] Encode<T>(T value)=>JsonSerializer.SerializeToUtf8Bytes(value,JsonSerializerOptions.Web);
        var package=StoryPackage.Load(Encode(book),Encode(guide));
        return new(package.Book,package.Guide,"test",new Dictionary<string,string>());
    }

    internal static async Task RunAsync()
    {
        var edition=Edition();
        var book=edition.Book;
        var start=PreviewNavigation.Open(edition,StoryEngine.Start(book));
        Task<SavedRun> Submit(SavedRun parent,string input,bool environment=false)=>
            PreviewNavigation.AdvanceAsync(edition,parent,null,input,()=>null,environment:environment);
        static SavedRun Reload(SavedRun run)=>JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(run))!;
        IReadOnlyList<StoryAction> Pool(SavedRun run)=>StoryEngine.Available(book,run.State);
        var seen=await Submit(start,"Examine the brass plate");
        var arrival=Reload(await Submit(seen,"Walk to the cabin"));
        var missed=await Submit(start,"Walk to the cabin");
        var other=await Submit(seen,"Follow Ren");
        var recall=Pool(arrival).Single(a=>a.FollowUp==FollowUpKind.Recall);
        // A conversation in a shared language is available independently
        // of the inspection. It must not hint at the private observation.
        var ordinary=Pool(missed).Where(a=>a.FollowUp!=null).ToArray();
        Check.That(ordinary is [{ FollowUp:FollowUpKind.Dialogue,Interaction.Target:"ren" }] &&
            !ordinary[0].Passage.Contains(Detail) && !ordinary[0].Label.Contains("plate") &&
            !Pool(missed).Any(a=>a.Account?.Basis=="reported"),
            "skipping the inspection leaves only ordinary dialogue with the speaker who can understand");
        bool SameConversation(SavedRun run)=>Pool(run).Where(a=>a.FollowUp!=null && a.Id!=recall.Id)
            .Select(a=>(a.Id,a.Label,a.Passage)).SequenceEqual(ordinary.Select(a=>(a.Id,a.Label,a.Passage)));
        Check.That(new[]{start,seen,other}.All(r=>Pool(r).All(a=>a.FollowUp==null)) &&
            SameConversation(arrival) && !Pool(arrival).Any(a=>a.Account?.Basis=="reported"),
            "only a past inspection by this actor unlocks preparation, and it does not share the result");
        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,missed.State,recall.Id),"a skipped inspection cannot be prepared");
        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,other.State,recall.Id),"other viewpoint cannot replay a private discovery");
        var prepared=Reload(await Submit(arrival,recall.Label));
        Check.That(prepared.State.CharacterMemories.Where(m=>m.Item==Detail).Select(m=>m.CharacterId).SequenceEqual(["protagonist"]) &&
            SameConversation(prepared) && Pool(prepared).All(a=>a.Id!=recall.Id),"preparation is private and cannot be harvested repeatedly");
        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,prepared.State,recall.Id),"a saved preparation is single-use");
        var report=Pool(prepared).Single(a=>a.Account?.Basis=="reported");
        var told=Reload(await Submit(prepared,report.Label));
        Check.That(report.Account!.HeardBy.SequenceEqual(["ren"]) && told.State.CharacterMemories.Any(m=>
            m.Item==Detail && m.CharacterId=="ren" && m.ReportedBy=="protagonist") &&
            told.State.CharacterMemories.All(m=>m.CharacterId!="avi" || m.Item!=Detail) &&
            Pool(told).All(a=>a.Account?.Basis!="reported"),"a spoken report reaches only someone who understands");

        var carrying=await Submit(start,"Pick up the token");
        var timed=await Submit(carrying,"when minute 3 then Walk to the cabin");
        var wet=await Submit(timed,"It starts raining",true);
        var monitor=Pool(wet).Single(a=>a.FollowUp==FollowUpKind.Monitor);
        var stow=Pool(wet).Single(a=>a.FollowUp==FollowUpKind.Store);
        Check.That(Pool(carrying).All(a=>a.FollowUp==null) && monitor.Minutes==3 && wet.State.Minute==0 &&
            Pool(await Submit(wet,"Walk to the cabin")).All(a=>a.FollowUp!=FollowUpKind.Store) &&
            Pool(await Submit(wet,"Walk to the tower")).All(a=>a.FollowUp==null),
            "exposure, available senses and a pending instruction govern the offered actions");
        var saved=JsonSerializer.Serialize(wet);
        try { await Submit(wet,ReaderPlans.ShowFollowUps); throw new InvalidDataException("Listing actions took a turn."); }
        catch(ClarificationNeeded q)
        {
            Check.That(saved==JsonSerializer.Serialize(wet) && q.Options.SequenceEqual([monitor.Label,stow.Label]),
                "the follow-up control lists eligible choices without committing a turn");
        }
        var putAway=Reload(await Submit(wet,stow.Label));
        var held=putAway.State.PersonalItems.Single();
        Check.That(held.Id==carrying.State.PersonalItems.Single().Id && held.Container=="pouch" &&
            Pool(putAway).All(a=>a.FollowUp!=FollowUpKind.Store) && wet.State.PersonalItems.Single().Container==null,
            "stowing preserves the identity of the held object and the other branch");
        var waited=Reload(await Submit(wet,monitor.Label));
        Check.That(waited.State.Minute==3 && waited.State.Environment==wet.State.Environment &&
            Pool(waited).All(a=>a.FollowUp!=FollowUpKind.Monitor) && waited.State.CharacterMemories.Any(m=>
                m.CharacterId=="protagonist" && m.Item.Contains("persisted through the pause",StringComparison.Ordinal)),
            "monitoring stops at the deadline, records an observation and never clears weather by itself");
        var meet=await Submit(waited,"Walk to the cabin");
        var informed=await Submit(meet,Pool(meet).Single(a=>a.Account?.Basis=="reported").Label);
        var dry=await Submit(informed,EnvironmentPrompt.Reset,true);
        var again=await Submit(dry,"It starts raining",true);
        var listened=await Submit(again,Pool(again).Single(a=>a.FollowUp==FollowUpKind.Monitor).Label);
        Check.That(Pool(informed).All(a=>a.Account?.Basis!="reported") &&
            Pool(listened).Single(a=>a.Account?.Basis=="reported").Account!.HeardBy.SequenceEqual(["ren"]),
            "an old report cannot suppress news about a second episode at the same place");
        var cleared=await Submit(waited,EnvironmentPrompt.Reset,true);
        Check.That(Pool(cleared).All(a=>a.FollowUp==null) &&
            Pool(await Submit(cleared,"It starts raining",true)).Any(a=>a.FollowUp==FollowUpKind.Monitor) &&
            Pool(await Submit(wet,"freedom: Faithful")).All(a=>a.FollowUp==null),
            "clearing, a new episode and faithful reading re-evaluate the options");
        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,cleared.State,monitor.Id),"invalidated action is no longer legal");
        Console.WriteLine("Passed private inspection, explicit reporting, language, exposure, storage, interrupted waits and revalidation.");
    }
}
