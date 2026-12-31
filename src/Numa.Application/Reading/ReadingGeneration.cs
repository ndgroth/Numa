using System.Security.Claims;
using Numa.Core;

namespace Numa.Web.Services;

internal static class ReadingPermissions
{
    // Permission to attempt a turn. The resolver still checks the exact
    // action, visible passage and speaker before asking for any writing.
    internal static bool Allows(this GenerationSettings settings, Reading state, TurnSubmission submission, string? request)
    {
        if (settings.Mode == GenerationMode.Authored || !settings.Valid() || submission.ChoosingPersona ||
            submission.Intervention != null || ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful)
            return false;
        if (request is null)
            return settings.Mode == GenerationMode.FullyDynamic && submission.ActionId is not null and not ReaderDetours.ContinueChapter;
        if (submission.ChangeEnvironment) return request != EnvironmentPrompt.Reset;
        return submission.DialogueTarget != null || ReaderActions.IsStoryPrompt(request) ||
            request.StartsWith("direct:", StringComparison.OrdinalIgnoreCase);
    }
}

public sealed partial class ReaderLibrary
{
    public bool UsesLocalWriting => writer.DefaultWritingIsLocal;
    public bool IsLocalWriting(GenerationSettings settings) =>
        settings.Model == null ? UsesLocalWriting : settings.Model == ReadingModelOption.LocalId;

    public async Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync()
    {
        await RequireGenerationAccountAsync(await OwnerAsync());
        return await writer.ReadingModelsAsync();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Check the current account before authorizing automatic charges.")]
    private async Task<int> RequireGenerationAccountAsync(string owner)
    {
        var principal = (await identity.GetAuthenticationStateAsync()).User;
        if (creditAccess is null || !principal.HasClaim("numa.account", "true") ||
            principal.FindFirstValue(ClaimTypes.NameIdentifier) != owner)
            throw new AiCreditsException("Sign in to manage Live AI for this reading.");
        return ReaderSession.PasswordVersion(principal);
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
        revision=await BeforeMutationAsync(owner,id,revision);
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
        if (settings.Model is { } model &&
            !(await writer.ReadingModelsAsync()).Any(option => option.Id == model))
            throw new InvalidOperationException("This model is unavailable. Choose another model or use the default.");
        if (settings.Explicit && row.Save.Generation?.Explicit!=true)
        {
            if (!ExpansionPresentation.Available(published))
                throw new InvalidOperationException("This edition has no approved adult passages to expand.");
            if (!await writer.ExpansionReadyAsync())
                throw new InvalidOperationException("Explicit prose is unavailable. The server needs two compatible adult text routes in OpenRouter.");
        }
        return await SaveAsync(owner, published, row.Save with { Generation = settings }, revision);
    }

    private async Task<(SavedRun Save, string? Notice, bool Reused)> ResolveTurnAsync(string owner, PublishedBook book, SavedRun save,
        TurnSubmission submission, string? request, bool oneShot, Action<string> stage, Action<ArrivalWork,int> defer)
    {
        var settings = save.Generation ?? GenerationSettings.Authored;
        if (oneShot && settings.Mode != GenerationMode.Authored)
            throw new AiCreditsException("A single paid prompt is only available in Authored mode.");
        var automatic = creditAccess != null && settings.Allows(save.State, submission, request);
        var accountVersion=automatic || oneShot ? await RequireGenerationAccountAsync(owner) : -1;
        void DeferReview(ArrivalWork work) => defer(work,accountVersion);
        var canDefer=KnownRun != null || arrivals != null;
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
                stage, exchangeReader, conductReader)
            {
                DeferReview = canDefer && settings.Model != null && mode == GenerationMode.FullyDynamic
                    ? DeferReview : null
            };
            return turn.AdvanceAsync(book, save, submission, request, mode, DisplayPage, livePrompt: oneShot);
        }

        if (!automatic)
        {
            using var approval = oneShot ? creditAccess!.Authorize(owner, submission.Id, AiCreditAccess.PromptLimitCents) : null;
            if (oneShot && !writer.Enabled)
                throw new AiCreditsException("Live AI is currently unavailable. Try a prepared choice or submit without live AI.");
            return (await Advance(creditAccess == null || oneShot ? writer : null), null, false);
        }

        try
        {
            using var approval = creditAccess!.AuthorizeReading(owner, submission.Id, settings.TurnLimitCents,
                save.State.Id, settings.ReadingLimitCents, settings.Model);
            if (settings.Model == ReadingModelOption.LocalId && !writer.UsesLocalWriting)
                throw new AiCreditsException("Local writing is unavailable.");
            var prepared = Preparation != null && settings is { PrepareChoices:true, Model:ReadingModelOption.LocalId } && request == null
                ? await Preparation.TakeAsync(new(owner,save.State.Id,submission.Revision,book.Digest,settings,
                    writer.LocalWritingModel,submission.SourcePart,DisplayPage == null ? null : (DisplayPage.Start,DisplayPage.End)),
                    submission.ActionId,() =>
                    {
                        if (ReadingWork.Current is { } job) job.WaitedForDraft=true;
                        Progress?.Invoke(ReadingStage.FinishingPassage);
                    }) : null;
            var active = writer.ForReading(book,save);
            var resolved=await Advance(prepared == null ? active : active.ForPreparation(prepared,default), settings.Mode);
            if (settings.Explicit && !SuppressExpansion && submission is { Intervention:null,ChoosingPersona:false,ChangeEnvironment:false,DialogueTarget:null } &&
                ExpansionPresentation.OnTurn(book,save,resolved) is {} passage)
            {
                var (expanded,notice) = await ExpandPassageAsync(book,resolved,passage);
                return (expanded,notice,prepared?.Reused==true);
            }
            resolved = await ReadingIntelligence.OnChoiceAsync(writer,book,save,resolved,submission,canDefer,DeferReview);
            return (resolved,null,prepared?.Reused==true);
        }
        catch (AiCreditsException failure)
        {
            // A reservation can be denied on the review after a draft was paid
            // for. Discard the draft and resolve from the unchanged reading
            // outside the approval scope. Only a locally valid turn can commit.
            if (ReaderDetours.WantsChapter(save, submission.ActionId, request)) throw;
            try
            {
                return (await Advance(null), $"{failure.Message} Used the book’s local response for this turn.", false);
            }
            catch (InvalidOperationException error) when (error is not ClarificationNeeded)
            {
                throw new AiCreditsException($"{failure.Message} This request could not be completed offline.");
            }
        }
    }
}
