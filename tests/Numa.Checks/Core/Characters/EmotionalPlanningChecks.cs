using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class EmotionalPlanningChecks
{
    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    internal static Task RunAsync()
    {
        var book=ProfileMemoryChecks.Room().WithProfileBaseline([]);
        var first=StoryEngine.Start(book);
        Reading Say(Reading prior,string words) => CharacterDialogue.Speak(book,prior,"liv",words,null).State;
        IReadOnlyList<CharacterEmotion> Feelings(Reading s) => ProfileTimeline.Emotions(book,s,"liv","sol");
        int Fear(Reading state) => Feelings(state).FirstOrDefault(e=>e.Kind=="apprehension")?.Intensity ?? 0;
        var warned=Say(first,"I will hurt you.");
        var pressed=Say(warned,"I insist.");
        var withdrawn=Say(warned,"I take that back.");
        var apology=Say(warned,"I am sorry.");
        var later=pressed with { Minute=pressed.Minute+1440 };
        var missing=warned with { CharacterMemories=warned.CharacterMemories
            .Where(m=>m.CharacterId!="liv" || m.Kind!="heard-from").ToList() };
        Check.That(Fear(first)==0 && Fear(warned)>0 && Fear(pressed)>Fear(warned) &&
            Fear(withdrawn)<Fear(warned) && Fear(apology)>Fear(withdrawn) &&
            Feelings(withdrawn).Any(e=>e is { Kind:"relief",Revision:2 }) &&
            Fear(later)>0 && Fear(later)<Fear(pressed) && Fear(later with { Minute=later.Minute+1440 })==0 &&
            Fear(missing)==0 && Feelings(Reload(pressed)).SequenceEqual(Feelings(pressed)) &&
            ProfileTimeline.Emotions(book,pressed,"kim","sol").Count==0,
            "Accumulation and recovery require this listener's actual, dated receipts and a confirmed resolution.");
        var controlled=pressed with { ProfileEdits=[new("liv",null,"selfControl",1,0,96,true)] };
        Check.That(Feelings(controlled).Any(e=>e.Kind=="apprehension" && e.Suppressed) &&
            Fear(controlled)==Fear(pressed) && !JsonSerializer.Serialize(Feelings(controlled)).Contains("hurt you"),
            "Self-control changes expression, not the intensity or the listener's private evidence.");
        var reassigned=book.WithProfileIdentities(new Dictionary<string,IReadOnlyDictionary<int,string>>
            { ["liv"]=new Dictionary<int,string> { [1]="morning",[2]="afternoon" } });
        Check.That(ProfileTimeline.Emotions(reassigned,StoryEngine.Apply(book,warned,"w2"),"liv","sol").Count==0 &&
            Feelings(warned with { ProfileInfluences=[new("liv","sol",true)] }).Count==0,
            "Disabled relationships and a new holder of the role cannot inherit private incidents.");
        Attachment();
        Routines();
        Console.WriteLine("Passed emotional accumulation, recovery, suppression, attachment, competing objectives and routine receipts.");
        return Task.CompletedTask;
    }

    private static void Attachment()
    {
        var book=ProfileMemoryChecks.Room().WithProfileBaseline([new("liv","sol","authority",1,0,87),
            new("liv","sol","emotionalInvestment",1,0,100),new("liv","sol","trust",1,0,87),
            new("liv","sol","gratitude",1,0,90)]);
        book.Scenes[0].Actions.Add(new() { Id="knot",Label="Inspect the rope",Passage="Sol inspects the rope.",Minutes=1 });
        Reading Thanks(Reading state) => ProfileRelationshipChecks.Delivered(state,"Thank you.","You're welcome.","inviting");
        var once=Thanks(StoryEngine.Start(book));
        var twice=Thanks(once);
        var tense=ProfileRelationshipChecks.Delivered(twice,"I will hurt you.","What do you mean?","clarify");
        var view=ProfileTimeline.Consciousness(book,Reload(tense),"liv","sol")!;
        Check.That(ProfileTimeline.Emotions(book,once,"liv","sol").All(e=>e.Kind!="attachment") &&
            view.Emotions.Any(e=>e.Kind=="attachment") && view.Emotions.Any(e=>e.Kind=="apprehension") &&
            view.Plans.Any(p=>p is { Kind:"maintain connection",Status:"on hold",Fallback:"keep distance" }) &&
            view.Plans.Any(p=>p is { Kind:"limit",Horizon:"immediate" }) &&
            !JsonSerializer.Serialize(view.Plans).Contains("hurt you",StringComparison.Ordinal) &&
            view.Emotions.Count<=8 && view.Plans.Count<=10,
            "A later threat should suspend an established approach without erasing the earlier bond. " +
            JsonSerializer.Serialize(new { view.Emotions,view.Plans }));
        var refused=ProfileRelationshipChecks.Delivered(twice,"I will hurt you.","No.","decline");
        Check.That(ProfileTimeline.PersonalPlans(book,refused,"liv","sol").All(p=>p.Kind!="limit"),
            "A boundary already asserted must not be queued for another unsolicited intervention.");

        Reading Pause(Reading state) => StoryEngine.Apply(book,StoryEngine.Apply(book,Reload(state),"knot"),"b7");
        var chosen=SocialDynamics.Transcript(Pause(twice));
        var missing=twice with { CharacterMemories=twice.CharacterMemories.Where(m=>
            m.Revision!=1 || m.CharacterId!="liv" || m.Kind!="heard-from").ToList() };
        var alternative=SocialDynamics.Transcript(Pause(missing));
        Check.That(chosen is { Response:"initiative",ProfileReaction.Objective:"reciprocate" } &&
            alternative is { Response:"initiative",ProfileReaction.Objective:"authority" },
            $"A proved bond should favour an eligible offer without inventing a new action ({chosen?.ProfileReaction?.Objective}, {alternative?.ProfileReaction?.Objective}).");
    }

    private static void Routines()
    {
        var book=WorldRoutineChecks.Edition().WithProfileBaseline([]);
        var start=StoryEngine.Start(book);
        var home=StoryEngine.Apply(book,StoryEngine.Apply(book,start,"leave"),"return");
        IReadOnlyList<PersonalPlan> Plans(Reading state) => ProfileTimeline.PersonalPlans(book,state,"daro","ira");
        Check.That(Plans(start).Count==0 && Plans(Reload(home)).Any(p=>
                p is { Kind:"maintain routine",Horizon:"routine",Revision:1 }) &&
            Plans(home with { SituationHistory=[] }).All(p=>p.Kind!="maintain routine") &&
            Plans(home with { Directives=[new(home.Revision,"ira","freedom","faithful")] }).Count==0,
            "Only completed work corroborated by the actor's ledger can support a routine.");
    }
}
