using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class SharedRealityChecks
{
    private const string Signed = "I saw the manifest being signed.";
    private const string Loaded = "I saw the parcel enter the van.";
    private const string Sealed = "I saw the lock click into place.";
    private const string Emptied = "The bay is empty now.";
    private static readonly string[] Roles=["clerk","porter","driver"];
    private static BookEdition Cast() => new()
        { Characters=Roles.Select(id=>new StoryCharacter { Id=id,Name=id }).ToList() };

    private static PairedStory Story(int version=3)
    {
        RolePassage[] Views(string text) => Roles.Select(_=>new RolePassage([text],[])).ToArray();
        return new(version,"Dispatch","Fixture",Roles,
        [
            new("Loading bay",[
                new(["The clerk has a pen."],["Sign","Hold"]),
                new(["The parcel is ready."],["Load","Stop"]),
                new(["The door is open."],["Leave","Wait"]) { UnclaimedChoice=1 }
            ],[],false)
            {
                DurationMinutes=version==3 ? 4 : null,
                Rules=[new(1)
                {
                    Choices=[new(0,0),new(1,0),new(2,1)],Add=["load","seal"],
                    Observations=version==3 ? [new(0,"load",Signed),new(1,"load",Loaded),new(2,"seal",Sealed)] : null
                },new(3)]
            },
            new("Delivery",Views("The van reaches the gate."),[],false)
            {
                DurationMinutes=version==3 ? 7 : null,
                Rules=[new(2) { Requires=["load"],Remove=["load"],Add=["seal"],
                    Observations=version==3 ? [new(0,"load",Emptied),new(1,"seal","Another seal was applied.")] : null },
                    new(3)]
            },
            new("Completed",Views("The van departs."),[]),
            new("Delayed",Views("The journey is delayed."),[])
        ]) { GroupFacts=["load","seal"] };
    }

    private static SharedReading Reload(SharedReading state) =>
        JsonSerializer.Deserialize<SharedReading>(JsonSerializer.SerializeToUtf8Bytes(state,JsonSerializerOptions.Web),
            JsonSerializerOptions.Web)!;

    internal static Task RunAsync()
    {
        var story=Story();
        story.Validate(Cast());
        var choose=new SharedCommand(SharedMove.Choose,0,0,0);
        var next=new SharedCommand(SharedMove.Next,1,0);
        foreach (bool sync in new[] { true,false })
        {
            var start=SharedReading.Start(story,sync);
            var pending=Reload(start.Apply(story,0,choose,[2]));
            var withdrawn=pending.Apply(story,0,new(SharedMove.Withdraw,0,0),[2]);
            Check.That(pending.Minute==0 && withdrawn.Minute==0 && pending.Facts==null &&
                withdrawn.Journal.Length==0 && pending.ObservationsFor(story,0).Count==0,
                "A pending or withdrawn decision changed shared time or leaked an unconfirmed fact.");
            var done=Reload(withdrawn.Apply(story,1,choose,[2]).Apply(story,0,choose,[2]));
            var decision=done.Journal.Single();
            Check.That(done.Minute==4 && decision.ChoiceFor(2)==null && decision.Choices is [0,0,1] &&
                decision.Outcome is { RuleIndex:0,Minute:4,Participants:[0,1],Added:["load","seal"],Removed:[] } &&
                done.ObservationsFor(story,0) is [{ Text:Signed,Minute:4,Section:0 }] &&
                done.ObservationsFor(story,1) is [{ Text:Loaded }] && done.ObservationsFor(story,2).Count==0,
                "A defaulted seat received credit, a private account or another role's observations.");
            var later=Reload(done.Apply(story,0,next,[2]).Apply(story,1,next,[2]));
            Check.That(later.Minute==11 && later.Facts is ["seal"] &&
                later.Journal[^1].Outcome is { Participants:[],Removed:["load"],Added:[] } &&
                later.ObservationsFor(story,0) is [{ Text:Signed },{ Text:Emptied,Minute:11 }] &&
                later.ObservationsFor(story,1) is [{ Text:Loaded }] && done.Minute==4,
                "A no-op or a passive advance invented participation, or removal erased an earlier observation.");
            var changed=Reload(done.SwitchRole(story,0,2,[2]).SwitchRole(story,1,0,[0]));
            Check.That(changed.ReaderAt(0)==1 && changed.ReaderAt(2)==0 &&
                Enumerable.Range(0,3).All(i=>changed.ObservationsFor(story,i).Count==0),
                "A new occupant inherited past private knowledge from the seat or reader.");
            var left=Reload(changed.Apply(story,2,next,[1]).Apply(story,0,next,[1]));
            Check.That(left.ObservationsFor(story,0) is [{ Text:Emptied }] &&
                left.ObservationsFor(story,2).Count==0 && left.ObservationsFor(story,1).Count==0,
                "Current observations must be bound to the reader actually occupying the designated role.");
            var solo=Reload(start.Apply(story,0,choose,[1,2]));
            Check.That(solo.Journal.Single().Outcome is { Participants:[0] } && solo.ObservationsFor(story,1).Count==0,
                "An absent participant was attributed a default vote.");
            var corrupt=done with { Journal=[decision with { Outcome=decision.Outcome! with { Minute=40 } }] };
            foreach (var invalid in new[] { corrupt,done with { Facts=[] },done with { Readers=[1,1,2] },
                done with { Journal=[decision with { Choices=[0,0,0] }] } })
            {
                Check.That(invalid.ObservationsFor(story,0).Count==0,"Invalid history released a private observation.");
                Check.Throws<InvalidOperationException>(()=>invalid.Apply(story,0,next,[2]),"A corrupted outcome advanced.");
            }
        }
        var old=Story(2);
        old.Validate(Cast());
        var legacy=Reload(SharedReading.Start(old,true).Apply(old,0,choose,[1,2]));
        Check.That(legacy.Minute==0 && legacy.Journal.Single().Outcome==null &&
            !JsonSerializer.Serialize(old).Contains("DurationMinutes") && !JsonSerializer.Serialize(legacy).Contains("WorldFingerprint") &&
            legacy.ObservationsFor(old,0).Count==0 && legacy.Facts is ["load","seal"],
            "Version two gained new persisted fields or lost an existing default.");
        Check.Throws<BookValidationException>(()=>(story with { Version=2 }).Validate(Cast()),
            "A legacy route accepted unsupported timing or observations.");
        foreach (var change in new[] { new SharedObservation(3,"load",Loaded),new(1,"hidden",Loaded),new(1,"load","") })
        {
            var invalid=Story();
            var rules=invalid.Sections[0].Rules!;
            rules[0]=rules[0] with { Observations=[change] };
            Check.Throws<BookValidationException>(()=>invalid.Validate(Cast()),"An invalid audience, fact or account was accepted.");
        }
        // An observable consequence can differ even when the next page is shared.
        var joint=Story();
        joint.Sections[0].Rules![^1]=new(1);
        joint.Sections[1].Rules![^1]=new(2);
        joint=joint with { Sections=joint.Sections[..3] };
        joint.Validate(Cast());
        Check.That(joint.HasJointDecision,"A witnessed shared change was ignored when both routes reached the same place.");
        Console.WriteLine("Passed shared elapsed time, private observations, role changes, default participation and verified replay.");
        return Task.CompletedTask;
    }
}
