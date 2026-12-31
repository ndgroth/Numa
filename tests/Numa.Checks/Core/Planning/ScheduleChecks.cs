using Numa.Core;
using Numa.BookStudio;
using System.Text.Json;

namespace Numa.Checks;

internal static class ScheduleChecks
{
    private const string Evidence = "Lee works the ferry desk. Kai can cover a shift.";
    private const string Filed = "The ticket is stamped.";

    internal static Task RunAsync()
    {
        Validate();
        Timetable();
        Conflicts();
        Calls();
        Studio();
        Console.WriteLine("Passed daily schedules, travel, delayed appointments, interruptions, delegation and private availability.");
        return Task.CompletedTask;
    }

    private static BookEdition Fixture(int format = 17, IReadOnlyList<DailyActivity>? day = null)
    {
        return new BookEdition
        {
            FormatVersion = format, Id = "schedule", Edition = "1.0", Title = "The ferry",
            Description = "A work rota.", Author = "Writer", Cover = "cover.png",
            StartScene = "counter", IncidentalPolicy = new(),
            NarrativeStyle = new() { Perspective = "First person", Tense = "Present", Tone = "Quiet" },
            Calendar = new() { MinutesPerDay = 60, Schedules = [new("lee", day ?? [
                new(0,5,"counter","work",Evidence) { Interruptible = true },
                new(7,3,"counter","travel",Evidence) { To = "cabin" },
                new(10,8,"cabin","sleep","The cabin is quiet."),
                new(20,3,"cabin","travel","The cabin is quiet.") { To = "counter" }
            ])] },
            Scenes = [
                new()
                {
                    Id="counter", Location="Wharf", Title="The desk", ViewpointName="Jo", Passage=Evidence,
                    People=[
                        new() { Id="lee", Name="Lee", CanConverse=true, SubjectName="Jo", ObservesActions=true },
                        new() { Id="kai", Name="Kai", CanConverse=true, SubjectName="Jo", ObservesActions=true }
                    ],
                    Actions=[
                        new() { Id="ask", Label="Ask Lee for a ticket", Passage="Lee looks up." },
                        new() { Id="pause", Label="Stay by the desk", Passage="The line is still." },
                        new() { Id="cross", Label="Visit the cabin", Passage="I walk down the steps.", To="cabin" }
                    ]
                },
                new()
                {
                    Id="cabin", Location="Cabin", Title="Below deck", ViewpointName="Jo", Passage="The cabin is quiet.",
                    People=[new() { Id="lee", Name="Lee", CanConverse=true, SubjectName="Jo" }],
                    Actions=[new() { Id="back", Label="Climb the steps", Passage="The steps are steep.", To="counter" }]
                }
            ]
        };
    }

    private static StoryEventRule Work(string id, int delay, Appointment task) =>
        new(id, null, "lee", "counter", "Finish the shift.")
        {
            Evidence = Evidence, Appointment=task, OnEntry=["counter"], Delay=delay,
            Discoveries=[new("counter", Filed)]
        };

    private static void Validate()
    {
        Check.Throws<BookValidationException>(Fixture(16).Validate, "schedules require format 17");
        Check.Throws<BookValidationException>(Fixture(day:[
            new(1,8,"counter","work",Evidence), new(5,2,"counter","work",Evidence)]).Validate,
            "two activities cannot overlap");
        Check.Throws<BookValidationException>(Fixture(day:[
            new(1,2,"counter","work",Evidence), new(8,3,"cabin","sleep","The cabin is quiet.")]).Validate,
            "every change of place requires travel");
        var bad = Fixture();
        bad.EventRules.Add(Work("shift",0,new(1,"delegate") { DelegateId="stranger" }));
        Check.Throws<BookValidationException>(bad.Validate, "a delegate must be at the site");
        var closed = Fixture();
        closed.Scenes[0].Actions.RemoveAll(a => a.Id != "ask");
        Check.Throws<BookValidationException>(closed.Validate, "an absent contact cannot strand a scene");
    }

