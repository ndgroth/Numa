using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class CharacterConsciousnessChecks
{
    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    internal static void Run()
    {
        ProfilePoint[] traits = [new("liv","sol","authority",1,0,90),new("liv","sol","loyalty",1,0,92),
            new("liv","sol","trust",1,0,72),new("liv","sol","suspicion",1,0,15)];
        var book = ProfileMemoryChecks.Room().WithProfileBaseline(traits);
        var start = StoryEngine.Start(book);
        var wary = start with { ProfileEdits=[new("liv","sol","suspicion",1,0,85,true)] };
        var before = JsonSerializer.Serialize(wary);
        CharacterConsciousness? Snapshot(Reading state) => ProfileTimeline.Consciousness(book,state,"liv","sol");
        string? Hint(Reading state) => ProfileTimeline.ConsciousDirection(book,state,"liv","sol");
        var receptive = Snapshot(start);
        var cautious = Snapshot(Reload(wary));
        Check.That(receptive is { Stance:"receptive", Trust:72, Suspicion:15 } &&
            cautious is { Stance:"cautious", Suspicion:85, Beliefs.Count:0, Incidents.Count:0 } &&
            Hint(start) != null && Hint(wary) != null && Hint(start) != Hint(wary) &&
            JsonSerializer.Serialize(wary)==before && start.Revision==0 && start.Minute==wary.Minute,
            "A private assessment should read only this character's current dispositions without advancing the clock.");

        Reading Pause(Reading from) => StoryEngine.Apply(book,from,"b7");
        var helped = Pause(start);
        var guarded = Pause(Reload(wary));
        Check.That(ProfileTimeline.Objectives(book,start,"liv","sol")[0].Kind=="authority" &&
            SocialDynamics.Transcript(helped) is { Response:"initiative",ActorId:"liv",
                ProfileReaction: { Objective:"cooperation",Strategy.Alternatives.Count: >= 2 } } &&
            SocialDynamics.Transcript(guarded) is { Response:"initiative",ActorId:"liv",ProfileReaction.Objective:"authority" } &&
            helped.Minute==start.Minute+1 && helped.Revision==1 && helped.Facts.SequenceEqual(start.Facts) &&
            SocialDynamics.Transcript(Pause(Reload(helped)))==null && JsonSerializer.Serialize(wary)==before,
            "The same viable goals should yield different, single delivered initiatives when this actor's caution changes.");
        var faithful = wary with { Directives=[new(0,"sol","freedom","faithful")] };
        var crowded = ProfileMemoryChecks.Room(true).WithProfileBaseline(traits);
        var publicStart = StoryEngine.Start(crowded);
        Check.That(Hint(faithful)==null && SocialDynamics.Transcript(Pause(faithful))==null &&
            ProfileTimeline.ConsciousDirection(crowded,publicStart,"liv","sol")==null &&
            SocialDynamics.Transcript(StoryEngine.Apply(crowded,publicStart,"b7"))==null &&
            Snapshot(start with { ProfileInfluences=[new("liv","sol",true)] })==null &&
            Snapshot(guarded with { Minute=start.Minute })==null &&
            Snapshot(guarded with { Turns=[] })==null && Snapshot(start with { Edition="other" })==null,
            "A public, disabled, stale or mismatched encounter cannot authorize an intervention.");
        var observed = StoryEngine.Apply(crowded,publicStart,"q7");
        var incident = ProfileTimeline.Consciousness(crowded,Reload(observed),"liv","sol");
        Check.That(incident != null && incident.Incidents.Any(e => e.Kind=="concern" && e.Revision==1) &&
            incident.Intentions.Any(p => p.Kind=="verify" && p.Status=="pending") &&
            !JsonSerializer.Serialize(incident).Contains("flag",StringComparison.OrdinalIgnoreCase),
            "A witnessed incident must be distinguishable from a score without exposing the original wording.");
        Accounts();
        Console.WriteLine("Passed bounded character evidence, competing initiatives, private direction and story-time replay.");
    }

    private static void Accounts()
    {
        const string topic = "office hours";
        const string report = "We close at noon.";
        const string direct = "We do not close at noon.";
        var book = ProfileMemoryChecks.Room().WithProfileBaseline([new("liv","sol","authority",1,0,82)]);
        var scene = book.Scenes[0];
        scene.Actions.Add(new() { Id="note",Label="Copy the notice",Passage="Sol copies the notice.",Minutes=1 });
        var first = StoryEngine.Apply(book,StoryEngine.Start(book),"note");
        var told = CharacterAccounts.Record(first,scene,
            new("sol",topic,report,"observed") { HeardBy=["liv"] },book.FormatVersion);
        var next = StoryEngine.Apply(book,told,"note");
        var checkedNotice = CharacterAccounts.Record(next,scene,
            new("liv",topic,direct,"observed") { Source="posting" },book.FormatVersion);
        var snapshot = ProfileTimeline.Consciousness(book,Reload(checkedNotice),"liv");
        var detail = JsonSerializer.Serialize(snapshot);
        string? Selected(Reading state) =>
            SocialDynamics.Transcript(StoryEngine.Apply(book,Reload(state),"b7"))?.ProfileReaction?.Objective;
        Check.That(snapshot != null && snapshot.Beliefs.Any(b => b.Status=="observed" && b.Revision==2) &&
            !detail.Contains(topic) && !detail.Contains("noon") && !detail.Contains("posting") &&
            Selected(next)=="authority" && Selected(checkedNotice)=="compare-account" &&
            Selected(checkedNotice with { SocialHistory=[] })=="authority" &&
            Selected(checkedNotice with { CharacterMemories=checkedNotice.CharacterMemories.Select(m =>
                m.ReportedBy=="sol" ? m with { Confidential=true } : m).ToList() })=="authority",
            "Only the listener's verified contradiction can displace an existing goal, without repeating a private claim.");
    }
}
