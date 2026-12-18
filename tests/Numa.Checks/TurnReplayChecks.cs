using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class TurnReplayChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        var book = catalog.Current("gold-rush");
        await ExerciseAsync(catalog,book,new MemoryStore());
        Console.WriteLine("Passed concurrent turn submission, exact replay and stale-request isolation.");
        if (Environment.GetEnvironmentVariable("NUMA_CHECK_LOCAL_POSTGRES") != "1") return;
        var connection = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(),Environment.CurrentDirectory);
        await using var database = new PostgresReadingStore(connection);
        await ExerciseAsync(catalog,book,database);
        await SituationViewChecks.RunAsync(database);
        await DialogueInputChecks.RunAsync(database);
        await ActionFeasibilityChecks.RunAsync(database);
        await WorldRuleChecks.RunAsync(database);
        await SequenceAndVolumeChecks.RunAsync(database);
        await DivergenceChecks.RunAsync(database);
        await LawChecks.RunAsync(database);
        await EmergentChecks.RunAsync(database);
        await EnvironmentContinuityChecks.RunAsync(database);
        await AiCreditChecks.RunAsync(database,connection,catalog);
        await BookDatabaseChecks.RunAsync(database,connection);
        Console.WriteLine("Passed committed-turn replay and pending event round trip in the local Numa PostgreSQL database.");
    }

    private static async Task ExerciseAsync(BookCatalog catalog, PublishedBook book, IReadingStore store)
    {
        var owner = "turn-check-" + Guid.NewGuid().ToString("N");
        var provider = new ControlledProvider();
        ReaderLibrary Reader() => new(catalog,store,new TestIdentity(owner),new StoryWriter(provider),new MenuComposer(provider));
        // A prior reading makes the catalogue title available to this temporary
        // profile. Start the new journal through the reader so the opening has
        // the complete inventory and facts needed for a turn-zero fork.
        var seed = PreviewNavigation.Open(book,book.StartReading(null));
        await store.WriteAsync(owner,book,seed,null);
        ReadingView opening;
        try { opening=await Reader().StartAsync(book.Book.Id); }
        finally { await store.DeleteAsync(owner,seed.State.Id); }
        var id = opening.Id;
        try
        {
            Check.That(provider.Calls==0 && opening.Choices.SequenceEqual(seed.Moments[0].Menu!),
                "a fresh reader opening matches Studio without any generation");
            var otherTab = await Reader().GetAsync(id);
            Task<ReadingView> Submit() => Reader().CustomAsync(id,opening.Revision,"recall-photo",opening.SubmissionId);
            var first = Submit();
            await provider.Composing.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var concurrent = Submit();
            provider.Resume.SetResult();
            var committed = await first;
            var calls = provider.Calls;
            SameResult(committed,await concurrent);
            SameResult(committed,await Submit());
            SameResult(committed,await Reader().GetAsync(id));
            var row = await store.GetAsync(owner,id);
            Check.That(provider.Compositions == 1 && provider.Calls == calls && row.Revision == 1 &&
                row.Save.State.Turns.Single().ActionId == "recall-photo" && row.Save.State.Facts.Contains("booth-memory") &&
                row.Save.Moments[^1].Source == "ai" && row.Save.Moments[^1].Text == ControlledProvider.Text,
                "concurrent submission, retry and reload share a single composition and committed outcome");
            await Check.ThrowsAsync<InvalidOperationException>(() => Reader().CustomAsync(id,opening.Revision,
                "open-gate",opening.SubmissionId),"a changed prompt cannot replay a prior command");
            await Check.ThrowsAsync<InvalidOperationException>(() => Reader().CustomAsync(id,otherTab.Revision,
                "recall-photo",otherTab.SubmissionId),"a stale tab needs its own revision even if the request matches");
            Check.That(provider.Calls == calls,"stale requests fail before contacting the provider");

            // A saved custom direction influences later eligibility, but is
            // never standing permission to send another turn to a provider.
            foreach (int position in new[]{0,1})
            {
                var branch=await Reader().ForkAsync(id,position);
                try
                {
                    var prior=position==0 ? opening : committed;
                    Check.That(branch.Choices.SequenceEqual(prior.Choices),"a fork keeps the original offered order");
                    var key=branch.Choices.Single(c=>c.Id=="open-gate").Id;
                    Task<ReadingView> Pick()=>Reader().ChooseAsync(branch.Id,branch.Revision,key,branch.SubmissionId);
                    var chosen=await Pick();
                    SameResult(chosen,await Pick());
                    SameResult(chosen,await Reader().GetAsync(branch.Id));
                    var saved=(await store.GetAsync(owner,branch.Id)).Save;
                    Check.That(saved.Moments[^1].Source=="authored" && saved.Moments[^1].Menu!.SequenceEqual(chosen.Choices) &&
                        saved.Moments[position].Menu!.SequenceEqual(prior.Choices) &&
                        saved.State.Facts.Contains("booth-memory")== (position==1) && provider.Calls==calls,
                        "an ordinary choice, retry and reload stay local before and after a custom direction");
                }
                finally { await store.DeleteAsync(owner,branch.Id); }
            }

            if (book.Book.EventRules.Count == 0) return;
            provider.Enabled = false;
            var before = committed;
            foreach (var command in new[] { "open-gate","take-room","ask Graham about the latch",
                "try-latch-yourself","wait-for-grahams-barrow" })
                before = await Reader().CustomAsync(id,before.Revision,command,before.SubmissionId);
            Task<ReadingView> LeaveAjar() => Reader().ChooseAsync(id,before.Revision,"leave-side-gate-ajar",before.SubmissionId);
            var pending = await LeaveAjar();
            provider.Enabled = true;
            calls = provider.Calls;
            SameResult(pending,await LeaveAjar());
            SameResult(pending,await Reader().GetAsync(id));
            var snapshot = (await store.GetAsync(owner,id)).Save;
            const string gateEvent = "graham-seats-gate-catch";
            Check.That(snapshot.State.Events.Single(e => e.RuleId == gateEvent) is { Outcome: EventOutcome.Pending } occurrence &&
                occurrence.CauseRevision == snapshot.State.Revision && snapshot.State.Turns[^1].ActionId == "leave-side-gate-ajar" &&
                snapshot.Moments[^1].Text == pending.History[^1].Text && snapshot.Moments[^1].Menu!.SequenceEqual(pending.Choices) &&
                provider.Calls == calls,"pending event, effects, wording and menu survive the same committed write");
            provider.Enabled = false;
            Task<ReadingView> Wait() => Reader().CustomAsync(id,pending.Revision,"wait 3 minutes",pending.SubmissionId);
            var applied = await Wait();
            provider.Enabled = true;
            SameResult(applied,await Wait());
            var finished = await store.GetAsync(owner,id);
            Check.That(finished.Save.State.Events.Single(e => e.RuleId == gateEvent).Outcome == EventOutcome.Applied &&
                finished.Save.State.Minute == pending.Minute + 3 && finished.Revision == pending.Revision + 1 &&
                provider.Calls == calls,"replaying an elapsed interval resolves the due event exactly once");
        }
        finally { await store.DeleteAsync(owner,id); }
    }

    private static void SameResult(ReadingView first, ReadingView replay) =>
        Check.That(first.Id == replay.Id && first.Revision == replay.Revision && first.Minute == replay.Minute &&
            first.History.SequenceEqual(replay.History) && first.Choices.SequenceEqual(replay.Choices) &&
            first.Passage.SequenceEqual(replay.Passage) && first.Situations.SequenceEqual(replay.Situations) && first.ImageUrl == replay.ImageUrl,
            "replay returns the exact committed passage, art, journal and available choices");

    private sealed class ControlledProvider : IStoryProvider
    {
        internal const string Text = "Max kept his hand on the folded edge of the photograph.";
        public bool Enabled { get; set; } = true;
        internal readonly TaskCompletionSource Composing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Calls;
        internal int Compositions;

        public async Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Interlocked.Increment(ref Calls);
            var request = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (request.TryGetProperty("candidatePassage",out _))
                return JsonSerializer.SerializeToElement(WritingQualityChecks.Approval);
            if (request.TryGetProperty("approvedOutcome",out _))
            {
                Interlocked.Increment(ref Compositions);
                Composing.TrySetResult();
                await Resume.Task.WaitAsync(TimeSpan.FromSeconds(10),cancellationToken);
                return JsonSerializer.SerializeToElement(new { passage=Text });
            }
            return JsonSerializer.SerializeToElement(new { choices=new[] { "choice-2","choice-1" } });
        }
    }
}
