using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class LivingHistoryChecks
{
    internal static Task RunAsync()
    {
        MissedWork();
        ConflictingReports();
        MixedFeelings();
        Console.WriteLine("Passed offsite work, witnessed discrepancies, private initiative and competing attitudes.");
        return Task.CompletedTask;
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static void MissedWork()
    {
        var book = WorldRoutineChecks.Edition().WithProfileBaseline([]);
        var site = book.Scenes[0];
        site.People[0] = new() { Id = "daro", Name = "Daro", SubjectName = "Ira", CanConverse = true,
            ObservesActions = true, HearsSpeech = true };
        var start = StoryEngine.Start(book);
        Reading Holder(Reading state, string actor) => state with
        {
            PersonalItems = state.PersonalItems.Select(i => i.SourceId == "punch" ? i with { HolderId = actor } : i).ToList()
        };
        var removed = Holder(start, "ira");
        var away = Reload(StoryEngine.Apply(book, removed, "leave"));
        Check.That(away.Events.Where(e => e.NoticedMissingTool).Select(e => e.ResolvedMinute).SequenceEqual([5, 10]) &&
            away.Events.Where(e => e.NoticedMissingTool).All(e => e.Outcome == EventOutcome.Cancelled) &&
            Situations.Last(away, "fees")?.Value == 7 && SocialDynamics.Transcript(away) == null &&
            !removed.Events.Any(e => e.NoticedMissingTool) && !StoryEvents.AtRevision(away, 0).Any(e => e.NoticedMissingTool),
            "An absent tool should block only the actual shifts, with no report to a distant viewpoint or earlier fork.");
        var returned = StoryEngine.Apply(book, away, "return");
        Check.That(SocialDynamics.Transcript(returned) is { Response:"initiative", ActorId:"daro",
                SubjectId:"ira", ProfileReaction.Objective:"recover-tool" } &&
            ProfileTimeline.Intentions(book, Reload(returned), "daro", "ira")
                .Count(p => p.Kind == "recover-tool" && p.Status == "fulfilled") == 1 &&
            SocialDynamics.Transcript(StoryEngine.Apply(book, Holder(away, "daro"), "return")) == null,
            "A real meeting can raise one unresolved problem, while restoration ends the need to ask.");
        var closed = removed with { Environment = new("Fog", "Fog", "Fog", null, null, 1) { Kind = "fog" } };
        Check.That(!StoryEngine.Apply(book, closed, "leave").Events.Any(e => e.NoticedMissingTool) &&
            !StoryEngine.Apply(book, start, "leave").Events.Any(e => e.NoticedMissingTool),
            "A closed workplace or a normal shift cannot manufacture a missing tool.");
    }

    private static void ConflictingReports()
    {
        const string topic = "office hours";
        const string report = "We close at noon.";
        const string finding = "We do not close at noon.";
        var book = ProfileMemoryChecks.Room().WithProfileBaseline([]);
        var scene = book.Scenes[0];
        scene.Actions.Add(new() { Id = "note", Label = "Copy the notice", Passage = "Sol copies the notice.", Minutes = 1 });
        var first = StoryEngine.Apply(book, StoryEngine.Start(book), "note");
        var told = CharacterAccounts.Record(first, scene,
            new("sol", topic, report, "observed") { HeardBy = ["liv"] }, book.FormatVersion);
        var next = StoryEngine.Apply(book, told, "note");
        var checkedNotice = CharacterAccounts.Record(next, scene,
            new("liv", topic, finding, "observed") { Source = "posting" }, book.FormatVersion);
        Reading Pause(Reading state) => StoryEngine.Apply(book, Reload(state), "b7");
        var asked = Pause(checkedNotice);
        Check.That(KnowledgeHistory.Preferred(asked, "liv", topic)?.Item == finding &&
            KnowledgeHistory.Preferred(asked, "sol", topic)?.Item == report &&
            SocialDynamics.Transcript(asked) is { Response:"initiative", ActorId:"liv",
                ProfileReaction.Objective:"compare-account", Detail:{ } text } &&
            !text.Contains(finding) && !text.Contains(report) && !text.Contains(topic) &&
            SocialDynamics.Transcript(Pause(asked)) == null,
            "An independent inspection can prompt one private question without rewriting the other person's belief.");
        var rumor = checkedNotice with { CharacterMemories = checkedNotice.CharacterMemories.Select(m =>
            m.CharacterId == "liv" && m.Kind == "account-observed" ? m with { Kind = "account-heard", ReportedBy = "kim" } : m).ToList() };
        var confidential = checkedNotice with { CharacterMemories = checkedNotice.CharacterMemories.Select(m =>
            m.ReportedBy == "sol" ? m with { Confidential = true } : m).ToList() };
        foreach (var invalid in new[] { next, rumor, confidential, checkedNotice with { SocialHistory = [] },
            checkedNotice with { Directives = [new(0, "sol", "freedom", "faithful")] } })
            Check.That(SocialDynamics.Transcript(Pause(invalid))?.ProfileReaction?.Objective != "compare-account",
                "Only a heard, attributable claim and direct contradictory observation support a question.");
    }

    private static void MixedFeelings()
    {
        var book = ProfileMemoryChecks.Room().WithProfileBaseline([]);
        var prior = ProfileRelationshipChecks.Delivered(StoryEngine.Start(book), "Thank you.", "You're welcome.", "inviting");
        Reading Feelings(int trust, int resentment) => prior with { ProfileEdits = [
            new("liv", "sol", "gratitude", 1, 0, 90, true), new("liv", "sol", "trust", 1, 0, trust, true),
            new("liv", "sol", "resentment", 1, 0, resentment, true)] };
        int Offer(Reading state) => ProfileTimeline.Intentions(book, state, "liv", "sol").Single(p => p.Kind == "reciprocate").Priority;
        var guarded = Feelings(25, 85);
        var willing = Feelings(90, 10);
        Check.That(Offer(willing) > Offer(Reload(guarded)) && ProfileTimeline.GuardedOffer(book, guarded, "liv", "sol") &&
            !ProfileTimeline.GuardedOffer(book, willing, "liv", "sol") &&
            ProfileTimeline.Active(book, guarded, "liv", "sol").Directed("gratitude") >= 65,
            "Earlier help remains significant even when resentment or mistrust limits a new offer.");
    }
}
