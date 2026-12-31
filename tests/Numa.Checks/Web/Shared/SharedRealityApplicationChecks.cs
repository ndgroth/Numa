using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SharedRealityApplicationChecks
{
    private const string Fact="private-stamp", Hidden="private-code";
    private const string First="A green stamp appears on your permit.";
    private const string Second="The signal above your platform changes.";
    private const string Vacant="A slip falls into your dispatch tray.";
    private const string Release="The gatekeeper collects your permit.";

    internal static PublishedBook Edition(int version)
    {
        string[] roles=version==1 ? ["clerk","pilot"] : ["clerk","pilot","runner"];
        var book=new BookEdition { Id="station", Edition="1.0",
            Characters=roles.Select(id=>new StoryCharacter { Id=id, Name=id }).ToList() };
        SharedSection End(string title) => new(title,
            roles.Select(name=>new RolePassage([$"{title} for {name}."],[])).ToArray(),[]);
        var gate=new SharedSection("Gate",[
            new(["The clerk has a pen."],["Sign","Decline"]),
            new(["The pilot checks the platform."],["Proceed","Stop"]),
            new(["The runner approaches."],["Go","Wait"]) { UnclaimedChoice=1 }
        ],[])
        {
            DurationMinutes=version==3 ? 4 : null,
            Rules=[new(1) { Choices=[new(0,0),new(1,0),new(2,1)], Add=[Fact,Hidden],
                Observations=version==3 ? [new(0,Fact,First),new(1,Fact,Second),new(2,Fact,Vacant)] : null },
                new(1)]
        };
        var departure=new SharedSection("Departure",[
            new(["The clerk faces the gate."],["Open","Stay"]),
            new(["The pilot waits."],["Board","Leave"]),
            new(["The runner watches."],[])
        ],[])
        {
            DurationMinutes=version==3 ? 7 : null,
            Rules=[new(2) { Requires=[Fact], Choices=[new(0,0),new(1,0)], Remove=[Fact],
                Observations=version==3 ? [new(0,Fact,Release)] : null },new(3)]
        };
        var story=version==1
            ? new PairedStory(1,"Station","Fixture",roles,[
                new("Gate",gate.Views[..2],[[1,2],[2,1]]),End("Across"),End("Waiting")])
            : new PairedStory(version,"Station","Fixture",roles,[gate,departure,End("Across"),End("Waiting")])
                { GroupFacts=[Fact,Hidden] };
        story.Validate(book);
        return new(book,new WorldGuide(),new string('D',64),new Dictionary<string,string>())
            { Metadata=new() { PairedStories=[story] } };
    }

    private static SharedReading Reload(SharedReading state) =>
        JsonSerializer.Deserialize<SharedReading>(JsonSerializer.SerializeToUtf8Bytes(state,JsonSerializerOptions.Web),
            JsonSerializerOptions.Web)!;

    internal sealed class Room(PublishedBook edition,bool sync)
    {
        internal readonly PairedStory Story=edition.SharedStories.Single();
        internal SharedRoom Start() => new(Guid.NewGuid(),edition.Book.Id,edition.Book.Edition,Story.Fingerprint,0,
            false,sync,0,SharedReading.Start(Story,sync),Story.Version==1 ? [] : [2],true,false);

        internal SharedView View(SharedRoom room,int seat) =>
            SharedLibrary.CurrentView(room with { Seat=seat,Host=seat==0 },
                new(room.BookId,"Station",room.Edition,Story.Title,Story.Roles,"",Story.Fingerprint,Story.Roles,
                    Story.JointDecisions),Story,null);

        internal async Task<SharedRoom> Submit(SharedRoom room,int seat,SharedCommand command,SharedRoom? concurrent=null)
        {
            var result=room;
            await SharedLibrary.SubmitAsync(room with { Seat=seat },Story,command,
                () => Task.FromResult((concurrent ?? room) with { Seat=seat }),
                (prior,next,finished) =>
                {
                    if (concurrent != null && prior.Revision == room.Revision) return Task.FromResult(false);
                    result=prior with { State=Reload(next), Revision=prior.Revision+1, Finished=finished };
                    return Task.FromResult(true);
                },default);
            return result;
        }

        internal Task<SharedRoom> Pick(SharedRoom room,int seat) =>
            Submit(room,seat,View(room,seat).Command(SharedMove.Choose,0));
    }

    internal static async Task RunAsync()
    {
        foreach (bool sync in new[] { false,true }) await JointAsync(sync);
        foreach (int version in new[] { 1,2 })
        {
            var host=new Room(Edition(version),false);
            var ready=await host.Pick(host.Start(),0);
            var next=await host.Pick(ready,1);
            var view=host.View(next,0);
            Check.That(ready.State!.Journal.Length==0 && view is
                { Section:1, StoryMinute:null, Observations.Count:0, History:[{Choice:"Sign"}] } &&
                next.State!.Journal.Single().Outcome==null,
                "A legacy shared reading gained a v3 clock or changed the readiness protocol.");
        }
    }

    private static async Task JointAsync(bool sync)
    {
        var edition=Edition(3);
        var host=new Room(edition,sync);
        var start=host.Start();
        var choose=host.View(start,0).Command(SharedMove.Choose,0);
        var talk=await host.Submit(start,0,new(SharedMove.Message,0,0,Text:"Keep the ticket.",
            InCharacter:true,MessageId:Guid.NewGuid()));
        var joined=talk with {OpenSeats=[]};
        Check.That(host.View(joined,1).Lines.Length==1 && host.View(joined,2).Lines.Length==0,
            "A reader joining a previously vacant role inherited private dialogue.");
        await Check.ThrowsAsync<KeyNotFoundException>(() => host.Submit(start with { Waiting=true },0,choose),
            "A reader supplied a vote while waiting for the group.");
        // A second reader claims a role while the first submission is in
        // flight. The tentative solo resolution must not survive the retry.
        var solo=start with { OpenSeats=[1,2] };
        var pending=await host.Submit(solo,0,choose,start with { Revision=1 });
        Check.That(pending.Revision==2 && pending.State is { Section:0, Journal.Length:0, Minute:0, Facts:null } &&
            host.View(pending,0) is { Me.Ready:true, StoryMinute:0, Observations.Count:0 } &&
            host.View(pending,1).Others.Single().Ready,"A late claim failed to block an automatic vote or leaked a result.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>host.Submit(pending,0,choose),
            "An old readiness version cast a second vote.");
        var arrived=await host.Pick(pending,1);
        var state=arrived.State!;
        var clerk=host.View(arrived,0);
        var pilot=host.View(arrived,1);
        Check.That(state.Journal is [{ Outcome:{ Minute:4, Participants:[0,1] }, UnclaimedSeats:[2] }] &&
            state.Facts!.Contains(Hidden) && clerk is { StoryMinute:4, Observations:[{ Section:0,Minute:4,Text:First }] } &&
            pilot.Observations is [{ Text:Second }] && !JsonSerializer.Serialize(clerk).Contains(Second) &&
            !JsonSerializer.Serialize(pilot).Contains(First) && !JsonSerializer.Serialize(clerk).Contains(Hidden) &&
            !JsonSerializer.Serialize(clerk).Contains(Fact),"Shared time, private facts or individual observations crossed seats.");

        var late=arrived with { OpenSeats=[], Revision=arrived.Revision+1 };
        Check.That(host.View(late,2) is { Observations.Count:0, History:[{Choice:null}] },
            "A late reader inherited a private receipt or took credit for an automatic action.");
        var moved=late with { State=Reload(state.SwitchRole(host.Story,0,2,arrived.OpenSeats)) };
        Check.That(host.View(moved,2) is { Observations.Count:0, History:[{Choice:"Sign"}] } &&
            host.View(moved,0) is { Observations.Count:0, History:[{Choice:null}] } &&
            host.View(moved,1).Observations is [{Text:Second}],
            "An observation followed the previous occupant or was inherited by a replacement.");

        var waiting=await host.Pick(arrived,0);
        using var preparation=new SharedChapterPreparation();
        SharedChapterOpening? Observe(SharedRoom row) => preparation.Observe("clerk",row.Id,row.Revision,0,
            row.OpenSeats,edition,host.Story,row.State!,default);
        Check.That(Observe(waiting)==null,"A pending decision disclosed a possible opening.");
        await preparation.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Check.That(Observe(waiting)==null && host.View(waiting,0).StoryMinute==4,
            "Background layout advanced the shared clock.");
        var final=await host.Pick(waiting,1);
        var view=host.View(final,0);
        var opening=Observe(final);
        Check.That(view is { Ending:true, Section:2, StoryMinute:11, Observations:[{Text:First},{Minute:11,Text:Release}] } &&
            host.View(final,1).Observations is [{Text:Second}] && final.State!.Facts is [Hidden] &&
            opening?.ForPage(view.Passage) != null && opening.ForPage(host.View(final,1).Passage)==null &&
            opening.ForPage(host.Story.Sections[3].Views[0].Pages[0])==null,
            "Preparation lost a confirmed v3 opening or exposed another role or an unchosen route.");
        var saved=final.State!;
        foreach (var index in new[] { 0,1 })
        {
            var history=saved.Journal.ToArray();
            var receipt=history[index].Outcome!;
            history[index]=history[index] with { Outcome=receipt with { Minute=receipt.Minute+1 } };
            var stale=final with { State=saved with { Journal=history } };
            Check.Throws<InvalidOperationException>(()=>host.View(stale,0),
                "A mismatched world receipt supplied a clock to the shared view.");
            Check.That(Observe(waiting)==null,"Another section leaked before a confirmed transition.");
            await preparation.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            Check.That(Observe(stale)==null,"A corrupted time receipt released a prepared opening.");
        }
        var replacement=await host.Pick(await host.Pick(moved,0),1);
        Check.That(host.View(replacement,0).Observations is [{Section:1,Text:Release}] &&
            host.View(replacement,2).Observations.Count==0,
            "The replacement lost a current observation or gained the previous reader's private history.");
    }
}
