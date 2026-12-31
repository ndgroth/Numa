using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class Planning22Checks
{
    internal static async Task RunAsync()
    {
        await Workers();
        await Reader();
        Console.WriteLine("Passed autonomous work, competing appointments, visible progress and repair of interrupted plans.");
    }

    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static async Task<SavedRun> Play(PublishedBook book,SavedRun? saved,params string[] steps)
    {
        var run=saved ?? PreviewNavigation.Open(book,book.StartReading(null));
        foreach (var step in steps)
            run=await PreviewNavigation.AdvanceAsync(book,run,null,step,()=>null);
        return run;
    }

    private static PublishedBook Edition(StoryPackage package) =>
        new(package.Book,package.Guide,"check",new Dictionary<string,string>());

    private static BookEdition Fixture(string conflict="",int format=22)
    {
        const string quote="The register is open.";
        StoryEventRule Job(string id,string plan,int delay,int value,PlanSchedule schedule) =>
            new(id,null,"clerk","desk","Settle a private account.")
            {
                PlanId=plan,OnEntry=["desk"],Evidence=quote,Delay=delay,
                Forecast=new([new("service",1,value)]) { Schedule=schedule },
                Add=id=="sort" ? ["sorted"] : [],
                Discoveries=id=="sort" ? [new("desk","The papers are in order.")] : []
            };
        var work=new PlanSchedule(10)
        {
            Execution=new() { Interruptible=true,VisibleStart="Ren opens a folder.",VisibleProgress="Ren sorts the papers." }
        };
        var jobs=new List<StoryEventRule> { Job("sort","shift",2,4,work),Job("copy","shift",2,1,work) };
        if (conflict=="interrupt")
            jobs.Add(new("urgent",null,"clerk","desk","Answer the bell.")
                { OnEntry=["desk"],Delay=6,Appointment=new(3,"interrupt"),Evidence=quote });
        if (conflict is "delegate" or "delay")
        {
            var schedule=new PlanSchedule(2) { Execution=new() { GraceMinutes=8,DelegateId=conflict=="delegate" ? "porter" : null } };
            jobs.AddRange([Job("stamp","mail",6,4,schedule),Job("seal","mail",6,1,schedule)]);
        }
        return new()
        {
            Id="sorting",FormatVersion=format,Edition="1.0",Title="Planner",Description="A small test",Author="Writer",
            StartScene="desk",Cover="cover.png",IncidentalPolicy=new(),EventRules=jobs,
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Facts=[new() { Id="sorted",Label="The papers are in order.",Kind="event",ReaderVisible=true }],
            Scenes=[new()
            {
                Id="desk",Title="Desk",Location="Station",ViewpointName="Tay",
                Passage=quote+" The letter is on the desk.",
                People=[new() { Id="clerk",Name="Ren" },new() { Id="porter",Name="Joe" }],
                Actions=[new() { Id="check",Label="Check the platform",Passage="I check the platform.",To="platform" },
                    new() { Id="write",Label="Write a letter",Passage="I finish the letter.",Minutes=8,
                        Timing=new("I pause.") { Activity="working" } }]
            },new() { Id="platform",Title="Platform",Location="Track",ViewpointName="Tay",Passage="A train passes.",
                Actions=[new() { Id="back",Label="Return to the desk",Passage="I go back.",To="desk" }] }]
        };
    }

    private static async Task Workers()
    {
        Check.Throws<BookValidationException>(Fixture(format:21).Validate,"Independent work requires format 22.");
        foreach (var conflict in new[] {"","interrupt","delegate","delay"})
        {
            var book=Edition(StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(Fixture(conflict),JsonSerializerOptions.Web),
                """{"entries":[]}"""u8.ToArray()));
            var started=await Play(book,null,"wait 2 minutes");
            Check.That(started.Moments[^1].Text.Contains("Ren opens a folder."),"The local start has an authored observation.");
            var busy=Reload(await Play(book,started,"wait 4 minutes"));
            var progress=CharacterSchedules.Work(book.Book,busy.State,"clerk");
            Check.That(progress is { Worked:4,Remaining:6,Start:2 } && !busy.State.Facts.Contains("sorted") &&
                !CharacterSchedules.CanRespond(book.Book,busy.State,"clerk",6),"The worker remains busy without early facts.");
            if (conflict=="interrupt")
                Check.That(progress is { Phase:"paused",Due:15 } &&
                    CharacterSchedules.Work(book.Book,(await Play(book,busy,"wait 4 minutes")).State,"clerk")?.Worked==5,
                    "An urgent three-minute appointment delays completion without losing four minutes of credit.");
            else Check.That(progress is { Phase:"working",Due:12 } && busy.Moments[^1].Text.Contains("Ren sorts the papers."),
                "Work is visible only during the productive phase.");
            if (conflict=="delegate") Check.That(CharacterSchedules.Work(book.Book,busy.State,"porter")?.RuleId=="stamp",
                "The second job can go to a free delegate.");
            if (conflict=="delay") Check.That(busy.State.Events.Single(e=>e.RuleId=="stamp").Bookings![^1].Status=="postponed",
                "A second job can wait for the busy worker.");
            var away=await Play(book,busy,"Check the platform","wait 12 minutes");
            Check.That(away.State.Events.Count(e=>e.RuleId=="sort" && e.Outcome==EventOutcome.Applied &&
                e.ResolvedMinute==progress!.Due)==1 && away.State.Facts.Contains("sorted") &&
                !away.Moments[^1].Text.Contains("papers") && StoryEvents.AtRevision(away.State,busy.State.Revision)
                    .Single(e=>e.RuleId=="sort").Outcome==EventOutcome.Pending,"Offstage completion is exact, private and forkable.");
            if (conflict=="delay") Check.That(away.State.Events.Single(e=>e.RuleId=="stamp").ResolvedMinute==14,
                "The postponed job begins only after the first finishes.");
        }
    }

    private static async Task Reader()
    {
        using var provider=new ProviderStub();
        using var client=new HttpClient(provider);
        var (writer,menu)=ProviderStub.Services(client,false);
        var root=Directory.CreateTempSubdirectory("numa-plan-");
        try
        {
            var folder=root.CreateSubdirectory("sorting");
            var assets=folder.CreateSubdirectory("assets");
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,"cover.png"));
            await File.WriteAllBytesAsync(Path.Combine(folder.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(Fixture(),JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName,"world.json"),"""{"entries":[]}""");
            var reader=new ReaderLibrary(new BookCatalog(root.FullName),new MemoryStore(),new TestIdentity("reader-a"),writer,menu);
            var first=await reader.StartAsync("sorting");
            var stopped=await reader.CustomAsync(first.Id,0,"Write a letter for 2 minutes then Check the platform");
            var saved=await reader.GetAsync(first.Id);
            var resumed=await reader.CustomAsync(first.Id,saved.Revision,saved.Sequence!.Next!);
            Check.That(stopped.Minute==2 && resumed.Minute==8 && resumed.Sequence?.Next=="Check the platform" &&
                provider.Calls==0,"The ordinary offline reader can resume a saved plan without committing its next step.");
        }
        finally { root.Delete(true); }
    }
}