    private static Reading Wait(BookEdition book,Reading state,int minutes) =>
        PhysicalItems.Wait(book,state,$"wait {minutes} minutes")!.Value.State;

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static void Timetable()
    {
        var book = Fixture();
        var initial = StoryEngine.Start(book);
        bool Contact(string place,Reading state) => CharacterDialogue.Partners(book.FindScene(place)!.At(state))
            .Any(p => p.Id == "lee");
        var free = Wait(book,initial,5);
        var transit = Wait(book,free,2);
        var sleeping = Wait(book,transit,3);
        var cabin = Wait(book,sleeping,8);
        var nextDay = Wait(book,cabin,42);
        Check.That(!Contact("counter",initial) && Contact("counter",free) && !Contact("cabin",free) &&
            !Contact("counter",transit) && !Contact("cabin",transit) && !Contact("cabin",sleeping) &&
            !Contact("counter",cabin) && Contact("cabin",cabin) && !Contact("counter",nextDay),
            "work, travel, sleep, available locations and the next day share one clock");
        Check.That(CharacterSchedules.NextResponsive(book,initial,"lee",7)==18 &&
            !CharacterSchedules.CanRespond(book,initial,"lee",61) &&
            CharacterSchedules.CanRespond(book,initial,"lee",65) &&
            CharacterSchedules.CanRespond(book,initial,"kai",61) &&
            StoryEngine.ResolveCustom(book,initial,"Ask Lee for a ticket")==null &&
            StoryEngine.ResolveCustom(book,free,"Ask Lee for a ticket")=="ask",
            "contact availability and physical encounters use the current itinerary");
        var overnight = Fixture(day:[new(56,9,"counter","sleep",Evidence)]);
        var atMidnight = StoryEngine.Start(overnight);
        Check.That(CharacterSchedules.NextResponsive(overnight,atMidnight,"lee",59)==65 &&
            CharacterSchedules.NextResponsive(overnight,atMidnight,"lee",0)==5,
            "an overnight shift spans midnight");
    }

    private static void Conflicts()
    {
        var book = Fixture();
        book.EventRules.Add(Work("file",3,new(1,"postpone") { GraceMinutes=3 }));
        var start = StoryEngine.Start(book);
        var delayed = Reload(Wait(book,start,3));
        var active = Wait(book,delayed,2);
        var finished = Wait(book,active,1);
        var direct = Wait(book,start,6);
        Check.That(delayed.Events.Single() is { Outcome:EventOutcome.Pending, DueMinute:5 } &&
            !CharacterSchedules.CanRespond(book,active,"lee",5) && CharacterSchedules.NextResponsive(book,active,"lee",5)==6 &&
            finished.Events.Single() is { Outcome:EventOutcome.Applied, ResolvedMinute:6 } &&
            direct.Events.Single().ResolvedMinute==6 &&
            finished.CharacterMemories.Count(m => m.Item==Filed && m.CharacterId=="protagonist")==1 &&
            active.CharacterMemories.All(m => m.Item!=Filed) &&
            StoryEvents.AtRevision(finished,0).Single() is { DueMinute:3, Bookings:null } &&
            StoryEvents.AtRevision(finished,delayed.Revision).Single() is { DueMinute:5,Outcome:EventOutcome.Pending },
            "deferred, active and completed tasks restore precisely across waits and forks");
        var missed = Fixture();
        missed.EventRules.Add(Work("file",2,new(3,"postpone") { GraceMinutes=5 }));
        Check.That(Wait(missed,StoryEngine.Start(missed),7).Events.Single() is
            { Outcome:EventOutcome.Cancelled, Bookings:[{Status:"missed"}] },
            "a two-minute gap cannot accommodate a three-minute task");
        var substitute = Fixture();
        substitute.EventRules.Add(Work("filing",2,new(1,"delegate") { DelegateId="kai" }));
        var delegated = Wait(substitute,StoryEngine.Start(substitute),4);
        Check.That(delegated.Events.Single().Bookings is [{Status:"delegated",ActorId:"kai"}] &&
            delegated.CharacterMemories.Any(m=>m.CharacterId=="kai" && m.Item==Filed) &&
            !delegated.CharacterMemories.Any(m=>m.CharacterId=="lee" && m.Item==Filed),
            "the authorised substitute alone carries out the task");
        var interrupted = Fixture(day:[new(0,60,"counter","free",Evidence)]);
        interrupted.EventRules.Add(Work("long",1,new(6) { Interruptible=true }));
        interrupted.EventRules.Add(Work("urgent",2,new(2,"interrupt")));
        var done = Wait(interrupted,StoryEngine.Start(interrupted),8);
        Check.That(done.Events[0] is { Outcome:EventOutcome.Cancelled,ResolvedMinute:2 } &&
            done.Events[1] is { Outcome:EventOutcome.Applied,ResolvedMinute:4 } &&
            !done.CharacterMemories.Any(m=>m.EventId=="long"), "interruption cancels displaced effects permanently");
    }

