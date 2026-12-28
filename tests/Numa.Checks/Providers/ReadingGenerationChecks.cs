using System.Text.Json;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingGenerationChecks
{
    private const string Owner = "mode-reader";
    private const string Draft = "The hatch shut with a soft click.";

    // The real atomic reservation checks run in AiCreditChecks. Here the
    // provider records the exact authority available at the time of each call.
    internal sealed class Meter : IAiCreditStore, IAsyncDisposable
    {
        internal bool Busy { get; set; }
        public Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner, Guid operation) =>
            Task.FromResult<IAsyncDisposable?>(Busy ? null : this);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<long> ReadingSpendAsync(string owner, Guid readingId, CancellationToken token = default) =>
            Task.FromResult(owner == Owner ? 12L : 0L);
        public Task<Guid?> ReserveAiCreditsAsync(string owner, Guid operation, int maximumCents, int reservationCents,
            CancellationToken token) => throw new NotSupportedException();
        public Task SettleAiCreditsAsync(Guid reservation, int chargedCents, string? generationId, decimal? providerCostUsd) =>
            throw new NotSupportedException();
    }

    private sealed class Provider(AiCreditAccess access) : IStoryProvider
    {
        public bool Enabled { get; set; } = true;
        internal bool RefuseReview { get; set; }
        internal List<AiCreditAccess.Authorization> Calls { get; } = [];
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(access.Current ?? throw new InvalidOperationException("Unauthorized provider call"));
            if (RefuseReview && task == StoryTask.Reasoning) throw new AiCreditsException("Spending limit reached.");
            var data = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            return Task.FromResult<JsonElement?>(data.TryGetProperty("proposedReply", out _)
                ? JsonSerializer.SerializeToElement(new { approved = true })
                : data.TryGetProperty("words", out _) ? JsonSerializer.SerializeToElement(new { reply = "Wait." })
                : task == StoryTask.Prose ? JsonSerializer.SerializeToElement(new { passage = Draft })
                : WritingQualityChecks.Approval);
        }
    }

    internal static async Task RunAsync()
    {
        var catalog = ProviderAccountingChecks.CreateCatalog();
        var book = catalog.Latest.Single();
        book.Scene("cabin").People.Add(new() { Id = "lin", Name = "Lin", CanConverse = true, SubjectName = "Jo" });
        book.Book.Validate();
        var store = new MemoryStore();
        var account = await store.BookOwnerAsync(Owner, book.Book.Id);
        var meter = new Meter();
        var credit = new AiCreditAccess(meter);
        var provider = new Provider(credit);
        ReaderLibrary Service(TestIdentity user) => new(catalog, store, user, new(provider), new(provider, credit), credit);
        var reader = Service(account);
        var opening = await reader.StartAsync(book.Book.Id);
        var id = opening.Id;
        var choice = opening.Choices.Single();
        var hybrid = new GenerationSettings(GenerationMode.Hybrid, 36, 80);
        var dynamic = hybrid with { Mode = GenerationMode.FullyDynamic };
        Task<ReadingView> Set(ReadingView view, GenerationSettings settings) =>
            reader.WithSnapshot(view).SetGenerationAsync(view.Id, view.Revision, settings);
        Task<ReadingView> Click(ReadingView view) =>
            reader.WithSnapshot(view).ChooseAsync(view.Id, view.Revision, choice.Id, view.SubmissionId);
        Check.That(opening.Generation == GenerationSettings.Authored && (await store.GetAsync(Owner, id)).Save.Generation == null,
            "legacy saves and fresh readings default to no automatic charges");
        await Check.ThrowsAsync<AiCreditsException>(() => Service(new TestIdentity(Owner)).SetGenerationAsync(id, 0, hybrid),
            "an anonymous reader cannot authorize future charges");
        await Check.ThrowsAsync<AiCreditsException>(() => Service(new TestIdentity(Owner))
            .CustomAsync(id, opening.Revision, "Close the hatch", opening.SubmissionId, paidAi: true),
            "a guest cannot start a one-off Live AI request even with an unmetered provider");
        foreach (var invalid in new[] { hybrid with { Mode = (GenerationMode)55 }, hybrid with { TurnLimitCents = 0 },
            hybrid with { TurnLimitCents = 101 }, hybrid with { ReadingLimitCents = 0 }, hybrid with { ReadingLimitCents = 10001 } })
            await Check.ThrowsAsync<InvalidOperationException>(() => Set(opening, invalid), "invalid budget or mode");
        meter.Busy = true;
        await Check.ThrowsAsync<InvalidOperationException>(() => Set(opening, hybrid), "consent cannot race a pending turn");
        meter.Busy = false;
        var enabled = await Set(opening, hybrid);
        var reopened = await Service(account).GetAsync(id);
        Check.That(enabled.Revision == 1 && reopened.Generation == hybrid && reopened.History.SequenceEqual(opening.History) &&
            reopened.Choices.SequenceEqual(opening.Choices) && reopened.Minute == opening.Minute &&
            (await Set(opening, hybrid)).Revision == enabled.Revision && await reader.ReadingSpendAsync(id) == 12,
            "saving settings is idempotent and keeps the story in place");
        await Check.ThrowsAsync<InvalidOperationException>(() => Set(opening, dynamic), "no stale opt-in");
        await Check.ThrowsAsync<InvalidOperationException>(() => Click(opening), "a stale tab cannot use a later approval");
        await Check.ThrowsAsync<AiCreditsException>(() => reader.CustomAsync(id, enabled.Revision, choice.Label,
            enabled.SubmissionId, paidAi: true), "one-shot approval cannot override the reading limit");
        var typed = await reader.CustomAsync(id, reopened.Revision, choice.Label, reopened.SubmissionId);
        Check.That(provider.Calls.Count == 0 && typed.Paragraphs.First() == "The hatch clicked shut." &&
            typed.Generation == hybrid, "Hybrid leaves typed prepared choices free");

        var fork = await reader.ForkAsync(id, 0);
        Check.That(fork.Generation == GenerationSettings.Authored, "a fork needs its own opt-in");
        var dialogue = await Set(fork, hybrid);
        var answered = await reader.SpeakAsync(dialogue.Id, dialogue.Revision, "lin", "Shall I close it?", dialogue.SubmissionId);
        Check.That(answered.Paragraphs.Last() == "“Wait.”" && provider.Calls.Count == 2 &&
            provider.Calls.All(c => c.Owner == Owner && c.ReadingId == fork.Id && c.Operation == dialogue.SubmissionId &&
                c.MaximumCents == 36 && c.ReadingLimitCents == 80), "Hybrid can generate a reviewed reply under both limits");
        provider.Calls.Clear();
        var active = await Set(answered, dynamic);
        var marked = await reader.BookmarkAsync(active.Id, active.Revision);
        var result = await Click(marked);
        var replay = await Click(marked);
        Check.That(provider.Calls.Count == 2 && provider.Calls.All(c => c.Operation == marked.SubmissionId &&
            c.ReadingId == fork.Id && c.MaximumCents == 36 && c.ReadingLimitCents == 80) && result.Paragraphs.First() == Draft &&
            replay.Paragraphs.SequenceEqual(result.Paragraphs) && (await reader.GetAsync(result.Id)).Generation == dynamic &&
            credit.Current == null, "automatic writing and review share one approval and retries use the saved text");
        provider.Calls.Clear();
        var start = await Set(await reader.StartAsync(book.Book.Id), dynamic);
        var off = await Set(start, GenerationSettings.Authored);
        await Check.ThrowsAsync<InvalidOperationException>(() => Click(start), "switching off invalidates pending requests");
        await Click(off);
        Check.That(provider.Calls.Count == 0, "disabling generation prevents all automatic calls");

        provider.RefuseReview = true;
        var last = await Set(await reader.StartAsync(book.Book.Id), dynamic);
        var limited = await Click(last);
        Check.That(limited.GenerationNotice != null && limited.Paragraphs.SequenceEqual(typed.Paragraphs) &&
            limited.History.Count == 2 && (await Click(last)).Revision == limited.Revision && provider.Calls.Count == 2 &&
            credit.Current == null, "a denied review discards the draft, advances once and does not retry payment");
        provider.Enabled = false;
        var unavailable = await Click(await Set(await reader.StartAsync(book.Book.Id), dynamic));
        Check.That(unavailable.GenerationNotice != null && unavailable.Paragraphs.SequenceEqual(typed.Paragraphs) &&
            provider.Calls.Count == 2, "an unavailable provider keeps a valid prepared choice playable");
        Console.WriteLine("Passed per-reading generation modes, consent, dialogue, fallback, limits and replay.");
    }
}
