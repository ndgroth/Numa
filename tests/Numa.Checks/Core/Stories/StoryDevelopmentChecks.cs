using System.Diagnostics;
using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StoryDevelopmentChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        await GateAsync(catalog);
        await ImportedRulesAsync();
        await BrushAsync(catalog);
        WarAndPeace(catalog);
    }

    private static async Task GateAsync(BookCatalog catalog)
    {
        var book = catalog.Current("gold-rush");
        if (book.Book.EventRules.Count == 0) return;
        const string gateEvent = "graham-seats-gate-catch";
        if (book.Book.EventRules.All(rule => rule.Id != gateEvent))
        {
            // The complete manuscript edition exercises missed deadlines and
            // their later consequences during the trip to the clinic.
            Check.That(book.Book.EventRules.Any(rule => rule.Id == "map-keane.laundry-deadline"),
                "the complete edition retains its delayed laundry event");
            await GeographyChecks.RunAsync();
            return;
        }
        using var stub = new ProviderStub();
        using var http = new HttpClient(stub);
        var (writer,menus) = ProviderStub.Services(http,false);
        var store = new MemoryStore();
        ReaderLibrary Reader() => new(catalog,store,new TestIdentity("reader-a",registered:true),writer,menus);
        var view = await Reader().StartAsync(book.Book.Id);
        async Task Follow(string text) => view = await Reader().CustomAsync(view.Id,view.Revision,text);
        await Follow("open-gate");
        await Follow("take-room");
        await Follow("ask Graham about the latch");
        await Follow("try-latch-yourself");
        await Follow("wait while Graham fetches the barrow");
        await Follow("leave the gate ajar");
        var atGate = view;
        var pending = (await store.GetAsync("reader-a",view.Id)).Save.State.Events.Single(e => e.RuleId == gateEvent);
        Check.That(pending.Outcome == EventOutcome.Pending && view.Choices.Any(c => c.Id == "latch-side-gate"),
            "leaving the side gate ajar schedules work and surfaces an opportunity known to Max");
        view = await Reader().GetAsync(view.Id);
        await Follow("wait for 3 minutes");
        var observed = view;
        await Follow("wait for 3 minutes");
        var after = (await store.GetAsync("reader-a",view.Id)).Save;
        Check.That(after.State.Events.Single(e => e.RuleId == gateEvent).Outcome == EventOutcome.Applied && after.State.Facts.Contains("side-gate-latched") &&
            observed.History[^1].Text.Contains("The catch was home") &&
            after.State.CharacterMemories.Single(m => m.CharacterId == "protagonist" && m.Topic == "the side gate").SubjectId == "protagonist",
            "Graham closes the gate once, and Max observes its position without learning who did it");
        var fork = await Reader().ForkAsync(view.Id,atGate.History[^1].Index);
        view = fork;
        await Follow("latch the gate");
        await Follow("wait for 4 minutes");
        var cancelled = (await store.GetAsync("reader-a",view.Id)).Save.State;
        Check.That(cancelled.Events.Single(e => e.RuleId == gateEvent).Outcome == EventOutcome.Cancelled && stub.Calls == 0 &&
            cancelled.CharacterMemories.All(m => m.Topic != "the side gate") &&
            (await Reader().GetAsync(observed.Id)).History[observed.History[^1].Index].Text == observed.History[^1].Text,
            "latching first cancels only the forked event; reload preserves the earlier journal text offline");
    }

    private static async Task ImportedRulesAsync()
    {
        const string opening = "Ada stood beside Lin and Jo. A plate of toast sat at the window. Lin held the blue ledger.";
        const string later = "Ada waited by the door. Lin had kept the old ledger.";
        const string extra = "Ada went to the window instead.";
        var first = new StudioEvidence("morning",opening);
        var second = new StudioEvidence("noon",later);
        var third = new StudioEvidence("afternoon",extra);
        var source = new ImportedBook("workroom.pdf","workroom-plans",3,[
            new(1,"Morning",[new("morning",1,1,opening)]), new(2,"Noon",[new("noon",2,2,later)]),
            new(3,"Afternoon",[new("afternoon",3,3,extra)])],[]);
        CastProfile Person(string id, string name) => new(id,name,[],name,"","",[first]);
        SceneChoice Choice(string label,string text,bool local = true) => new(label,text,"",null,null,"","") { Local = local };
        AdaptedScene SceneFor(string actor, string other, List<SceneChoice> choices) =>
            new(10,1,actor,"The window","Workroom",opening,[other,"jo"],[],[first],[],choices)
            {
                PlaceId = "workroom", EncounterId = "window", Containers = ["coat pocket"],
                StorageLimits = new() { ["coat pocket"] = 1 },
                Participants = [new(other,true,other == "lin" ? new("accept","lend",CautiousPassage:"Lin drew the ledger back.")
                    { RefuseWhen = ["lin-refuses"] } : null,[first]) { HearsSpeech = true, CanConverse = true },
                    new("jo",true,null,[first]) { HearsSpeech = true, CanConverse = true }],
                Possessions = [new("blue-ledger","blue ledger","lin",first)]
            };
        var ada = SceneFor("ada","lin",[
            Choice("Leave the first errand undone","Ada left without the first parcel."),
            Choice("Leave the second errand undone","The second parcel stayed in its wrapping."),
            Choice("Keep the promise","Ada brought Lin the parcel."),
            Choice("Ask Lin what happened","“Jo took the receipt,” Lin said.") with
                { Account = new("lin","the receipt","Jo took the receipt.","mistaken") { HeardBy = ["ada"] } },
            Choice("Study the edge of the receipt","The blue edge showed under the string.") with
                { Topic="receipt", Quiet=true },
            Choice("Follow the blue marks","They ran as far as the binding.") with { Topic="receipt", Quiet=true },
            Choice("Hold up the receipt","Ada held it towards the window.") with { Topic="receipt", Quiet=true },
            Choice("Compare the ledgers","Ada compared the two hands.") with
                { ArcChanges = [new("thread-ledger","compared","progress","morning") { KnownTo = ["ada"] }] },
            Choice("Set aside the inquiry","Ada put the matter by.") with
                { ArcChanges = [new("thread-receipt","set-aside","abandoned","morning")
                    { DependsOn = [new("thread-ledger","compared")], KnownTo = ["ada"] }] },
            Choice("Leave for the hall","Ada crossed to the door.",false)
                with { Object = new("blue-ledger","carried") { MinimumValue=2 } },
            Choice("Go back to the window without the ledger","Ada turned back to the window.",false)
                with { Object = new("blue-ledger","carried",Missing:true) { MinimumValue=2 }, TargetOrder = 30 }
        ]) with { Details = [new("prop","toast","Toast lay on the plate.","source",[first])] };
        var lin = SceneFor("lin","ada",[
            Choice("Check the receipt herself","Lin lifted the string. The receipt was still underneath.") with
                { Account = new("lin","the receipt","The receipt was under the string.","correction") { HeardBy = ["ada"] } },
            Choice("Finish sorting","Lin turned to the next packet.",false)
        ]);
        var end = new AdaptedScene(20,2,"ada","The hall","Workroom",later,[],[],[second],[],
            [Choice("Go home","Ada took her coat.",false)]) { PlaceId = "workroom" };
        var alternateEnd = new AdaptedScene(30,3,"ada","Another afternoon","Workroom",extra,[],[],[third],[],
            [Choice("Go home","Ada folded the curtain back.",false)]) { PlaceId = "workroom" };
        var draft = new StudioDraft(new("1911","A workroom",["Use the objects in the room."],[],[first]),
            [Person("ada","Ada"),Person("lin","Lin"),Person("jo","Jo")],[ada,lin,end,alternateEnd])
        {
            Facts = [new() { Id="lin-refuses",Kind="event",Label="Lin no longer lends her ledger.",KnownTo=["lin"],ReaderVisible=true },
                new() { Id="appointment-kept",Kind="event",Label="Lin made the appointment.",KnownTo=["lin"],ReaderVisible=true }],
            EventRules = [new("lin-refuses-ledger",new("role.ada.1","role.ada.1.choice.1"),"lin","role.lin.1","Keep the ledger safe after missed errands.")
            {
                Repetitions=2, Delay=2, AlsoTriggeredBy=[new("role.ada.1","role.ada.1.choice.2")],
                ResetBy=[new("role.ada.1","role.ada.1.choice.3")], Add=["lin-refuses"],
                Opportunity=new("role.ada.1","role.ada.1.choice.3")
            }, new("lin-appointment",null,"lin","role.lin.1","Keep the appointment at the workroom window.")
                { OnEntry=["role.ada.1"], AtMinute=3, Add=["appointment-kept"], Permanent=true }],
            PhysicalItems = [new("toast") { FreshFor=3,Stock=1,UseVerb="eat",UsePassage="The toast broke cleanly.",
                StalePassage="The toast was stale. Ada chewed it slowly." }, new("blue ledger") { Value=3 }],
            Threads = [
                new("ledger","technical","Ledger keeping",[new(1,"The old ledger is in use.",first),new(2,"Lin keeps the old ledger.",second)]),
                new("receipt","investigative","The receipt",[new(1,"The papers are at the window.",first),new(2,"The work has reached the door.",second)])
            ]
        };
        var directory = Directory.CreateTempSubdirectory("numa-story-development-");
        try
        {
            EditionCompiler.Write(directory.FullName,"workroom","1.0","Workroom","Author",draft,source,["ada","lin"]);
            var book = new BookCatalog(directory.FullName).Current("workroom");
            var start = PreviewNavigation.Open(book,book.StartReading("as-ada"));
            Task<SavedRun> Do(SavedRun run,string request) => PreviewNavigation.AdvanceAsync(book,run,null,request,()=>null);
            var clock = Stopwatch.StartNew();
            var prepared = await PreviewNavigation.AdvanceAsync(book,start,start.Moments[^1].Menu![0].Id,null,()=>null);
            var preparedTime = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            var pocketed = await Do(start,"put the toast in my pocket");
            var customTime = clock.Elapsed.TotalMilliseconds;
            Check.That(prepared.State.Revision == 1 && pocketed.State.PersonalItems.Single(i => i.Name == "toast").Container == "coat pocket",
                "a prepared choice and a plausible typed object action use the same turn path");
            var stale = await Do(pocketed,"wait 3 minutes");
            var ate = await Do(stale,"eat toast");
            var plan = await Do(start,"put the toast in my pocket, then eat it");
            var use = plan.Moments[^1].Sequence!.Next!;
            var consumed = await Do(plan,use);
            Check.That(use.Equals("Eat the toast",StringComparison.OrdinalIgnoreCase) &&
                consumed.State.PersonalItems.Single(i=>i.Name=="toast").Consumed &&
                !plan.State.PersonalItems.Single(i=>i.Name=="toast").Consumed,
                "the next step names and consumes the specific acquired item only after confirmation");
            Check.That(ate.Moments[^1].Text.Contains("stale") && ate.State.Progress.SequenceEqual(start.State.Progress) &&
                ate.State.PersonalItems.Single(i => i.Name=="toast").Consumed,
                "toast deteriorates and is consumed without moving any story arc");
            Check.That(start.State.Events.Single().Outcome == EventOutcome.Pending &&
                stale.State.Events.Single(e => e.RuleId == "lin-appointment") is { Outcome: EventOutcome.Applied, ResolvedMinute: 3 } &&
                !FactVisibility.ForPrompt(book.Book,book.Scene(stale.State.SceneId),stale.State).Any(f => f.Id == "appointment-kept"),
                "an independent appointment starts on entry and completes on story time without disclosing it to Ada");
            await Check.ThrowsAsync<InvalidOperationException>(() => Do(ate,"take a toast"),"scarce toast does not respawn in the workroom");

            var one = await Do(start,"Leave the first errand undone");
            var two = await Do(one,"Leave the second errand undone");
            var overdue = await Do(two,"wait 2 minutes");
            var refusal = await Do(overdue,"ask Lin to borrow the blue ledger");
            Check.That(refusal.Moments[^1].Text == "Lin drew the ledger back." &&
                overdue.State.Events.Single(e => e.Outcome == EventOutcome.Applied).ContributingRevisions!.SequenceEqual([1,2]),
                "two broken promises lead to an independently motivated refusal with attributable causes");
            var kept = await Do(await Do(two,"Keep the promise"),"wait 2 minutes");
            var lent = await Do(kept,"ask Lin to borrow the blue ledger");
            var returned = await Do(lent,"return the blue ledger to Lin");
            Check.That(lent.State.PersonalItems.Single(i => i.SourceId == "blue-ledger").LentBy == "lin" &&
                returned.State.PersonalItems.Single(i => i.SourceId == "blue-ledger") is { HolderId: "lin", LentBy: null } &&
                !StoryEngine.Available(book.Book,returned.State).Any(a => a.Label.StartsWith("Return the blue ledger",StringComparison.Ordinal)),
                "keeping the promise averts refusal and the ledger loan can be returned once");
            var originalPath = await Do(lent,"Leave for the hall");
            var alternatePath = await Do(refusal,"Go back to the window without the ledger");
            Check.That(book.Scene(originalPath.State.SceneId).Title == "The hall" &&
                book.Scene(alternatePath.State.SceneId).Title == "Another afternoon",
                "an unavailable object permits an independent route while the earlier branch keeps the original event");

            var mistaken = await Do(start,"Ask Lin what happened");
            var shared = await Do(mistaken,"Tell Jo about the receipt");
            var linView = PovChoices.InSection(book.Book, book.Scene(shared.State.SceneId))
                .Single(role => role.Person.Id == "lin").Action;
            var alternate = await PreviewNavigation.AdvanceAsync(book, shared, linView.Id, null, () => null);
            var corrected = await Do(alternate,"Check the receipt herself");
            var reloaded = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(corrected))!;
            var memory = reloaded.State.CharacterMemories;
            Check.That(memory.Last(m => m.CharacterId=="ada" && m.Topic=="the receipt").Item == "The receipt was under the string." &&
                memory.Last(m => m.CharacterId=="jo" && m.Topic=="the receipt") is { ReportedBy: "ada", Item: "Jo took the receipt." },
                "an inaccurate report and a correction survive viewpoint changes and reload without spreading to an absent hearer");

            var noDependency = await Do(start,"Set aside the inquiry");
            var compared = await Do(start,"Compare the ledgers");
            var closed = await Do(compared,"Set aside the inquiry");
            Check.That(noDependency.State.Progress.Count == start.State.Progress.Count &&
                compared.State.Progress[^1].Change.ArcId == "thread-ledger" &&
                closed.State.Progress[^1].Change is { ArcId: "thread-receipt", Status: "abandoned", DependsOn.Count: 1 },
                "independent arcs change together only through a recorded dependency");
            var followed = await Do(await Do(start,"Study the edge of the receipt"),"Follow the blue marks");
            Check.That(followed.Moments[^1].Menu is { Count: <= 4 } menu &&
                menu.Any(c => c.Label == "Hold up the receipt") && menu.Any(c => c.Label == "Go back to the window without the ledger"),
                "following a topic surfaces an eligible local action and keeps a way forward");
            Console.WriteLine($"Story plan offline sample: prepared {preparedTime:F2} ms, custom {customTime:F2} ms, " +
                $"0 provider calls, {JsonSerializer.SerializeToUtf8Bytes(refusal).Length:N0} bytes after four committed turns.");
        }
        finally { directory.Delete(true); }
    }

    private static async Task BrushAsync(BookCatalog catalog)
    {
        if (!catalog.Latest.Any(b => b.Book.Id == "tom-sawyer")) return;
        var book = catalog.Current("tom-sawyer");
        var bargain = book.Book.Scenes.Single(s => s.Title == "A price for the brush");
        var state = book.StartReading("as-" + bargain.ViewpointId);
        while (state.SceneId != bargain.Id)
            state = StoryEngine.Apply(book.Book,state,StoryEngine.Available(book.Book,state).First(a => a.To == bargain.Id).Id);
        var traded = StoryEngine.Available(book.Book,state).Single(a => a.Exchange is not null);
        var preview = await PreviewNavigation.AdvanceAsync(book,PreviewNavigation.Open(book,state),null,"put the brush on the barrel",()=>null);
        Check.That(StoryEngine.Available(book.Book,preview.State).All(a => a.Id != traded.Id) && preview.State.SceneId == bargain.Id,
            "setting down the brush blocks Twain's bargain without moving the plot");
        var recovered = await PreviewNavigation.AdvanceAsync(book,preview,null,"pick up the brush from the barrel",()=>null);
        Check.That(StoryEngine.Available(book.Book,recovered.State).Any(a => a.Id == traded.Id),"recovering the same brush restores the bargain");
    }

    private static void WarAndPeace(BookCatalog catalog)
    {
        if (!catalog.Latest.Any(b => b.Book.Id == "war-and-peace")) return;
        var book = catalog.Current("war-and-peace");
        var start = book.StartReading("as-source-narrator");
        var roles = PovChoices.InSection(book.Book,book.Scene(start.SceneId)).Take(2).ToArray();
        while (roles.Length < 2 && !book.Scene(start.SceneId).Ending)
        {
            var forward = StoryEngine.Available(book.Book,start).First(a => a.To is { } to &&
                book.Scene(to).ViewpointId == "source-narrator" && to != start.SceneId);
            start = StoryEngine.Apply(book.Book,start,forward.Id);
            roles = PovChoices.InSection(book.Book,book.Scene(start.SceneId)).Take(2).ToArray();
        }
        Check.That(roles.Length == 2 && roles.Select(r =>
        {
            var state = StoryEngine.Apply(book.Book,start,r.Action.Id);
            return book.Scene(state.SceneId).ViewpointId;
        }).Distinct().Count() == 2, "the current War and Peace edition keeps multiple local viewpoints available");
    }
}
