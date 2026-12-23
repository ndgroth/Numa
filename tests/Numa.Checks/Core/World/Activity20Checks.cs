using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class Activity20Checks
{
    internal static async Task RunAsync()
    {
        if (Program.IncludeGateChecks()) await GateAsync();
        await FerryAsync();
        await TimedWork();
        await Conditions();
        Console.WriteLine("Passed resumable work, tools, setbacks, deadlines, competing signals and confirmed contingency plans.");
    }

    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static async Task<SavedRun> Play(PublishedBook book,SavedRun? prior,params string[] steps)
    {
        var current = prior ?? PreviewNavigation.Open(book,book.StartReading(null));
        foreach (var step in steps)
            current = await PreviewNavigation.AdvanceAsync(book,current,null,step,()=>null);
        return current;
    }

    private static ActivityState? Job(SavedRun run,string action) =>
        ActivityProgress.Latest(run.State,"protagonist",run.State.SceneId,action);

    private static StoryAction? Choice(PublishedBook book,SavedRun run,string action) =>
        StoryEngine.Available(book.Book,run.State).FirstOrDefault(a => a.Id == action);

    private static PublishedBook Edition(string id,string version)
    {
        var root = Path.Combine(Program.FindBooks(),id);
        var path = Program.TestEditionPath(Program.FindBooks(), id, version);
        static JsonObject Read(string file) => JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
        var data = Read(Path.Combine(path,"book.json"));
        data["formatVersion"] = 20;
        var modules = Directory.GetFiles(Path.Combine(path,"world"), "*.json")
            .Select(file => (Name:Path.GetFileName(file), Data:Read(file))).ToList();
        var scenes = modules.Select(m => m.Data).Append(data).SelectMany(m => m["scenes"]?.AsArray() ?? [])
            .ToDictionary(s => s!["id"]!.ToString(), s => s!.AsObject());
        void AddOrReplace(JsonArray rows, JsonNode row)
        {
            var existing = rows.SingleOrDefault(item => item!["id"]!.ToString() == row["id"]!.ToString());
            if (existing is null) rows.Add(row.DeepClone());
            else rows[rows.IndexOf(existing)] = row.DeepClone();
        }
        var proposal = Read(Path.Combine(root,"adaptations",(id=="gold-rush" ? "1.17.17" : version)+"-format20.json"));
        foreach (var placement in proposal["placements"]!.AsArray())
        {
            var scene = scenes[placement!["scene"]!.ToString()];
            scene["placeId"] = placement["placeId"]!.DeepClone();
            var surfaces = (scene["surfaces"] ??= new JsonArray()).AsArray();
            var surface = placement["item"]!["surface"]!.ToString();
            if (!surfaces.Any(s => s!.ToString() == surface)) surfaces.Add(surface);
            (scene["initialPlacements"] ??= new JsonArray()).AsArray().Add(placement["item"]!.DeepClone());
        }
        foreach (var choice in proposal["choices"]!.AsArray())
        {
            var action = choice!["action"]!;
            if (action["timing"]?["work"] != null || id == "gold-rush" && action["message"] != null)
                AddOrReplace(scenes[choice["scene"]!.ToString()]["actions"]!.AsArray(), action);
        }
        foreach (var rule in proposal["events"]!.AsArray())
            if (id == "gold-rush" && rule!["initiative"]?["messageId"] != null)
                AddOrReplace((data["eventRules"] ??= new JsonArray()).AsArray(), rule);
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),File.ReadAllBytes(Path.Combine(path,"world.json")),
            modules.Select(m => (m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Data))).ToArray());
        return new(package.Book,package.Guide,"check",new Dictionary<string,string>());
    }

    private static async Task GateAsync()
    {
        var gold = Edition("gold-rush",Program.GoldRushEdition);
        var sent = await Play(gold,null,"open-gate","take-room","learn-the-gate","try-latch-yourself",
            "back-to-back-steps","prepare-gate-text","send-gate-text");
        var partial = Reload(await Play(gold,sent,"Keep working until Graham replies or someone arrives, whichever happens first."));
        Check.That(partial.State.Minute == sent.State.Minute+6 && Job(partial,"clean-steps") is { MinutesWorked:6,Remaining:6 } &&
            Choice(gold,partial,"clean-steps")?.Minutes == 6,"The first visible response stops the job.");
        var normal = await Play(gold,sent,"clean-steps");
        foreach (var request in new[] { "resume working","Resume scrubbing the steps.","Resume what I was doing.",
            "Finish cleaning the steps.","clean-steps" })
        {
            var resumed = await Play(gold,partial,request);
            Check.That(resumed.State.Minute == normal.State.Minute && Job(resumed,"clean-steps")?.Completed == true &&
                Choice(gold,resumed,"clean-steps") == null,"Each way to resume spends the remaining six minutes only.");
        }
        var read = Reload(await Play(gold,partial,"open-gate-reply","consider-gate-reply"));
        var finished = await Play(gold,read,"resume working");
        Check.That(finished.State.Minute == sent.State.Minute + 14 && Job(partial,"clean-steps")?.Remaining == 6,
            "Reading a reply has a separate time cost, preserving each fork.");
        var shortWork = Reload(await Play(gold,sent,"Keep working until somebody arrives, up to 2 minutes."));
        var secondStop = Reload(await Play(gold,shortWork,"Keep working until Graham replies."));
        Check.That(Job(secondStop,"clean-steps")?.Remaining == 6 && (await Play(gold,secondStop,"resume working")).State.Minute == normal.State.Minute,
            "Repeated pauses preserve the first and second segments of work.");
        var competing = await Play(gold,sent,"Wait until Graham replies or someone arrives, up to 10 minutes.");
        Check.That(competing.State.Minute == sent.State.Minute+6 && Job(competing,"clean-steps") == null,
            "The same stopping rule also applies to a plain wait.");
    }

    private static async Task FerryAsync()
    {
        var beacon = Edition("the-last-beacon","1.2.1");
        var desk = await Play(beacon,null,"give-time");
        var wiped = Reload(await Play(beacon,desk,"Keep working until somebody arrives, up to two minutes."));
        var last = await Play(beacon,wiped,"resume wiping the counter");
        Check.That(wiped.State.Minute == desk.State.Minute+2 && last.State.Minute == desk.State.Minute+6 &&
            Choice(beacon,last,"dry-counter") == null && Choice(beacon,desk,"dry-counter")?.Minutes == 6,
            "Returning to the interrupted ferry office job does not repeat completed minutes.");
    }

    private static BookEdition Fixture(int format = 20, bool hears = true) => new()
    {
        Id="signal", Edition="1.0", FormatVersion=format, Title="Quay", Description="Closing time",
        Author="Writer", Cover="cover.png", StartScene="desk", IncidentalPolicy=new(),
        NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
        Facts=new[] { "opened","written","filed" }.Select(id =>
            new FactDefinition { Id=id,Kind="event",Label=id }).ToList(),
        Calendar=new() { Routines=[new("change","desk",4,0,"The storm breaks.","The wind rises.","hearing")] },
        Scenes=[new()
        {
            Id="desk", ViewpointName="Tay", Location="Wharf", Title="Desk", Passage="The wind rises. The clerk watches the gate.",
            People=[new() { Id="clerk",Name="Ren",CanConverse=true,HearsSpeech=true,ObservesActions=true },
                new() { Id="porter",Name="Vic" }],
            Possessions=[new("pen","pen","protagonist"),new("sheet","sheet","protagonist")],
            World=new()
            {
                Senses=hears ? ["hearing","sight"] : ["sight"],
                Social=new() { Conversations=[
                    new("refuse","the trip",[new("clerk","protagonist","say","I refuse.")])
                        { WhenAddressed=true,Reply=new("refused") { Form="what" } }] },
                Reality=new() { Encounters=[new("visit","porter","enter","Vic steps inside.") { AfterMinutes=5 }] }
            },
            Actions=[
                new() { Id="stay",Label="Remain here",Passage="I stand still." },
                new() { Id="close",Label="Close the book",Passage="I shut it.", Remove=["opened"] },
                new() { Id="reset",Label="Discard the page",Passage="I put it away.", Remove=["opened","written","filed"] },
                new() { Id="give",Label="Hand over the pen",Passage="I pass it to Ren.", Handoff=new("pen","protagonist","clerk") },
                new() { Id="receive",Label="Recover the pen",Passage="I take the pen.", Handoff=new("pen","clerk","protagonist") },
                new() { Id="write",Label="Write the note",Minutes=12,Passage="The note is filed.",Add=["filed"],
                    Timing=new("I stop.") { Activity="working", Work=new() { Tools=["pen"],Materials=["sheet"],ResetBy=["reset"] },
                        Phases=[new(0) { Add=["opened"] }, new(5) { Add=["written"] }] } }
            ]
        }]
    };

    private static PublishedBook Publish(BookEdition edition)
    {
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(edition,JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
        return new(package.Book,package.Guide,"check",new Dictionary<string,string>());
    }

    private static async Task TimedWork()
    {
        Check.Throws<BookValidationException>(()=>Fixture(19).Validate(),"Work rules require format 20.");
        var book = Publish(Fixture());
        var partial = await Play(book,null,"Keep working until someone arrives.");
        Check.That(partial.State.Minute == 5 && partial.State.Facts.SequenceEqual(["opened"]),
            "A stop exactly at the checkpoint pauses before the next phase.");
        var lost = await Play(book,partial,"Close the book","Hand over the pen");
        Check.That(StoryTime.Visible(book.Book,book.Scene("desk"),partial.State).Any(s => s.Contains("pen carried") && s.Contains("sheet carried")) &&
            StoryTime.Visible(book.Book,book.Scene("desk"),lost.State).All(s => !s.Contains("pen carried")),
            "The activity description checks current custody, even after a transfer.");
        Check.That(Choice(book,lost,"write") == null,"A missing required tool blocks resumption.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(book,lost,"Resume working."),"Cannot work without the tool.");
        var ready = Reload(await Play(book,lost,"Recover the pen"));
        var done = await Play(book,ready,"Resume working.");
        Check.That(done.State.Minute == 12 && done.State.Facts.ToHashSet().SetEquals(["written","filed"]) &&
            Choice(book,done,"write") == null,"A restored tool permits resumption, without repeating the initial phase.");
        var undo = await Play(book,done,"Discard the page");
        Check.That(Choice(book,undo,"write")?.Minutes == 12 && !undo.State.Facts.Contains("filed"),
            "A real setback can make completed work necessary again.");
        var abandoned = await Play(book,partial,"abandon work");
        Check.That(Job(abandoned,"write")?.Abandoned == true && Choice(book,abandoned,"write")?.Minutes == 12,
            "Abandonment starts a fresh attempt and never grants completion.");
        var interrupted = Fixture();
        interrupted.EventRules.Add(new("spill",new("desk","close"),"clerk","desk","Move the cup.")
        {
            Delay=1, Remove=["opened","written","filed"], Discoveries=[new("desk","Ink spreads across the page.")]
        });
        interrupted.Scenes[0].Actions.Add(new() { Id="copy",Label="Copy the page",Minutes=3,Passage="I finish the copy.",
            Timing=new("I pause.") { Activity="copying", Work=new() { ResetEvents=["spill"] } } });
        var spilled = Publish(interrupted);
        var redo = await Play(spilled,null,"Copy the page","Close the book","wait 1 minute");
        Check.That(Choice(spilled,redo,"copy")?.Minutes == 3 && Job(redo,"copy") is { Abandoned:true,MinutesWorked:0 },
            "Witnessing a later spill invalidates the completed copy.");
    }

    private static async Task Conditions()
    {
        var book = Publish(Fixture());
        var weather = await Play(book,null,"Wait ten minutes, unless the weather gets worse.");
        var quiet = await Play(Publish(Fixture(hears:false)),null,"Wait ten minutes, unless the weather gets worse.");
        Check.That(weather.State.Minute == 4 && quiet.State.Minute == 10,"Only observable weather changes stop the wait.");
        var flag = await Play(book,null,"Tell me when the weather gets worse.");
        var storm = StoryEnvironment.Change(book.Book,flag.State,new("Storm","Thunder sounds.","Thunder sounds.",
            "rain","thunder",flag.State.Revision+1) { Kind="storm" });
        Check.That(storm.State.Directives.Any(d => d.Kind == "fulfilled") &&
            storm.State.ClockHistory.Any(c => c.Text.Contains("worsened")),"A live change also satisfies a saved weather watch.");
        var early = await Play(book,null,"Finish working before noon, but stop if someone arrives.");
        Check.That(early.State.Minute == 5 && Job(early,"write")?.Remaining == 7,"An arrival takes priority over a later deadline.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(book,null,"Finish working before 00:04, but stop if the phone rings."),
            "A job cannot be silently started if its requested deadline is impossible.");
        var saved = Reload(await Play(book,null,"If he refuses, ask when he'll return."));
        var pending = ReaderIntentions.Visible(book.Book,book.Scene("desk"),saved.State).Single();
        Check.That(pending.ReadyAction == null,"A contingent question cannot be asked before a refusal.");
        var refused = Reload(await Play(book,saved,"Ask Ren, What about the trip?"));
        var follow = ReaderIntentions.Visible(book.Book,book.Scene("desk"),refused.State).Single();
        Check.That(follow.ReadyAction != null && !refused.Moments[^1].Text.Contains("When will you return"),
            "A refusal offers a follow-up without taking the next turn.");
        var asked = await Play(book,refused,$"carry out {follow.Id}");
        Check.That(asked.Moments[^1].Text.Contains("When will you return?") &&
            ReaderIntentions.Visible(book.Book,book.Scene("desk"),asked.State).Count == 0,
            "A confirmed question is spoken exactly once.");
        var plan = await Play(book,null,"If someone arrives, close the book.","wait 10 minutes");
        var offered = ReaderIntentions.Visible(book.Book,book.Scene("desk"),plan.State).Single();
        Check.That(offered.ReadyAction == "close" && plan.State.Minute == 5 &&
            (await Play(book,plan,$"carry out {offered.Id}")).State.Turns[^1].ActionId == "close",
            "A conditional action is revalidated and requires confirmation.");
    }
}
