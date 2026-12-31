using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SharedCoordinationChecks
{
    private const string Secret="Wait for the blue envelope.";
    private static SharedReading Reload(SharedReading state)=>JsonSerializer.Deserialize<SharedReading>(
        JsonSerializer.SerializeToUtf8Bytes(state,JsonSerializerOptions.Web),JsonSerializerOptions.Web)!;

    private sealed class Session(PairedStory story,bool sync,int[] open)
    {
        internal SharedRoom Room=new(Guid.NewGuid(),"station","1.0",story.Fingerprint,0,false,sync,0,
            SharedReading.Start(story,sync),open,true,false);
        internal readonly SharedBook Card=new("station","Station","1.0",story.Title,story.Roles,"",story.Fingerprint,
            story.Roles,story.JointDecisions);
        internal SharedView View(int seat)=>SharedLibrary.CurrentView(Room with {Seat=seat},Card,story,null);
        internal SharedCommand Command(int seat,SharedMove move,int? choice=null)=>View(seat).Command(move,choice);
        internal async Task Move(int seat,SharedCommand command,SharedRoom? retry=null)
        {
            var before=Room;
            await SharedLibrary.SubmitAsync(before with {Seat=seat},story,command,
                ()=>Task.FromResult((retry ?? Room) with {Seat=seat}),(old,after,finished)=>
                {
                    if (retry!=null && old.Revision==before.Revision) return Task.FromResult(false);
                    Room=old with {State=Reload(after),Revision=old.Revision+1,Finished=finished};
                    return Task.FromResult(true);
                },default);
        }
    }

    internal static async Task RunAsync()
    {
        foreach (var version in new[]{1,2,3}) await Delegation(version);
        await Pace();
        Console.WriteLine("Passed single-move delegation, absence and revocation, private goals, independent pace and mutual review.");
    }

    private static async Task Delegation(int version)
    {
        var book=SharedRealityApplicationChecks.Edition(version);
        var story=book.SharedStories.Single();
        var room=new Session(story,false,version==1 ? [] : [2]);
        var initial=room.Room.State!;
        Check.That(!JsonSerializer.Serialize(initial,JsonSerializerOptions.Web).Contains("preferences"),
            "Legacy saves acquired a new mandatory record.");
        await room.Move(0,room.Command(0,SharedMove.SetObjective) with {Text=Secret});
        var goal=room.Room;
        var permission=Guid.NewGuid();
        var grant=room.Command(0,SharedMove.GrantMove,0) with
            {OtherSeat=1,OtherVersion=room.View(1).SeatVersion,GrantId=permission};
        await room.Move(0,grant);
        var authorized=room.Room;
        var peer=room.View(1);
        var privateView=JsonSerializer.Serialize(peer);
        Check.That(room.View(0).Coordination is {Objective:Secret,DelegateSeat:1,Choice:0} &&
            peer.Coordination is {Objective:null,Choice:null,Invitations.Count:1} &&
            !privateView.Contains(Secret) && !privateView.Contains("Sign") && !privateView.Contains("Decline"),
            "A delegation disclosed its owner's private information.");
        var use=room.Command(1,SharedMove.UseGrant) with
            {OtherSeat=0,OtherVersion=room.View(0).SeatVersion,GrantId=permission};
        await Check.ThrowsAsync<InvalidOperationException>(()=>room.Move(1,use),"A present reader was overridden.");
        room.Room=room.Room with {AwaySeats=[0]};
        await Check.ThrowsAsync<InvalidOperationException>(()=>room.Move(1,use with {Choice=1}),
            "The helper substituted a different choice.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>room.Move(1,use with {GrantId=Guid.NewGuid()}),
            "The helper used an unknown permission.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>room.Move(1,use with {OtherVersion=0}),
            "The helper used a stale role version.");
        await room.Move(0,room.Command(0,SharedMove.RevokeMove));
        var revoked=room.Room;
        room.Room=authorized with {AwaySeats=[0]};
        await Check.ThrowsAsync<InvalidOperationException>(()=>room.Move(1,use,revoked),
            "A lost compare-and-swap replayed a revoked permission.");
        if (version>=2)
        {
            var changed=authorized.State!.SwitchRole(story,1,2,[2]);
            Check.That(changed.CoordinationFor(story,2,[1]).Invitations.Count==0 &&
                changed.CoordinationFor(story,2,[1]).Objective==null,"A grant followed a different role.");
            var ownerMoved=goal.State!.SwitchRole(story,0,2,[2]);
            Check.That(ownerMoved.CoordinationFor(story,2,[0]).Objective==null &&
                ownerMoved.CoordinationFor(story,0,[]).Objective==null,"A replacement inherited a private objective.");
        }
        await room.Move(1,use);
        Check.That(room.View(0).Me is {Ready:true,Choice:0} && room.View(1).Coordination!.Invitations.Count==0 &&
            room.Room.State!.Journal.Length==0,"A one-use grant skipped the other reader's choice.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>room.Move(1,use),"A second use of a grant was accepted.");
        await room.Move(1,room.Command(1,SharedMove.Choose,0));
        if (version>=2)
        {
            await room.Move(0,room.Command(0,SharedMove.Choose,0));
            await room.Move(1,room.Command(1,SharedMove.Choose,0));
        }
        Check.That(room.View(0).Ending && room.View(1).Coordination?.Review==null,
            "The retrospective opened without any agreement.");
        await room.Move(0,room.Command(0,SharedMove.JoinReview));
        Check.That(room.View(1).Coordination is {Consents:1,Review:null},"One vote exposed a shared retrospective.");
        await room.Move(1,room.Command(1,SharedMove.JoinReview));
        var common=room.View(1).Coordination!.Review;
        var output=JsonSerializer.Serialize(common);
        Check.That(room.View(0).Coordination!.Objective==null && common is {JointDecisions:>0} &&
            !output.Contains(Secret) && !output.Contains("permit") &&
            !output.Contains("private-") && !output.Contains("Sign") && !output.Contains("platform") &&
            (version==3 ? common.Minutes==11 : common.Minutes==null),
            "The retrospective disclosed a private fact, decision, observation or objective.");
        await room.Move(0,room.Command(0,SharedMove.LeaveReview));
        Check.That(room.View(1).Coordination!.Review==null,"Withdrawal did not close the group retrospective.");
    }

    private static async Task Pace()
    {
        var book=SharedRealityApplicationChecks.Edition(3);
        var story=new PairedStory(3,"Crossing","Fixture",["clerk","pilot"],[
            new("Waiting room",[new(["Gate.","Clock."],[]),new(["Bell.","Window."],[])],[])
                {DurationMinutes=6,Rules=[new(1)]},
            new("Arrivals",[new(["A new page."],[]),new(["Another page."],[])],[])
                {DurationMinutes=4,Rules=[new(2)]},
            new("Tickets",[new(["A counter."],["Buy","Wait"]),new(["A window."],["Accept","Wait"])],[])
                {DurationMinutes=1,Rules=[new(3){Choices=[new(0,0),new(1,0)]},new(4)]},
            new("Home",[new(["A room."],[]),new(["A garden."],[])],[]),
            new("Station",[new(["A door."],[]),new(["A bench."],[])],[])
        ]);
        story.Validate(book.Book);
        var sync=new Session(story,true,[]);
        await Check.ThrowsAsync<InvalidOperationException>(()=>sync.Move(0,sync.Command(0,SharedMove.ReadOn)),
            "A synchronized page was skipped.");
        await sync.Move(0,sync.Command(0,SharedMove.Next));
        Check.That(sync.View(0).Me.Ready && sync.View(1).Me.Page==0,"Synchronized mode lost shared readiness.");
        var room=new Session(story,false,[]);
        await room.Move(0,room.Command(0,SharedMove.Next));
        Check.That(room.View(0).Coordination!.CanReadOn && room.View(1).Me.Page==0,"Pages were not independent.");
        await room.Move(0,room.Command(0,SharedMove.ReadOn));
        Check.That(room.View(0) is {Section:1,Passage:"A new page.",StoryMinute:6} &&
            room.View(1) is {Section:0,StoryMinute:0,History.Length:0,Passage:"Bell.",Coordination.Returning:true} &&
            GroupScreen.For(room.Room,room.Card,story) is {Section:0,Passage:null},
            "A reader lost their place, saw a future page or disclosed one on the shared display.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>room.Move(0,room.Command(0,SharedMove.ReadOn)),
            "More than one section was allowed ahead.");
        await room.Move(1,room.Command(1,SharedMove.Next));
        Check.That(room.View(1).Passage=="Window.","An unread personal page was skipped.");
        await room.Move(1,room.Command(1,SharedMove.Next));
        Check.That(room.View(1) is {Section:1,StoryMinute:6,History.Length:1,Passage:"Another page."} &&
            !room.Room.State!.CatchingUp,"Catching up charged story time twice.");
    }
}
