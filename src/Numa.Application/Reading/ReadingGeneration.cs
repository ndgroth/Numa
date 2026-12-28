using System.Security.Claims;
using Numa.Core;

namespace Numa.Web.Services;

public enum GenerationMode { Authored, Hybrid, FullyDynamic }

public sealed record GenerationSettings(GenerationMode Mode, int TurnLimitCents, int ReadingLimitCents)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Explicit { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool DiscoverActions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReviewMemories { get; init; }
    public const int MaximumReadingLimitCents = 10_000;
    public static GenerationSettings Authored { get; } = new(GenerationMode.Authored, AiCreditAccess.PromptLimitCents, 500);

    internal bool Valid() => Enum.IsDefined(Mode) && (!(Explicit || DiscoverActions || ReviewMemories) || Mode == GenerationMode.FullyDynamic) &&
        TurnLimitCents is > 0 and <= AiCreditAccess.PromptLimitCents &&
        ReadingLimitCents is > 0 and <= MaximumReadingLimitCents;

    // Permission to attempt a turn. The resolver still checks the exact
    // action, visible passage and speaker before asking for any writing.
    internal bool Allows(Reading state, TurnSubmission submission, string? request)
    {
        if (Mode == GenerationMode.Authored || !Valid() || submission.ChoosingPersona ||
            submission.Intervention != null || ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful)
            return false;
        if (request is null)
            return Mode == GenerationMode.FullyDynamic && submission.ActionId is not null and not ReaderDetours.ContinueChapter;
        if (submission.ChangeEnvironment) return request != EnvironmentPrompt.Reset;
        return submission.DialogueTarget != null || ReaderActions.IsStoryPrompt(request) ||
            request.StartsWith("direct:", StringComparison.OrdinalIgnoreCase);
    }
}

public sealed partial class ReaderLibrary
{
    public bool UsesLocalWriting => writer.UsesLocalWriting;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Check the current account before authorizing automatic charges.")]
    private async Task RequireGenerationAccountAsync(string owner)
    {
        var principal = (await identity.GetAuthenticationStateAsync()).User;
        if (creditAccess is null || !principal.HasClaim("numa.account", "true") ||
            principal.FindFirstValue(ClaimTypes.NameIdentifier) != owner)
            throw new AiCreditsException("Sign in to manage Live AI for this reading.");
    }

    public async Task<long> ReadingSpendAsync(Guid id)
    {
        var owner = await OwnerAsync();
        await RequireGenerationAccountAsync(owner);
        return await creditAccess!.ReadingSpendAsync(owner, id);
    }

    public async Task<ReadingView> SetGenerationAsync(Guid id, int revision, GenerationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.Valid()) throw new InvalidOperationException("Choose a valid mode and spending limits.");
        var owner = await OwnerAsync();
        await RequireGenerationAccountAsync(owner);
        // Serialize a change of consent with the entire paid operation, including
        // calls made before its final optimistic write.
        await using var lease = await creditAccess!.TryLockAsync(owner, id)
            ?? throw new InvalidOperationException("Another choice is being saved for this reading. Try again shortly.");
        var row = await store.GetAsync(owner, id, KnownRun);
        var published = await ForReadingAsync(catalog.For(row.Save));
        if (revision >= 0 && row.Revision - revision is 0 or 1 &&
            (row.Save.Generation ?? GenerationSettings.Authored) == settings)
            return View(published, row);
        CheckRevision(row, revision);
        if (settings.Explicit && row.Save.Generation?.Explicit!=true)
        {
            if (!ExpansionPresentation.Available(published))
                throw new InvalidOperationException("This edition has no approved adult passages to expand.");
            if (!await writer.ExpansionReadyAsync())
                throw new InvalidOperationException("Explicit prose is unavailable. The server needs two compatible adult text routes in OpenRouter.");
        }
        return await SaveAsync(owner, published, row.Save with { Generation = settings }, revision);
    }

    private async Task<(SavedRun Save, string? Notice)> ResolveTurnAsync(string owner, PublishedBook book, SavedRun save,
        TurnSubmission submission, string? request, bool oneShot, Action<string> stage)
    {
        var settings = save.Generation ?? GenerationSettings.Authored;
        if (oneShot && settings.Mode != GenerationMode.Authored)
            throw new AiCreditsException("A single paid prompt is only available in Authored mode.");
        var automatic = creditAccess != null && settings.Allows(save.State, submission, request);
        if (automatic || oneShot) await RequireGenerationAccountAsync(owner);
        if (automatic && submission.Id == Guid.Empty)
            throw new AiCreditsException("Reload the reading before using automatic Live AI.");

        Task<SavedRun> Advance(StoryWriter? active, GenerationMode? mode = null)
        {
            StoryWriter? RequestWriter()
            {
                if (mode != null && active is { Enabled: false })
                    throw new AiCreditsException("Live AI is currently unavailable.");
                return active;
            }
            StoryWriter? DetourWriter(SavedRun current, string? actionId, string? input)
            {
                if (creditAccess != null && active == null && ReaderDetours.WantsChapter(current, actionId, input))
                    throw new AiCreditsException("Choose a saved action for free, or select Live AI and submit the next chapter prompt.");
                return input == null ? active : RequestWriter();
            }
            var turn = new ReaderTurn(RequestWriter, ChoicesAsync, DetourWriter, store as IWorldSearch, localInterpreter,
                stage, exchangeReader, conductReader);
            return turn.AdvanceAsync(book, save, submission, request, mode, DisplayPage, livePrompt: oneShot);
        }

        if (!automatic)
        {
            using var approval = oneShot ? creditAccess!.Authorize(owner, submission.Id, AiCreditAccess.PromptLimitCents) : null;
            if (oneShot && !writer.Enabled)
                throw new AiCreditsException("Live AI is currently unavailable. Try a prepared choice or submit without live AI.");
            return (await Advance(creditAccess == null || oneShot ? writer : null), null);
        }

        try
        {
            using var approval = creditAccess!.AuthorizeReading(owner, submission.Id, settings.TurnLimitCents,
                save.State.Id, settings.ReadingLimitCents);
            var resolved=await Advance(writer, settings.Mode);
            if (settings.Explicit && !SuppressExpansion && submission is { Intervention:null,ChoosingPersona:false,ChangeEnvironment:false,DialogueTarget:null } &&
                ExpansionPresentation.OnTurn(book,save,resolved) is {} passage)
                return await ExpandPassageAsync(book,resolved,passage);
            return (resolved,null);
        }
        catch (AiCreditsException failure)
        {
            // A reservation can be denied on the review after a draft was paid
            // for. Discard the draft and resolve from the unchanged reading
            // outside the approval scope. Only a locally valid turn can commit.
            if (ReaderDetours.WantsChapter(save, submission.ActionId, request)) throw;
            try
            {
                return (await Advance(null), $"{failure.Message} Used the book’s local response for this turn.");
            }
            catch (InvalidOperationException error) when (error is not ClarificationNeeded)
            {
                throw new AiCreditsException($"{failure.Message} This request could not be completed offline.");
            }
        }
    }
}
