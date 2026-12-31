using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CommittedObservationChecks
{
    private sealed class Evidence : IExchangeReader, IConductReader
    {
        public Task<IReadOnlyList<ExpressedTrait>?> ReadAsync(string opening, string reply, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ExpressedTrait>?>([new("gratitude", 87, 94, opening, false)]);
        public Task<IReadOnlyList<ConductCue>?> ReadAsync(ConductSample sample, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ConductCue>?>([new("carelessness", 77, 84, sample.Passage)]);
    }

    internal static async Task RunAsync()
    {
        var book = ProfileMemoryChecks.Room();
        var start = StoryEngine.Start(book);
        var evidence = new Evidence();
        var spoken = CharacterDialogue.Speak(book, start, "liv", "I am deeply grateful to you. Thank you.", null).State;
        var saved = StoryAudit.Check(book, start, spoken);
        var assessed = ProfileTimeline.RecordImpressions(book, start,
            await ExchangeAnalysis.ObserveAsync(book, saved, evidence, default));
        var current = ProfileTimeline.WithCommittedObservation(book, saved, assessed);
        ProfilePerception? Seen(Reading state) => ProfileTimeline.Perception(book, state, "liv", "sol", "gratitude");
        static Reading Reload(Reading state) => JsonSerializer.Deserialize<Reading>(
            JsonSerializer.SerializeToUtf8Bytes(state, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;
        Check.That(current.ProfileObservation is { Version:1, Revision:1, Outlooks.Count: >0 } &&
            ReferenceEquals(current.Turns, saved.Turns) && saved.Turns[^1].ObservedExchange == null &&
            Seen(saved) == null && Seen(current) is { Expressed:87 } && Seen(current) == Seen(assessed) &&
            Seen(Reload(current)) == Seen(current), "Deferred evidence changed a committed turn or failed to reload.");
        var entry = current.ProfileObservation!;
        foreach (var invalid in new[] { entry with { Version = 2 }, entry with { Revision = 2 },
            entry with { ActionId = "other" }, entry with { FromSceneId = "other" }, entry with { SceneId = "other" },
            entry with { Exchange = entry.Exchange! with { SubjectId = "kim" } },
            entry with { Exchange = entry.Exchange! with { Observations = [new("gratitude", 87, 94, "invented", false)] } } })
            Check.That(Seen(Reload(current with { ProfileObservation = invalid })) == null,
                "A detached or unsupported profile observation survived reload.");
        var other = assessed with { Turns = [assessed.Turns[^1] with { ActionId = "other" }] };
        Check.That(ReferenceEquals(ProfileTimeline.WithCommittedObservation(book, saved, other), saved) &&
            ReferenceEquals(ProfileTimeline.WithCommittedObservation(book, assessed, assessed), assessed),
            "A different action or a second profile observation replaced committed evidence.");

        var applied = StoryEngine.Apply(book, current, "q7");
        Check.That(Seen(applied) is { Expressed:87 }, "The new turn lost the preceding observation before audit.");
        var next = Reload(ProfileTimeline.SealObservation(current, StoryAudit.Check(book, current, applied)));
        Check.That(next.ProfileObservation == null && next.Turns[0].ObservedExchange == null &&
            next.Turns[1].PriorProfileObservation is { Revision:1 } && Seen(next) is { Expressed:87 },
            "The append must carry the prior observation without rewriting the journal prefix.");
        var conducted = await ExchangeAnalysis.ConductAsync(book, next, next.Turns[^1].Passage, evidence, default);
        var head = Reload(ProfileTimeline.WithCommittedObservation(book, next,
            ProfileTimeline.RecordImpressions(book, current, conducted)));
        Check.That(head.ProfileObservation is { Revision:2, Conduct.Cues.Count:1 } &&
            ProfileTimeline.RecentAssessments(book, head).Any(a => a.Revision == 2 && a.Cues is [{ Trait:"carelessness" }]),
            "A new conduct assessment hid the prior exchange or lost its own evidence.");
        var fork = ProfileTimeline.ForkObservations(head, saved with { Id = Guid.NewGuid() });
        var empty = ProfileTimeline.ForkObservations(head, start with { Id = Guid.NewGuid(), ProfileObservation = entry });
        Check.That(fork.ProfileObservation is { Revision:1 } && Seen(fork) == Seen(current) &&
            ProfileTimeline.RecentAssessments(book, fork).All(a => a.Revision == 1) &&
            empty.ProfileObservation == null && Seen(empty) == null,
            "Forks must retain only observations delivered by the cut.");
    }
}
