using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MediaContinuityChecks
{
    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved,JsonSerializerOptions.Web),
            JsonSerializerOptions.Web)!;

    internal static async Task RunAsync()
    {
        var book = new BookEdition
        {
            Id="lookout",Edition="1.0",FormatVersion=BookEdition.MediaStateFormat,
            Title="The lookout",Author="Fixture",Description="A watch.",Cover="cover.png",StartScene="room",
            NarrativeStyle=new() { Tense="Past",Perspective="Third person",Tone="Quiet" },IncidentalPolicy=new(),
            Scenes=[
                new() { Id="room",Title="The duty room",Location="Office",Chapter=1,ViewpointName="Pip",
                    Passage="Rain fell outside.",Ambience="rain",
                    Actions=[
                        new() { Id="on",Label="Set up the room",Passage="Pip lit a lamp. Pip opened the window. Pip closed the door." },
                        new() { Id="off",Label="Close up",Passage="Pip switched off the lamp. Pip closed the window. Pip opened the door." },
                        new() { Id="leave",Label="Go outside",Passage="Pip went outside.",To="path" }
                    ] },
                new() { Id="path",Title="The path",Location="Garden",Chapter=1,ViewpointName="Pip",
                    Passage="The path led back to the office.",Actions=[
                        new() { Id="back",Label="Return",Passage="Pip returned.",To="room" },
                        new() { Id="end",Label="Go home",Passage="Pip left.",To="end" }
                    ] },
                new() { Id="end",Title="Home",Location="Home",Chapter=1,ViewpointName="Pip",
                    Passage="Pip was home.",Ending=true }
            ]
        };
        book.Validate();
        var edition = new PublishedBook(book,new(),"lookout-fixture",new Dictionary<string,string>());
        var start=PreviewNavigation.Open(edition,edition.StartReading(null));
        Task<SavedRun> Move(SavedRun save,string action) => PreviewNavigation.AdvanceAsync(edition,save,action,null,()=>null);
        async Task<SavedRun> Return(SavedRun save) => await Move(await Move(save,"leave"),"back");
        LightingCue Light(SavedRun save)
        {
            var state=save.State;
            var view=new ReadingView(state.Id,state.Revision,book.Id,book.Title,"Duty room","Office",1,state.Minute,
                null,false,[],[],[],[],[],[]) { Passages=[new(()=>PassageLayout.Current(book,save))] };
            return new ReadingLighting(edition,save,new("rain"),state.Minute).ForPassage(view,0)[^1];
        }
        var returned=Reload(await Return(await Move(start,"on")));
        var back=SoundFrame.FromReading(edition,returned);
        SoundFrame Directed(string focus,int revision)
        {
            var cue=new DirectionReceipt(1,revision,returned.State.SceneId,returned.Moments[^1].ViewpointId,
                "local","linger",focus,"none",null);
            return SoundFrame.FromReading(edition,Reload(returned with
                { Moments=[..returned.Moments.SkipLast(1),returned.Moments[^1] with {Direction=cue}] }));
        }
        var restrained=Directed("restraint",returned.State.Revision);
        Check.That(restrained.Restrained && !Directed("detail",returned.State.Revision).Restrained &&
            !Directed("restraint",returned.State.Revision-1).Restrained && restrained.Changes.SequenceEqual(back.Changes),
            "A quieter beat must preserve confirmed acoustics and stay tied to this receipt.");
        var reset=Reload(await Return(await Move(returned,"off")));
        var shut=SoundFrame.FromReading(edition,reset);
        Check.That(Light(returned) is { Light:"warm", Sky:"rain" } && Light(reset).Light=="dark" &&
            back.Changes.FirstOrDefault() is { Word:-1,DoorOpen:false,WindowOpen:true } &&
            shut.Changes.FirstOrDefault() is { Word:-1,DoorOpen:true,WindowOpen:false } &&
            SoundDirector.Local(back).Positions?.GetValueOrDefault("rain") is { From.Material:"open" } &&
            SoundDirector.Local(shut).Positions?.GetValueOrDefault("rain") is { From.Material:"glass" } &&
            !JsonSerializer.Serialize(back).Contains("lit a lamp",StringComparison.Ordinal) &&
            !back.Anchors.Any(a=>a.Cue=="door"),
            "A return must restore only the last confirmed room conditions without replaying a contact or sending old prose. " +
            JsonSerializer.Serialize(new { initial=Light(returned),last=Light(reset),back.Changes,reverse=shut.Changes,
                first=SoundDirector.Local(back).Positions,second=SoundDirector.Local(shut).Positions,
                verified=RoomContinuity.EarlierVisit(book,returned,3).Count(),back.Anchors }));
        var skipped=await Return(start);
        var different=Reload(returned);
        different.Moments[2]=different.Moments[2] with { ViewpointId="someone-else" };
        var unverified=Reload(returned);
        unverified.Moments[1]=unverified.Moments[1] with { Text="Pip imagined the window was open." };
        foreach (var other in new[] { skipped,different,unverified })
            Check.That(Light(other).Light!="warm" &&
                SoundFrame.FromReading(edition,other).Changes.All(c=>c.WindowOpen!=true),
                "A skipped action, a different listener or a missing delivered outcome supplied a room change.");
        await DeliveryAsync();
        Console.WriteLine("Passed room revisits, reversible acoustic and light changes, and witnessed delivery on historical replay.");
    }

    private static async Task DeliveryAsync()
    {
        var book=ProfileMemoryChecks.Room();
        const string line="“All clear.”";
        book.Scenes[0].Actions.Insert(0,new() { Id="signal",Label="Read the signal",Passage=line,
            Speech=[new(0,line.Length,"liv")],Minutes=1 });
        var edition=new PublishedBook(book,new(),"delivery-fixture",new Dictionary<string,string>());
        var exchange=ProfileRelationshipChecks.Delivered(StoryEngine.Start(book),"Answer me.","Please stop.","clarify");
        exchange.SocialHistory[0]=exchange.SocialHistory[0] with { ProfileReaction=new("goal",1,true,[]) };
        var earlier=PreviewNavigation.Open(edition,exchange);
        var said=await PreviewNavigation.AdvanceAsync(edition,earlier,"signal",null,()=>null);
        var later=Reload(await PreviewNavigation.AdvanceAsync(edition,said,"b7",null,()=>null));
        var original=PassageVoiceChecks.Directions(PassageLayout.Current(book,said).First(b=>b.Speaker=="Liv"));
        var replay=PassageVoiceChecks.Directions(PassageLayout.At(book,later,1).First(b=>b.Speaker=="Liv"));
        var missing=said.State with { CharacterMemories=said.State.CharacterMemories
            .Where(m=>m.Kind!="heard-from" || m.CharacterId!="sol").ToList() };
        Check.That(original.Delivery=="measured" && original.Key==replay.Key && replay.Delivery==original.Delivery &&
            LineDelivery.FromReading(book,book.Scenes[0],missing,"liv")==null &&
            LineDelivery.FromReading(book,book.Scenes[0],later.State,"liv")==null,
            "The same speaker should pause only after a directly heard reply, and keep that delivery in the journal.");
    }
}
