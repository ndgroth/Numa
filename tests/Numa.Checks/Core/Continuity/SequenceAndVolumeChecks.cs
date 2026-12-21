using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SequenceAndVolumeChecks
{
    private const string Promise = "I promised to return the chart.";
    private const string Hidden = "The berth has been reassigned.";
    private const string Future = "A sail appears beyond the bar.";
    private const string Plan = "Make the promise, then spend the token, then spend the token";

    private static BookEdition Volume(bool sequel, int length = 300, int version = 10, bool widen = false,
        DevelopmentTrack? practice = null)
    {
        var scenes = new List<Scene>
        {
            new()
            {
                Id="dock",Title="Dock",Location="Landing",Passage=practice?.Adaptation?.Evidence ?? "A boat waits.",ViewpointName="Ren",
                Possessions=[new("chart","chart","protagonist")],
                World=new() { Development=[practice ?? new DevelopmentTrack("chart-reading","ability","The symbols are unfamiliar.","I know the soundings.")
                    { Experiences=sequel ? [] : [new("pledge",1)], After=sequel ? ["honour"] : [] }] },
                People=[new() { Id="clerk",Name="Lee" }],
                Actions=sequel ? [
                    new() { Id="honour",Label="Honour the promise",To="finish",Passage="The chart changes hands.",
                        Requires=["promised"],ArcRequires=[new("return","pledged")],
                        Handoff=new("chart","protagonist","clerk") },
                    new() { Id="observe",Label="Wait and then listen",Passage="A rope creaks." },
                    new() { Id="leave",Label="Leave",Passage="The boat departs.",To="finish" }
                ] : [
                    new() { Id="pledge",Label="Make the promise",Passage=Promise+" Lee teaches me the soundings.",Add=["promised"],
                        ArcChanges=[new("return","pledged","progress","Private annotation") { KnownTo=["protagonist"],ReaderLabel=Promise }] },
                    new() { Id="spend",Label="Spend the token",Passage="The token falls into the slot.",
                        SituationRequires=[new("fare") { AtLeast=1 }],SituationChanges=[new("fare") { Delta=-1 }] },
                    new() { Id="follow",Label="Follow Lee",Passage="The clerk opens the register.",To="office" },
                    new() { Id="travel",Label="Travel upriver",Passage="The tide turns.",To="leg-1" }
                ]
            }
        };
        if (!sequel)
        {
            scenes.Add(new() { Id="office",Title="Office",Location="Desk",ViewpointId="clerk",ViewpointName="Lee",
                Passage="A register lies open.",Actions=[
                    new() { Id="revise", Label="Change the berth",Passage=Hidden,Add=["hidden"],To="finish",
                        SituationChanges=[new("berth") { Set=2,KnownTo=["clerk"] }] }
                ] });
            for (int i=1;i<=length;i++)
                scenes.Add(new() { Id=$"leg-{i}",Title=$"Crossing {i}",Location="River",Chapter=i+1,Passage=$"Marker {i} slides past.",
                    Actions=[new() { Id="row",Label="Row upstream",Passage="The oars lift.",
                        To=i==length ? "finish" : $"leg-{i+1}" }] });
        }
        scenes.Add(new() { Id="finish",Title="The harbour",Location="Landing",Chapter=length+2,Ending=true,
            Passage=sequel ? Future : "The ship sails." });
        return new()
        {
            Id=sequel ? "return" : "outbound",Edition="1.0",Title=sequel ? "Homeward" : "Outbound",FormatVersion=version,
            Author="Writer",Description="A voyage.",Cover="cover.png",StartScene="dock",Scenes=scenes,
            NarrativeStyle=new() { Perspective="First person",Tense="Present",Tone="Quiet" },IncidentalPolicy=new(),
            Characters=[new() { Id="protagonist",Name="Ren" },new() { Id="clerk",Name="Lee" }],
            Facts=[new() { Id="promised",Label=Promise,ReaderVisible=true,Kind="event" },
                   new() { Id="hidden",Label=Hidden,ReaderVisible=true,Kind="event",KnownTo=widen ? ["protagonist","clerk"] : ["clerk"] }],
            Scenarios=sequel ? [new() { Id="home",Title="Home",Scene="dock",InitialFacts=["promised"] }] : [],
            Situations=[new("fare","protagonist","Fare") { Minimum=0,InitialValue=1 },
                new("berth","clerk","Berth") { InitialValue=1,KnownTo=["protagonist","clerk"] }],
            Arcs=[new() { Id="return",Title="The loan",ReaderVisible=true,
                Beats=[new() { Id="pledged",Title="Promise",Scenes=["dock"],Requires=["promised"] }] }],
            Volumes=new()
            {
                Previous=sequel ? new("outbound","1.0") : null, Next=sequel ? null : new("return","1.0"),
                ExitScenes=sequel ? [] : ["finish"],Characters=["protagonist","clerk"],Items=["chart"],
                Development=["chart-reading"],
                Facts=["promised","hidden"],Situations=["fare","berth"],Arcs=["return"]
            }
        };
    }

    private static void PracticeAcrossVolumes()
    {
        var training = new Adaptation(3, 5, 0, "Three minutes between drills. A step fades every five minutes.");
        var practice = new DevelopmentTrack("chart-reading", "habit", "I check the legend.", "I read the chart by reflex.")
        {
            Threshold = 2, Adaptation = training, Experiences = [new("pledge", 1), new("travel", 1)]
        };
        var repeat = practice with { Experiences = [new("observe", 1)], After = ["honour"] };
        var first = Volume(false, 1, 12, practice: practice);
        var second = Volume(true, 1, 12, practice: repeat);
        second.Validate();
        static Reading Wait(BookEdition book, Reading state, int minutes) =>
            PhysicalItems.Wait(book, state, $"wait {minutes} minutes")!.Value.State;
        bool Ready(Reading state) => StoryEngine.Available(second, state).Any(a => a.Id == "honour");
        var lesson = StoryEngine.Apply(first, StoryEngine.Start(first), "pledge");
        var trained = StoryEngine.Apply(first, Wait(first, lesson, 3), "travel");
        Reading Finish(int elapsed) => StoryEngine.Apply(first, Wait(first, trained, elapsed), "row");
        var ending = Finish(2);
        var opening = VolumeContinuity.Continue(first, ending, second);
        var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(opening))!;
        Check.That(saved.DevelopmentHistory.Single().PractisedAt == -2 && Ready(saved) &&
            StoryEngine.Apply(second, saved, "observe").DevelopmentHistory.Count == 1 &&
            StoryEngine.Apply(second, Wait(second, saved, 1), "observe").DevelopmentHistory[^1].Level == 3,
            "practice spacing spans the clock reset and a saved opening");
        Check.That(Ready(Wait(second, saved, 2)) && !Ready(Wait(second, saved, 3)) &&
            !Ready(VolumeContinuity.Continue(first, Finish(5), second)),
            "a habit fades on schedule whether the lapse falls before or after the volume boundary");
        var old = ending with { Minute = int.MaxValue, DevelopmentHistory = [ending.DevelopmentHistory[^1] with { PractisedAt = -10 }] };
        var aged = VolumeContinuity.Continue(first, old, second);
        Check.That(!Ready(aged) && StoryEngine.Apply(second, aged, "observe").DevelopmentHistory[^1].Level == 1,
            "a very old practice timestamp cannot wrap into a fresh lesson or block retraining");
        var mismatch = Volume(true, 1, 12, practice: repeat with { Adaptation = training with { RelaxEvery = 6 } });
        mismatch.Validate();
        Check.Throws<InvalidOperationException>(() => VolumeContinuity.Continue(first, ending, mismatch),
            "a sequel cannot reinterpret a learned habit on a different schedule");
    }

    internal static async Task RunAsync(IReadingStore? database=null)
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer,menu) = ProviderStub.Services(http,false);
        var store = database ?? new MemoryStore();
        var owner = "volume-" + Guid.NewGuid().ToString("N");
        var root = Directory.CreateTempSubdirectory("numa-volumes-");
        var created = new HashSet<Guid>();
        try
        {
            foreach (var book in new[]{Volume(false),Volume(true)})
            {
                var folder = root.CreateSubdirectory(book.Id);
                var assets = folder.CreateSubdirectory("assets");
                File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,book.Cover));
                await File.WriteAllBytesAsync(Path.Combine(folder.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
                await File.WriteAllTextAsync(Path.Combine(folder.FullName,"world.json"),"""{"entries":[]}""");
            }
            var catalog = new BookCatalog(root.FullName);
            ReaderLibrary Reader(string? user=null) => new(catalog,store,new TestIdentity(user ?? owner),writer,menu);
            var first = catalog.Current("outbound");
            var second = catalog.Current("return");
            var start = await Reader().StartAsync(first.Book.Id);
            created.Add(start.Id);
            await Check.ThrowsAsync<InvalidOperationException>(()=>Reader().ContinueVolumeAsync(start.Id,0),"an unfinished volume cannot seed another");
            var made = await Reader().CustomAsync(start.Id,0,Plan,start.SubmissionId);
            var replay = await Reader().CustomAsync(start.Id,0,Plan,start.SubmissionId);
            Check.That(made.Revision==1 && replay.Revision==1 && made.KnownFacts.Contains(Promise) &&
                replay.Sequence is { Completed:1,Next:"spend the token" } && replay.Situations.Contains("Fare — 1"),
                "the first step commits once and defers the second step");
            var next = await Reader().GetAsync(start.Id);
            var spent = await Reader().CustomAsync(start.Id,next.Revision,next.Sequence!.Next!,next.SubmissionId);
            Check.That(spent.Sequence is { Completed:2,Stopped:not null,Next:null } && spent.Situations.Contains("Fare — 0"),
                "a depleted resource stops a sequence with the completed effects intact");
            await Check.ThrowsAsync<InvalidOperationException>(()=>Reader().CustomAsync(start.Id,spent.Revision,"Spend the token"),
                "a stopped step cannot be forced");
            var branch = await Reader().ForkAsync(start.Id,1);
            created.Add(branch.Id);
            var changed = await Reader().CustomAsync(branch.Id,branch.Revision,"Follow Lee then change the berth");
            Check.That(branch.Sequence?.Next=="spend the token" && changed.Sequence is { Next:null,Stopped:not null } &&
                changed.Situations.All(s=>!s.StartsWith("Fare")) && !changed.KnownFacts.Contains(Promise),
                "a fork restores its pending step and a viewpoint switch discards the replacement queue");
            var clerk = await Reader().CustomAsync(start.Id,spent.Revision,"Follow Lee");
            var end = await Reader().CustomAsync(start.Id,clerk.Revision,"Change the berth");
            Check.That(end.Ended && end.NextVolumeTitle==second.Book.Title,"a linked authored ending exposes the pinned continuation");
            await Check.ThrowsAsync<KeyNotFoundException>(()=>Reader("outsider").ContinueVolumeAsync(start.Id,end.Revision),"continuation requires ownership of the source");
            var home = await Reader().ContinueVolumeAsync(start.Id,end.Revision);
            created.Add(home.Id);
            var restored = await Reader().GetAsync(home.Id);
            var old = (await store.GetAsync(owner,start.Id)).Save.State;
            var state = (await store.GetAsync(owner,home.Id)).Save.State;
            Check.That(state.PreviousVolume?.ReadingId==old.Id && state.PersonalItems.Single().Id==old.PersonalItems.Single().Id &&
                state.Progress.Single().Change.Evidence==null && state.Turns.Count==0 && restored.History.Count==1 &&
                restored.KnownFacts.Contains(Promise) && restored.KnownFacts.Contains("I know the soundings.") &&
                restored.Inventory.SequenceEqual(["chart"]) &&
                restored.Situations.Contains("Fare — 0") && restored.Situations.Contains("Berth — 1 (last observed)") &&
                state.SituationHistory.Last(r=>r.SituationId=="berth").Value==2 &&
                !JsonSerializer.Serialize(restored).Contains(Hidden) && !JsonSerializer.Serialize(restored).Contains(Future) &&
                restored.Choices.Any(c=>c.Id=="honour"),"only previously established, correctly disclosed continuity enters the sequel");
            var listen = await Reader().CustomAsync(home.Id,restored.Revision,"Wait and then listen");
            Check.That(listen.Sequence==null,"a prepared compound label remains atomic");
            var honour = await Reader().CustomAsync(home.Id,listen.Revision,"Honour the promise");
            var again = await Reader().ForkAsync(home.Id,0);
            created.Add(again.Id);
            Check.That(honour.Ended && honour.Inventory.Count==0 && again.Inventory.Single()=="chart" &&
                again.Choices.Any(c=>c.Id=="honour") && (await Reader().GetAsync(start.Id)).Revision==end.Revision,
                "a subsequent handoff and rewind cannot alter the previous volume");
            if (database == null)
            {
                PracticeAcrossVolumes();
                var restricted = new ReaderLibrary(catalog,store,new TestIdentity(owner,registered:true),writer,menu);
                await store.GrantBookAsync(owner,first.Book.Id,CancellationToken.None);
                await Check.ThrowsAsync<InvalidOperationException>(()=>restricted.ContinueVolumeAsync(start.Id,end.Revision),
                    "the source owner must also have access to the second volume");
                var chart = old.PersonalItems.Single();
                var left = old with { Facts=[],Progress=[],PersonalItems=[chart with
                    { HolderId=null,Placement=new("scene:dock","bench","on") }] };
                var noPromise = VolumeContinuity.Continue(first.Book,left,second.Book);
                Check.That(!noPromise.Facts.Contains("promised") && second.StartReading(null).Facts.Contains("promised") &&
                    !IncidentalActions.VisiblePlacements(second.Scene("dock"),noPromise).Any(),
                    "a sequel's default facts and reused local scene ID cannot recreate a commitment or move an object");
                Check.Throws<BookValidationException>(()=>Volume(true,version:9).Validate(),"volume links require format 10");
                var wider = Volume(true,widen:true);
                wider.Validate();
                Check.Throws<InvalidOperationException>(()=>VolumeContinuity.Continue(first.Book,old,wider),"a sequel cannot broaden the audience of a fact");
                await StudioAsync(first,second);
            }
            Check.That(provider.Calls==0,"offline steps and volume replay need no model calls");
            Console.WriteLine($"Passed interrupted sequences, pinned volumes and private continuity using {store.GetType().Name}.");
        }
        finally
        {
            foreach (var id in created) await store.DeleteAsync(owner,id);
            root.Delete(true);
        }
    }

    private static async Task StudioAsync(PublishedBook first, PublishedBook second)
    {
        var run = PreviewNavigation.Open(first,first.StartReading(null));
        Check.That(ActionSequence.Begin(first.Book,run.State,"Make the promise and spend the token",null)?.Remaining.Count==2 &&
            ActionSequence.Begin(first.Book,run.State,"Inspect the mast and sail",null)==null,
            "only independently recognized actions can use a simple conjunction");
        Check.That(ActionSequence.Begin(first.Book,run.State,"Say “first, then last”",null)==null,"quoted then stays inside speech");
        await Check.ThrowsAsync<InvalidOperationException>(()=>PreviewNavigation.AdvanceAsync(first,run,null,
            "a then b then c then d then e then f then g",()=>null),"a long input cannot run a prefix before rejection");
        run = await PreviewNavigation.AdvanceAsync(first,run,null,"Make the promise; Travel upriver",()=>null);
        run = await PreviewNavigation.AdvanceAsync(first,run,null,run.Moments[^1].Sequence!.Next,()=>null);
        var item = run.State.PersonalItems.Single().Id;
        for (int i=1;i<=300;i++)
        {
            if (i%50==0) run = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(run))!;
            run = await PreviewNavigation.AdvanceAsync(first,run,"row",null,()=>null);
        }
        var state = VolumeContinuity.Continue(first.Book,run.State,second.Book);
        Check.That(run.State.Revision==302 && run.Moments.Count==48 && run.State.Turns[0].Passage.Length==0 &&
            state.PersonalItems.Single().Id==item && StoryEngine.Available(second.Book,state).Any(a=>a.Id=="honour"),
            "a 300-chapter trip retains the original commitment beyond the preview window and into a new edition");
    }
}
