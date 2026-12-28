namespace Numa.BookStudio;

internal sealed record SpeakerOpinion(SpeakerAdvice? Suggestion, string Key);

public sealed partial class StudioWorkspace
{
    private OllamaTextClient? SpeakerClient =>
        services.GetService<OllamaTextClient>() is { } local && local.Configured(LocalTextTask.SpeakerReview)
            ? local : null;

    internal bool LocalSpeakerReview => SpeakerClient != null;

    // Load only for the current page. Rendering never resolves a provider or
    // starts a database. Cache entries contain four numbers, including abstentions.
    internal async Task<SpeakerOpinion?> SpeakerOpinionAsync(StudioProject project, SpeakerQuestion row,
        bool request, CancellationToken token, bool localOnly = false)
    {
        token.ThrowIfCancellationRequested();
        if (personal || project.Draft == null || row.Saved != null || row.Advice.Review is not { } review) return null;
        var local = SpeakerClient;
        // A form displayed as local must never trigger a paid request after a settings change.
        if (localOnly && local == null) return null;
        var revision = review.Fingerprint(row, project.Draft);
        if (local != null)
        {
            if (local.Model(LocalTextTask.SpeakerReview) is not { } model) return null;
            revision = ManuscriptCast.Hash(new { revision, localModel = model });
        }
        var cache = FileIn(project.Id, "speaker-review-cache");
        SpeakerOpinion? Explain(SpeakerDecision? answer) => answer == null ? null :
            new(review.Explain(answer), ManuscriptCast.Hash(new { revision, answer }));

        if (!request) return Explain(await SpeakerModel.CachedAsync(cache, revision, review.Input, token));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, stopping);
        limit.CancelAfter(TimeSpan.FromSeconds(local == null ? 45 : OllamaTextClient.TimeoutSeconds));
        var gate = Gate(project.Id);
        await gate.WaitAsync(limit.Token);
        try
        {
            RequireIdle(project.Id);
            if (Project(project.Id).Draft != project.Draft)
                throw new InvalidOperationException("The draft changed. Reopen the speaker review.");
            // A second tab may have populated the cache while this one waited.
            if (await SpeakerModel.CachedAsync(cache, revision, review.Input, limit.Token) is { } saved)
                return Explain(saved);
            await modelSlot.WaitAsync(limit.Token);
            try
            {
                if (local != null)
                    return Explain(await SpeakerModel.AskAsync(local, cache, revision, review.Input, limit.Token));
                using var scope = services.CreateScope();
                var provider = Writer(scope);
                if (!provider.Enabled) return null;
                await EnsureDatabaseAsync(limit.Token);
                return Explain(await SpeakerModel.AskAsync(provider, cache, revision, review.Input, limit.Token));
            }
            finally { modelSlot.Release(); }
        }
        finally { gate.Release(); }
    }
}