    private static void Calls()
    {
        var book = Fixture(day:[new(0,60,"counter","free",Evidence)]);
        book.Characters.Add(new() { Id="lee", Name="Lee" });
        book.EventRules.Add(Work("filing",1,new(4)));
        book.Scenes[0].Actions.Add(new StoryAction
        {
            Id="ring", Label="Call Lee", Passage="I call Lee. Please hold the ticket.",
            WitnessSummary="used the telephone",
            Message=new("ticket-call","send","I call Lee.") { Channel="phone", RecipientId="lee",
                Topic="The ticket", Text="Please hold the ticket.", Delay=2 }
        });
        var initial = StoryEngine.Start(book);
        var outgoing = StoryEngine.Apply(book,initial,"ring");
        var soon = Wait(book,outgoing,1);
        var missed = Wait(book,outgoing,6);
        var split = Wait(book,Reload(soon),5);
        var oneMinute = Wait(book,initial,1);
        var attempt = StoryEngine.Apply(book,oneMinute,"ring");
        var late = Wait(book,initial,5);
        var delivered = Wait(book,StoryEngine.Apply(book,late,"ring"),2);
        Check.That(StoryEngine.ResolveCustom(book,oneMinute,"Call Lee")=="ring" &&
            CharacterDialogue.Partners(book.Scenes[0].At(oneMinute)).All(p=>p.Id!="lee") &&
            !attempt.CharacterMemories.Any(m=>m.CharacterId=="lee" && m.Item=="used the telephone") &&
            Correspondence.Status(soon,"ticket-call","protagonist")=="sent" &&
            Correspondence.Status(missed,"ticket-call","protagonist")=="missed" &&
            Correspondence.Status(split,"ticket-call","protagonist")=="missed" &&
            Correspondence.Status(delivered,"ticket-call","protagonist")=="delivered",
            "a remote call can be attempted during a job, and delivery uses the exact recipient schedule at the ring");
    }

    private static void Studio()
    {
        var source = new ImportedBook("Ferry.pdf","ferry",1,[new(1,"Desk",[new("opening",1,1,Evidence)])],[]);
        var citation = new StudioEvidence("opening",Evidence);
        var scene = new AdaptedScene(1,1,"jo","Desk","Wharf",Evidence,["lee"],[],[citation],[],
            [new("Watch the water","The tide turns.","",null,null,"","")]);
        var draft = new StudioDraft(new("A summer","Wharf",["Follow the tide."],[],[citation]),
            [new("jo","Jo",[],"A traveller.","","",[citation]),new("lee","Lee",[],"A clerk.","","",[citation])],[scene])
        {
            Calendar = new() { Schedules=[new("lee",[new(0,5,"role.jo.1","work",Evidence)])] }
        };
        var temp = Directory.CreateTempSubdirectory("numa-daily-");
        try
        {
            var directory = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"ferry","1.0","The wharf","Writer",draft,source,["jo"]);
            var package=StoryPackage.Load(directory);
            var opening=package.StartReading("as-jo");
            Check.That(package.Book.FormatVersion==17 && !CharacterSchedules.CanRespond(package.Book,opening,"lee",1) &&
                CharacterSchedules.CanRespond(package.Book,opening,"lee",5), "Studio publishes the same validated itinerary");
        }
        finally { temp.Delete(true); }
    }
}
