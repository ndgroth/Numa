using Numa.Core;

namespace Numa.Web.Services;

// Host policy supplies the writer and menu. Applying, rendering and auditing
// a turn use the same path for a persisted reading and an editorial preview.
public sealed class ReaderTurn(
    Func<StoryWriter?> writerForRequest,
    Func<PublishedBook, Reading, string?, Task<List<ChoiceCard>>> menuForScene,
    Func<SavedRun, string?, string?, StoryWriter?> writerForDetour,
    IWorldSearch? search = null,
    ILocalActionInterpreter? localInterpreter = null,
    Action<string>? stage = null, IExchangeReader? exchangeReader = null, IConductReader? conductReader = null)
{
    internal bool PrepareNarrationOnly { get; init; }
    internal Action<Reading>? PreviewNext { get; init; }
    internal Action<ArrivalWork>? DeferReview { get; init; }

    internal static SavedRun Open(PublishedBook published, Reading state, List<ChoiceCard> menu)
    {
        var scene = published.Scene(state.SceneId);
        var opening = new Moment(scene.Title, scene.Id, scene.Location, scene.Chapter, state.Minute, [.. state.Facts],
            ReaderActions.Opening(scene, state), PassageLayout.Illustration(scene, state), null, "authored", menu, scene.ViewpointId,
            [.. state.PersonalItems], [.. state.CharacterMemories], [.. state.CharacterBeliefs], [.. state.CharacterTraits])
            { ArrivalIndex = SceneContinuity.ArrivalIndex(scene, state), ChangedClaims = SceneContinuity.ChangedClaims(scene, state) };
        return new(state, published.Digest, [CharacterReading.Open(published, state, opening)], []);
    }

    public static bool OffersViewpoint(PublishedBook book, SavedRun reading, string? actionId)
    {
        if (actionId is null || reading.Moments[^1].Detour is not null) return false;
        var scene = book.Scene(reading.State.SceneId);
        return PovChoices.ForOpening(book.Book, scene).Concat(SourceReading.SectionViewpoints(book.Book, scene.At(reading.State)))
            .Any(role => role.Action.Id == actionId);
    }

    public async Task<SavedRun> AdvanceAsync(PublishedBook book, SavedRun save, TurnSubmission submission, string? request,
        GenerationMode? automatic = null, ChoicePage? page = null, bool livePrompt = false,
        CancellationToken token = default)
    {
        var (_, _, actionId, choosingPersona, dialogueTarget, intervention) = submission;
        var environment = submission.ChangeEnvironment;
        var before = save.State;
        var origin = book.Scene(before.SceneId);
        if (environment && (actionId != null || dialogueTarget != null || intervention != null ||
            submission.DialogueMode != null || request == null))
            throw new InvalidOperationException("Describe one change to the environment.");
        if (intervention != null && (request != null || dialogueTarget != null))
            throw new InvalidOperationException("Choose a supplied intervention.");

        // Only the saved menu is allowed to assume a completed section.
        // Related actions from a notebook need the reader's actual position.
        var related = submission.RelatedLabel != null;
        save = SourceReading.ForInput(book, save, submission.SourcePart, intervention, actionId,
            custom: request != null || related, requiresEnd: dialogueTarget != null || environment || related);
        // Intermediate source decisions stay local even when the reading
        // has automatic writing enabled.
        bool writable=book.Book.AuthorPolicy==null || AuthorialIntegrity.CanRewrite(book.Book,origin);
        StoryWriter? RequestWriter() => !writable || automatic != null && SourceReading.CurrentCut(save) != null ? null : writerForRequest();
        var current = save.Moments[^1];
        SavedRun Audit(SavedRun candidate) => ReaderActions.Audit(book, before, candidate);
        Task<List<ChoiceCard>> LocalMenu(PublishedBook edition, Reading state) => menuForScene(edition, state, null);

        var available = StoryEngine.Available(book.Book, before);
        if (SourceReading.CurrentCut(save) == null)
            available = ReadingControls.AfterInterventions(origin, available);
        var fullPool = available;
        if (page != null && !choosingPersona && !environment && dialogueTarget == null && intervention == null)
            available = page.Available(book, save, available, actionId, request);
        await CreativePermission.CheckAsync(book.Book,origin,before,submission,request,available,token);
        if (SourceReading.CurrentCut(save) == null && !environment && intervention == null && !choosingPersona && actionId == null &&
            await ReaderDetours.TryWorldSpeechAsync(book, before, dialogueTarget, request, submission.DialogueMode, RequestWriter) is { } spoken)
            return Audit(await ReaderDetours.WorldMomentAsync(book, save, spoken, request, LocalMenu));

        ReaderActions.CheckDetour(save, environment || dialogueTarget != null || intervention != null);
        if (available.Count == 0 && current.Detour is null)
            throw new InvalidOperationException("This reading has reached an ending.");
        if (!environment && !related && !choosingPersona && dialogueTarget is null && intervention is null &&
            request is null && actionId is not null && !available.Any(a => a.Id == actionId) &&
            ReadingGeography.TryWalk(book, save, origin, actionId) is { } walked)
            return Audit(await ReaderDetours.WorldMomentAsync(book, save, walked, null, LocalMenu));
        if (choosingPersona && !OffersViewpoint(book, save, actionId))
            throw new InvalidOperationException("That character is unavailable here.");
        if (intervention is int offset) SourceReading.CheckAction(origin, current, offset, actionId);
        if (submission.RelatedLabel is { } label)
        {
            if (request != null || choosingPersona || intervention != null || dialogueTarget != null || environment ||
                current.Detour != null || SourceReading.CurrentCut(save) != null)
                throw new InvalidOperationException("Choose an available action.");
            // Recreate the same public choices against the current saved reading.
            // The original menu remains the record of what was suggested.
            var decisions = MenuComposer.Decisions(book.Book, before, current.Menu ?? MenuComposer.Local(book, before), available);
            if (!ReaderSubjects.AdditionalChoices(book.Book, origin.At(before), before, available, decisions)
                .Any(c => c.Id == actionId && c.Label == label))
                throw new InvalidOperationException("That action is no longer available.");
            current = current with { Menu = decisions };
        }
        else if (intervention is null && !choosingPersona && request is null && current.Menu is { } offered)
        {
            var decisions = current.Detour is null ? MenuComposer.Decisions(book.Book, before, offered, available) : offered;
            if (current.Detour == null && actionId?.StartsWith("report-",StringComparison.Ordinal) == true &&
                !decisions.Any(c => c.Id == actionId) && offered.FirstOrDefault(c => c.Id == actionId) is { } old &&
                ReaderActions.SavedQuestion(available,old) is { } question)
                actionId = question.Id;
            var navigation = current.Detour is null && available.Any(a => a.Id == actionId && ReadingControls.PassageLink(a));
            if (!navigation && !decisions.Any(choice => choice.Id == actionId) &&
                !OffersMapJourney(book, save, available, actionId))
                throw new InvalidOperationException("That suggestion is not on the current page.");
            current = current with { Menu = decisions };
        }

        string? returnAction = null;
        if (!environment && dialogueTarget is null && (current.Detour is not null || actionId == ReaderDetours.FollowDetour))
        {
            returnAction = ReaderDetours.SelectReturn(book,save,actionId,request);
            if (returnAction == null)
                return Audit(await ReaderDetours.ContinueAsync(writerForDetour(save, actionId, request), save, book, request, actionId, LocalMenu));
            // Only the selected first move enters the ordinary transition path.
            actionId = returnAction;
        }

        stage?.Invoke("start");
        StoryAction action;
        ActionSequence? plan = null;
        Reading next;
        if (environment)
            (action, next) = await ReaderActions.ChangeEnvironmentAsync(book, save, request!, RequestWriter);
        else if (dialogueTarget is not null)
            (action, next) = await ReaderActions.SpeakAsync(book, save, dialogueTarget, request ?? "", RequestWriter, submission.DialogueMode);
        else if (request is not null && returnAction == null)
        {
            var resolved = await ReaderActions.CustomTurnAsync(book, save,
                available.Where(a => !ReadingControls.Utility(a)).ToList(), request, RequestWriter, search, localInterpreter);
            if (resolved.Detour is { } detour)
                return Audit(await ReaderDetours.RecordAsync(save, book, LocalMenu, detour, detour.Title, detour.Passage, request, false));
            (action, next, plan) = (resolved.Action!, resolved.State!, resolved.Sequence);
            intervention = SourceReading.CurrentCut(save);
        }
        else
        {
            (action, next) = ReaderActions.ApplyChoice(book.Book, before, available,
                actionId ?? throw new InvalidOperationException("Choose an action."), intervention, current);
        }
        // The ordinary resolver establishes the exact target and the fallback
        // before any paid work. A reviewed result replaces that tentative turn
        // from the same immutable starting point. Only one turn is recorded.
        if (action.SourceUse?.InferenceEvidence != null && !action.IsConcept && plan == null &&
            (automatic == GenerationMode.FullyDynamic || livePrompt && request != null) &&
            submission.Id != Guid.Empty && !related && !choosingPersona && current.Detour == null &&
            intervention == null && SourceReading.CurrentCut(save) == null && page?.Remainder(book, save) == null &&
            (request == null ? actionId == action.Id : StoryEngine.MatchAction(available, request) == action.Id) &&
            ReadingConcepts.CanInfer(book.Book, origin.At(before), before, action))
        {
            var passage = SceneContinuity.Passage(origin, before);
            if (passage.Length <= 1800 && PassageLayout.VisibleText(book, save).Contains(passage, StringComparison.Ordinal) &&
                RequestWriter() is { Enabled: true } reviewer &&
                await reviewer.InferItemAsync(book, save, action, passage) is { } reviewed)
                (action, next) = ReadingConcepts.CommitItem(book.Book, before, reviewed, passage);
        }
        if (action.WorldAction != null)
            return Audit(await ReaderDetours.WorldMomentAsync(book, save, next, request, LocalMenu));

        // Only a delivered free-form opening may receive fresh wording.
        // Suggested follow-ups, scripted replies and other modes stay local.
        if (action.Id=="speak-to-character" && request!=null && plan==null &&
            automatic==GenerationMode.FullyDynamic && submission.Id!=Guid.Empty &&
            save.Generation is { Mode:GenerationMode.FullyDynamic } settings && settings.Valid() &&
            !related && !choosingPersona && current.Detour==null && intervention==null &&
            SourceReading.CurrentCut(save)==null && page?.Remainder(book,save)==null &&
            SocialDynamics.Transcript(next) is { Exchange:{Rule:0,Stage:"opening"},ActorId:{} listener } &&
            RequestWriter() is { Enabled:true } composer)
            next=await composer.ComposeDemandReplyAsync(book,save,next,listener);

        if (action.Interaction is { Mode.Signal: false } contact && plan == null &&
            automatic == GenerationMode.FullyDynamic && submission.Id != Guid.Empty &&
            save.Generation is { Mode: GenerationMode.FullyDynamic, DiscoverActions: true } &&
            !related && !choosingPersona && current.Detour == null && intervention == null &&
            SourceReading.CurrentCut(save) == null && page?.Remainder(book,save) == null &&
            (request == null ? actionId == action.Id : StoryEngine.MatchAction(available,request) == action.Id) &&
            SocialInteractions.BeforeReply(next,action) is { } speaking && RequestWriter() is { Enabled:true } writer)
        {
            var partner = origin.At(speaking).People.Single(p => p.Id == contact.Target);
            if (await writer.ReactionAsync(book,speaking,partner,contact.Words) is { } answer)
                next = SocialInteractions.WithReviewedReply(book.Book,next,action,answer);
        }

        var destination = book.Scene(next.SceneId);
        // The moment stores the final menu. An earlier marker may instead have
        // its own decisions, or only viewpoint links and no decisions at all.
        if (save.Input?.Choices is { } markerChoices)
            current = current with { Menu = [.. markerChoices] };
        else if (page != null && current.Menu is { Count: > 0 } displayed &&
            ChoicePage.Project(book, save, fullPool) is { } windows)
        {
            // A typed action or conversation can leave the passage early.
            // Record only options visible on that page as offered or skipped.
            current = current with { Menu = displayed.Where(c => !windows.TryGetValue(c.Id, out var window) ||
                window.Overlaps(page.Start, page.End)).ToList() };
        }
        var observed = intervention == null && !choosingPersona && LiteraryArrival.Observed(book,save,origin,page);
        next = ReaderActions.RememberMenu(next,current,observed,
            observed ? PerspectiveHistory.Observed(book.Book,origin,before) : (ushort)0);
        stage?.Invoke("resolve");
        var (text, source, speech) = await ReaderActions.RenderAsync(book, save, action, next, plan?.Next ?? request,
            () => intervention is null && automatic != GenerationMode.Hybrid ? RequestWriter() : null,
            fullyDynamic: automatic == GenerationMode.FullyDynamic);
        // A preview ends before character observations and arrival analysis.
        // A caller can plan the next local decision, never commit this projection.
        if (PrepareNarrationOnly)
        {
            PreviewNext?.Invoke(next);
            return save;
        }
        var sourceOffset = next.SceneId == before.SceneId ? intervention : null;
        var changes = SceneContinuity.ChangedClaims(destination, next);
        int? readThrough = null;
        ChapterExcerpt? narration = null;
        if (origin.ReplyReturn is { } reply && next.SceneId == reply.SourceId && origin.Actions.Any(a => a.Id == action.Id))
        {
            // Only the quoted answer changes. Its dialogue tag and the remaining
            // chapter stay attached, even when the new line is a different length.
            sourceOffset = reply.End;
            var opening = SceneContinuity.SavedOpening(destination, null, changes);
            text += opening.Passage[opening.Position(reply.End)..];
        }
        else if (sourceOffset is int remaining) text = SourceReading.ResumeAfter(text, destination, remaining, changes);
        else if (next.SceneId == before.SceneId && next.Environment == null && next.Branch == null &&
            changes is null && SceneContinuity.ArrivalIndex(destination, next) == null &&
            page?.Remainder(book, save) is { } paused)
        {
            readThrough = paused.Through;
            sourceOffset = paused.Offset;
            if (current.Narration is { } link) narration = new(link.SceneId, text.Length + 2);
            text += "\n\n" + paused.Remainder;
        }
        stage?.Invoke("render");
        if (submission.Id != Guid.Empty && !choosingPersona && current.Detour == null && intervention == null &&
            !environment && plan == null && origin.ViewpointId == destination.ViewpointId &&
            CreativePermission.Profiles(book.Book,origin) && CreativePermission.Profiles(book.Book,destination))
        {
            var exchange = !related && origin.Id == destination.Id &&
                next.CharacterMemories.Count > 0 && next.CharacterMemories[^1].Revision == next.Revision;
            var conduct = source is "authored" or "reader" && !ReadingControls.Utility(action);
            if (DeferReview != null && save.Generation?.ReviewProfiles == true)
            {
                // Only the confirmed, delivered event may go to the selected model.
                // Do not also run the ordinary inline analyzer on this event.
                if (exchange && ProfileTimeline.Delivered(book.Book,next) != null)
                    DeferReview(ArrivalWork.Exchange);
                else if (conduct && ExchangeAnalysis.CanObserveConduct(book.Book,next,text))
                    DeferReview(ArrivalWork.Conduct);
            }
            else
            {
                if (exchangeReader != null && exchange)
                    next = await ExchangeAnalysis.ObserveAsync(book.Book, next, exchangeReader, token);
                if (conductReader != null && conduct)
                    next = await ExchangeAnalysis.ConductAsync(book.Book, next, text, conductReader, token);
                next = ProfileTimeline.RecordImpressions(book.Book, before, next);
            }
        }
        // A prompt belongs to the character who acted. It cannot authorize
        // sending the next viewpoint's private context to a menu provider.
        var personalize = automatic == null && intervention is null && origin.ReplyReturn == null &&
            origin.ViewpointId == destination.ViewpointId && ReaderActions.CanPersonalize(request, action);
        var menu = await menuForScene(book, next, personalize ? request : null);
        stage?.Invoke("menu");
        var moment = new Moment(action.Label, destination.Id, destination.Location, destination.Chapter, next.Minute,
            [.. next.Facts], text, PassageLayout.Illustration(destination, next), request, source, menu, origin.ViewpointId,
            [.. next.PersonalItems], [.. next.CharacterMemories], [.. next.CharacterBeliefs], [.. next.CharacterTraits])
        {
            GeneratedSpeech = speech, ArrivalIndex = SceneContinuity.ArrivalIndex(destination, next),
            ChangedClaims = changes, SourceOffset = sourceOffset, Narration = narration,
            Sequence = ActionSequence.After(book.Book, current.Sequence, plan, origin, destination, action, before, next)
        };
        moment = CharacterReading.Open(book, next, moment, action);
        var updated = save with { State = next, Moments = SourceReading.Append(save, moment, origin, intervention) };
        if (origin.Id != destination.Id && origin.ViewpointId == destination.ViewpointId && !choosingPersona)
            updated = LiteraryArrival.OnArrival(book,updated,destination);
        // This is a separate, explicit per-reading opt-in. Never infer on
        // opening, menu display, a partial page, or a switch of viewpoint.
        if (automatic == GenerationMode.FullyDynamic && submission.Id != Guid.Empty &&
            save.Generation is { Mode: GenerationMode.FullyDynamic } automaticSettings &&
            (automaticSettings.DiscoverActions || automaticSettings.ReviewMemories) &&
            plan == null && intervention == null && !related && !choosingPersona && !environment &&
            dialogueTarget == null && current.Detour == null && origin.ViewpointId == destination.ViewpointId &&
            origin.Id != destination.Id && origin.Interventions.Count == 0 &&
            page?.Remainder(book,save) == null &&
            !before.Turns.Any(t => t.FromSceneId == destination.Id || t.SceneId == destination.Id))
            updated = await ReaderConnections.DiscoverAsync(book,updated,RequestWriter,
                DeferReview == null ? null : () => DeferReview(ArrivalWork.Memory));
        if (readThrough != null) updated.Moments[^2] = current with { ReadThrough = readThrough };
        if (personalize && plan is null && !environment && action.Id != "speak-to-character" &&
            !destination.Ending && origin.ViewpointId == destination.ViewpointId && updated.Moments.Count >= 3 &&
            RequestWriter() is { } proposer)
        {
            updated = await ReaderDetours.OfferConsequenceAsync(proposer, book, updated);
            stage?.Invoke("consider-detour");
        }
        return Audit(updated);
    }

    private static bool OffersMapJourney(PublishedBook book, SavedRun save, IReadOnlyList<StoryAction> available, string? actionId) =>
        actionId is not null && save.Moments[^1].Detour is null && SourceReading.CurrentCut(save) is null &&
        book.Geography?.Destination(save.State.SceneId, actionId) is not null && available.Any(action => action.Id == actionId);
}
