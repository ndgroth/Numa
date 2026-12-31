using Numa.Core;

namespace Numa.Web.Services;

public sealed class UnmatchedAction(bool reviewed,string? explanation=null) : InvalidOperationException(explanation ?? (reviewed
    ? "I couldn't verify that action here. Name one action and its target, or choose a suggestion."
    : "I couldn't match that request offline. Name one action and its target, or choose a suggestion."))
{
    public bool Reviewed { get; }=reviewed;
}

public static class ReaderActions
{
    internal static bool IsStoryPrompt(string? request) =>
        !string.IsNullOrWhiteSpace(request) && !ReaderIntentions.IsControl(request) &&
        request!=ReaderPlans.ShowFollowUps && !request.StartsWith("correct:",StringComparison.OrdinalIgnoreCase);

    public static bool CanPersonalize(string? request,StoryAction action) =>
        IsStoryPrompt(request) && !action.IsReaderControl && !action.IsConcept && action.SourceUse?.InferenceEvidence == null &&
        !action.IsReplyFollowUp && !action.IsConversation &&
        !EncounterMemory.IsReflection(action);

    public static ChoiceCard? SpokenChoice(IReadOnlyList<ChoiceCard> visible, int index, string label) =>
        index >= 0 && index < StoryEngine.MaximumSuggestions && index < visible.Count &&
        visible[index].Label.Trim() == label ? visible[index] : null;

    internal static (StoryAction Action, Reading State) ApplyChoice(BookEdition book, Reading state,
        IReadOnlyList<StoryAction> available, string actionId, int? sourceThrough, Moment? moment = null)
    {
        var action = SavedChoice(available, moment, actionId);
        return (action, StoryEngine.Apply(book, state, action.Id, sourceThrough));
    }

    public static StoryAction SavedChoice(IReadOnlyList<StoryAction> available, Moment? moment, string? actionId)
    {
        if (available.FirstOrDefault(a=>a.Id == actionId) is { } exact) return exact;
        if (moment?.Menu?.FirstOrDefault(c=>c.Id == actionId) is { } saved &&
            SavedQuestion(available,saved) is { } question) return question;
        throw new InvalidOperationException("That action is unavailable here.");
    }

    internal static StoryAction? SavedQuestion(IReadOnlyList<StoryAction> available, ChoiceCard saved)
    {
        // Earlier question IDs used the respondent's private revision. Rebind
        // only an already displayed question to its still eligible equivalent.
        if (!saved.Id.StartsWith("report-",StringComparison.Ordinal)) return null;
        StoryAction? match = null;
        foreach (var choice in available)
        {
            if (choice.Account is not { Basis:"question", HeardBy:[var recipient] } account ||
                choice.Label != saved.Label && !choice.Aliases.Contains(saved.Label)) continue;
            var prefix = $"report-{recipient}-ask-";
            var suffix = "-" + account.Topic;
            if (!choice.Id.StartsWith(prefix,StringComparison.Ordinal) || !saved.Id.StartsWith(prefix,StringComparison.Ordinal) ||
                !saved.Id.EndsWith(suffix,StringComparison.Ordinal) || saved.Id.Length <= prefix.Length + suffix.Length ||
                !int.TryParse(saved.Id.AsSpan(prefix.Length, saved.Id.Length-prefix.Length-suffix.Length),
                    System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _)) continue;
            if (match != null) return null;
            match = choice;
        }
        return match;
    }

    public static SavedRun Audit(PublishedBook book, Reading before, SavedRun candidate)
    {
        var moment=candidate.Moments[^1];
        if (moment.SceneId!=candidate.State.SceneId || moment.Minute!=candidate.State.Minute ||
            moment.Menu?.Count>StoryEngine.MaximumSuggestions)
            throw new InvalidOperationException("The saved passage does not match the proposed turn.");
        var state=StoryAudit.Check(book.Book,before,candidate.State,moment.Detour!=null);
        CreativePermission.Validate(book.Book,before,state);
        state=ProfileTimeline.SealObservation(before,state);
        if (moment.Request!=null)
        {
            var turns=state.Turns.ToList();
            turns[^1]=turns[^1] with { Typed=true };
            state=state with { Turns=turns };
        }
        return candidate with { State=state, Input=null };
    }

    public static void CheckDetour(SavedRun save, bool requiresMainScene)
    {
        if (save.Moments[^1].Detour is not { } detour) return;
        if (detour.Ending) throw new InvalidOperationException("This reading has reached an ending.");
        if (requiresMainScene) throw new InvalidOperationException("That action belongs to a different passage.");
    }

    public static string Opening(Scene scene, Reading state) =>
        Append(SceneContinuity.Passage(scene,state),WorldRules.Observations(scene,state).Concat(Discoveries(scene,state)));

    public static async Task<(StoryAction Action, Reading State)> ChangeEnvironmentAsync(PublishedBook book, SavedRun reading,
        string request, Func<StoryWriter?> writerForRequest)
    {
        var scene = book.Scene(reading.State.SceneId);
        if (!StoryEnvironment.Available(scene) || reading.Moments[^1].Detour is not null)
            throw new InvalidOperationException("Return to the main passage before changing the environment.");
        if (ReaderIntentions.Freedom(reading.State) == NarrativeFreedom.Faithful && request != EnvironmentPrompt.Reset)
            throw new InvalidOperationException("Choose Guided or Free to change the environment.");
        if (string.IsNullOrWhiteSpace(request) || request.Length > 600 || request.Any(char.IsControl))
            throw new InvalidOperationException("Describe an environment change in 1–600 characters.");
        var condition = await EnvironmentRequests.ResolveAsync(book,reading,request.Trim(),writerForRequest);
        return StoryEnvironment.Change(book.Book,reading.State,condition);
    }

    public static async Task<(StoryAction Action, Reading State)> SpeakAsync(PublishedBook book, SavedRun save,
        string target, string words, Func<StoryWriter?> writerForRequest, string? mode = null,bool reported=false)
    {
        if (save.Moments[^1].Detour is not null) throw new InvalidOperationException("Return to the encounter to speak to this character.");
        if (ReaderIntentions.Freedom(save.State) == NarrativeFreedom.Faithful) writerForRequest = () => null;
        var scene = book.Scene(save.State.SceneId).At(save.State);
        target = CharacterReality.Contact(scene,target);
        var channel = CharacterDialogue.ResolveMode(scene,target,mode);
        if (!CreativePermission.Dialogue(book.Book,scene,target))
            return CharacterDialogue.Speak(book.Book,save.State,target,words,null,channel.Id,false,reported);
        var reviewed = false;
        if (channel.Signal && !CharacterDialogue.EstablishedSignal(scene,words))
        {
            CharacterDialogue.Addressee(scene,target,words,channel.Id);
            CharacterDialogue.CheckDelivery(scene,save.State,target,words.Trim(),channel);
            if (writerForRequest() is { Enabled:true } reviewer)
                reviewed = await reviewer.CanSignalAsync(book,save,words);
        }
        var spoken = CharacterDialogue.Speak(book.Book,save.State,target,words,null,channel.Id,reviewed,reported);
        if (SocialDynamics.Transcript(spoken.State)?.Exchange!=null)
        {
            var listener=scene.People.Single(p=>p.Id==target);
            var options=SocialInteractions.ExchangeLines(book.Book,scene,spoken.State,listener);
            if (options.Count<2 || writerForRequest() is not { Enabled:true } artist) return spoken;
            var selected=await artist.SelectDemandReplyAsync(book,spoken.State,listener,words.Trim(),options);
            return (spoken.Action,SocialInteractions.SelectExchangeLine(book.Book,scene,spoken.State,listener,selected));
        }
        if (reported) return spoken;
        if (spoken.Action.Participation != null || SocialInteractions.Resolved(spoken.State,target) ||
            spoken.State.SituationHistory.Count != save.State.SituationHistory.Count ||
            !CharacterDialogue.CanReply(scene,spoken.State,target,out _)) return spoken;
        var partner = scene.People.Single(p => p.Id == target);
        var reaction = SocialInteractions.ReactToSpeech(book.Book,scene,save.State,spoken.State,partner,words,local:false);
        if (!ReferenceEquals(reaction,spoken.State)) return (spoken.Action,reaction);
        if (DiscreetAddress.Restricted(scene,spoken.State,target) || writerForRequest() is not { Enabled:true } writer)
            return (spoken.Action,SocialInteractions.ReactToSpeech(book.Book,scene,save.State,spoken.State,partner,words,local:true));
        var reply = await writer.ReactionAsync(book, spoken.State, partner, words, spokenOnly:true);
        if (reply?.Words is string line) return CharacterDialogue.WithReply(book.Book,spoken,partner.Id,line);
        // Respect deliberate silence. A rejected or unavailable draft can
        // only fall back to the same eligible local response as offline play.
        if (reply != null || !SocialInteractions.CanPhraseFallback(book.Book, scene, spoken.State, partner))
            return spoken;
        return (spoken.Action, SocialInteractions.ReactToSpeech(book.Book,scene,save.State,spoken.State,partner,words,local:true));
    }

    public static async Task<(StoryAction? Action, Reading? State, ReaderDetour? Detour, ActionSequence? Sequence)> CustomTurnAsync(PublishedBook book, SavedRun save,
        IReadOnlyList<StoryAction> available, string request, Func<StoryWriter?> writerForRequest, IWorldSearch? search = null,
        ILocalActionInterpreter? localInterpreter = null)
    {
        // Opening the follow-up list is navigation. Do not start a turn, record
        // a failed attempt or invoke a provider, even if the list has gone stale.
        if(request==ReaderPlans.ShowFollowUps)
        {
            var options=SourceReading.VisibleChoices(book,save,available).Where(a=>a.FollowUp!=null)
                .OrderBy(a=>save.Moments[^1].Menu?.Any(c=>c.Id==a.Id)==true)
                .Take(StoryEngine.MaximumSuggestions).Select(a=>a.Label).ToArray();
            if(options.Length==0 || save.Moments[^1].Detour!=null)
                throw new InvalidOperationException("There are no follow-up actions here.");
            throw new ClarificationNeeded(options,StoryEnvironment.French(book.Book) ?
                "Comment réagir aux changements récents ?" : "How do you respond to recent changes?");
        }
        bool marked=book.Scene(save.State.SceneId).Interventions.Count>0;
        try
        {
            var result=await ResolveCustomAsync(book,save,available,request,writerForRequest,search,localInterpreter);
            // A rephrasing or a queued instruction cannot accept terms on
            // behalf of either participant. Ask for the specific choice.
            if (result.Action is { Participation.Kind: "agreed" or "voluntary" or "resumed" } step &&
                StoryEngine.MatchAction(available,request) != step.Id)
                throw SuggestedInterpretation(available,step.Id);
            RequestReview.Emit(request,null,marked);
            return result;
        }
        catch(InvalidOperationException failure)
        {
            RequestReview.Emit(request,failure,marked);
            throw;
        }
    }

    private static async Task<(StoryAction? Action,Reading? State,ReaderDetour? Detour,ActionSequence? Sequence)> ResolveCustomAsync(
        PublishedBook book,SavedRun save,IReadOnlyList<StoryAction> available,string request,
        Func<StoryWriter?> writerForRequest,IWorldSearch? search,ILocalActionInterpreter? localInterpreter)
    {
        if (save.Input==null && book.Scene(save.State.SceneId).Interventions.Count>0)
            save=SourceReading.ForInput(book,save,null,null,null,custom:true,requiresEnd:false);
        available=SourceReading.VisibleChoices(book,save,available);
        var exact = StoryEngine.MatchAction(available,request);
        var named = exact != null || StoryEngine.NamesPreparedAction(book.Book,save.State,request);
        if (!named && CharacterDialogue.IsCommandReport(request))
        {
            var scene=book.Scene(save.State.SceneId).At(save.State);
            if (!ReaderIntentions.Available(scene,save.State))
                throw new InvalidOperationException("Choose a present listener in a character scene.");
            ReaderIntentions.CheckConstraints(ReaderIntentions.Capture(scene,save.State,available,request));
            var report=CharacterDialogue.ReportedRecipient(scene,save.State,request);
            // A complete answer to a pending question keeps its authored
            // interpretation. Addressed requests never become action queues.
            if (SocialDynamics.AnswerTarget(scene,save.State,request) is {} answerTo && answerTo.Target==report.Target)
            {
                var answerTurn=await SpeakAsync(book,save,answerTo.Target,answerTo.Words,writerForRequest,answerTo.Mode);
                return (answerTurn.Action,answerTurn.State,null,null);
            }
            var speech=await SpeakAsync(book,save,report.Target,request.Trim(),writerForRequest,report.Mode,reported:true);
            return (speech.Action,speech.State,null,null);
        }
        if (!named && ReaderConnections.Request(request))
        {
            var result = await ReaderConnections.CompareAsync(book,save,available,request,writerForRequest);
            return (result.Action,result.State,null,null);
        }
        if (!named && request.StartsWith("notice:",StringComparison.OrdinalIgnoreCase))
        {
            if (!ReaderPlans.CanMarkPhrase(book,save))
                throw new InvalidOperationException("Choose a phrase from a complete character passage in Free mode with space for an intention.");
            var notice = ReaderIntentions.Notice(book.Book,save.State,request[7..].Trim());
            return (notice.Action,notice.State,null,null);
        }
        if (!named && ReaderIntentions.NamesPendingReflection(book.Book,book.Scene(save.State.SceneId),save.State,request))
            throw new InvalidOperationException("That intention cannot be carried out yet.");
        if (!named && save.Moments[^1].Detour == null)
        {
            var displayed = save.Input?.Choices ?? save.Moments[^1].Menu;
            // Source passages are outside the ordinary intention parser. A
            // marker's numbered choices are local to the visible paragraph.
            if (save.Input != null && MenuReference.Parse(ReaderIntentions.Normalize(request)) is { } reference &&
                SocialDynamics.AnswerTarget(book.Scene(save.State.SceneId).At(save.State),save.State,request) == null)
                ReaderIntentions.ConfirmMenuReference(reference,available,displayed?.Select(c => c.Id).ToArray());
            bool OnMenu(StoryAction action) => displayed?.Any(c => c.Id == action.Id && c.Label == action.Label) == true;
            if (ReaderIntentions.Deliberation(book.Book,save.State,available,request,OnMenu) is { } deliberation)
                throw deliberation;
        }
        if (book.Book.FormatVersion >= 21 && !named)
        {
            if (CharacterReality.Query(book.Book,save.State,request) is { } analysis)
                return (analysis.Action,analysis.State,null,null);
            if (ObservableChanges.Query(book.Book,save.State,request) is { } observed)
                return (observed.Action,observed.State,null,null);
            if (DeductionDialogue.Explain(book.Book,save.State,request) is { } explanation)
                return (explanation.Action,explanation.State,null,null);
            if (book.Book.FormatVersion>=23 &&
                GoalPlanning.AgendaQuestion(book.Book,save.State,request,available) is { } itinerary)
                throw new ClarificationNeeded(itinerary.Options,itinerary.Reason);
        }
        if (!named && ReasoningQuestions.Ask(book.Book,save.State,request,available) is { } answer)
            return (answer.Action,answer.State,null,null);
        if (!named && request.StartsWith("recall:", StringComparison.OrdinalIgnoreCase) && CharacterRecall.TrySubject(request, out var subject))
        {
            var recall = CharacterRecall.Recall(book.Book, save.State, subject,
                ReaderIntentions.InFrench(request) || StoryEnvironment.French(book.Book));
            return (recall.Action, recall.State, null, null);
        }
        if (request.StartsWith("study:",StringComparison.OrdinalIgnoreCase))
        {
            var study = await ReaderStudies.ResolveAsync(book,save,request[6..].Trim(),writerForRequest);
            return (study.Action,study.State,null,null);
        }
        if (request.StartsWith("correct:",StringComparison.OrdinalIgnoreCase))
        {
            var corrected=ReadingCorrections.Correct(book.Book,save.State,request[8..].Trim());
            return (corrected.Action,corrected.State,null,null);
        }
        if (request.StartsWith("track:",StringComparison.OrdinalIgnoreCase))
        {
            var intent=request[6..].Trim();
            if (intent.Length==0 || writerForRequest() is not { Enabled:true } reviewer ||
                await reviewer.DiscoverAsync(book,save,intent) is not { IsConcept:true } proposal)
                throw new InvalidOperationException("A new rule requires a supported action and live review.");
            return (proposal,ReadingConcepts.Commit(book.Book,save.State,proposal,StoryWriter.ConceptEvidence(book,save)),null,null);
        }
        CapturedRequest? captured = null;
        if (exact == null)
        {
            var scene = book.Scene(save.State.SceneId).At(save.State);
            captured = ReaderIntentions.Capture(scene,save.State,available,request);
            request = ReaderIntentions.Normalize(request);
            ReaderIntentions.CheckReferences(scene,save.State,available,request,
                save.Moments[^1].Menu?.Select(m=>m.Id).ToArray());
        }
        if(JointIntention.TryResolve(book.Book,book.Guide,save.State,available,request) is {} joint)
            return (joint.Action,joint.State,null,null);
        if (captured != null) ReaderIntentions.CheckConstraints(captured);
        var plan = ReaderIntentions.IsControl(request) || CharacterDialogue.IsDirectUtterance(request) ? null :
            ActionSequence.Begin(book.Book,save.State,request,save.Moments[^1].Sequence);
        if (plan is { Completed:0 } && save.Moments[^1].Sequence is { Next:not null } pending &&
            pending.Remaining.Skip(1).SequenceEqual(plan.Remaining.Skip(1)))
            plan=plan with { Completed=pending.Completed };
        try
        {
            var (action,state,detour) = await ResolveStepAsync(book,save,available,plan?.Next ?? request,writerForRequest,search,
                localInterpreter,sequenced:plan != null);
            return (action,state,detour,plan);
        }
        catch (ClarificationNeeded question) when (plan is { Remaining.Count:>1 })
        {
            // Confirmations are submitted as normal custom requests in both UIs.
            // Keep the remaining steps visible, and require a decision after each.
            var choices=question.Options.Select(first=>string.Join("; ",plan.Remaining.Skip(1).Prepend(first)))
                .Where(text=>text.Length<=600).ToArray();
            if (choices.Length==0) throw new InvalidOperationException("Specify the first action and shorten the remaining steps.");
            throw new ClarificationNeeded(choices,question.Message);
        }
    }

    private static async Task<(StoryAction? Action, Reading? State, ReaderDetour? Detour)> ResolveStepAsync(PublishedBook book, SavedRun save,
        IReadOnlyList<StoryAction> available, string request, Func<StoryWriter?> writerForRequest, IWorldSearch? search,
        ILocalActionInterpreter? localInterpreter, bool sequenced)
    {
        var scene = book.Scene(save.State.SceneId).At(save.State);
        var prepared = book.Book.NarrativeStyle?.Voice is not null || StoryWriter.ChecksAgency(scene);
        var visibleChoices = available;
        var sourceThrough = SourceReading.CurrentCut(save);
        if (ReaderIntentions.RequestGuidance(visibleChoices, request) is { } guidance) throw guidance;
        if (request.TrimEnd().EndsWith('?') && StoryEngine.MatchAction(visibleChoices,request) is { } exact &&
            visibleChoices.First(a=>a.Id==exact) is { } uncertain &&
            !uncertain.Aliases.Append(uncertain.Label).Any(s=>s.TrimEnd().EndsWith('?') &&
                StoryEngine.MatchText(s)==StoryEngine.MatchText(request)))
            throw SuggestedInterpretation(visibleChoices,exact);
        if (StoryEngine.MatchAction(available,request) == null && !StoryEngine.NamesPreparedAction(book.Book,save.State,request) &&
            ReaderIntentions.Available(scene,save.State))
        {
            if (!sequenced && ReaderIntentions.ForLater(request) is { } detail && ReaderPlans.CanMarkPhrase(book,save))
            {
                var options = ReaderIntentions.SharedPhrases(detail,SceneContinuity.Passage(scene,save.State))
                    .Distinct(StringComparer.Ordinal)
                    .Where(c => ReaderIntentions.Comparison(book.Book,scene,save.State,c) != null)
                    .Select(c => "notice: " + c).ToArray();
                if (options.Length == 0) throw new InvalidOperationException("Choose words from this character’s current passage.");
                throw new ClarificationNeeded(options,ReaderIntentions.InFrench(request) || StoryEnvironment.French(book.Book)
                    ? "Quels mots voulez-vous comparer s’ils reviennent ?" : "Which words should I look for in later passages?");
            }
            if (CharacterRecall.TrySubject(request,out var subject))
            {
                var french = ReaderIntentions.InFrench(request) || StoryEnvironment.French(book.Book);
                // A prose detour cannot carry the remaining steps of a plan.
                if (sequenced || ReaderIntentions.Freedom(save.State) == NarrativeFreedom.Faithful ||
                    writerForRequest() is not { Enabled:true } author)
                {
                    var local = CharacterRecall.Recall(book.Book,save.State,subject,french);
                    return (local.Action,local.State,null);
                }
                var reviewed = await author.ResolveOrImagineAsync(book,save,request,prepared ? visibleChoices : []);
                if (reviewed.Action is { } choice && available.Contains(choice))
                    throw SuggestedInterpretation(visibleChoices,choice.Id);
                if (reviewed.Detour is { Recollection:true } memory) return (null,null,memory);
                var fallback = CharacterRecall.Recall(book.Book,save.State,subject,french,requireEvidence:true)
                    ?? throw new UnmatchedAction(true,ReaderIntentions.ExplainMiss(scene,request,true));
                return (fallback.Action,fallback.State,null);
            }
            if (request.StartsWith("direct:",StringComparison.OrdinalIgnoreCase))
            {
                var name=request[7..].Trim();
                if (name.Length is 0 or > 400) throw new InvalidOperationException("Describe an external event in up to 400 characters.");
                var passage=PassageLayout.VisibleText(book,save);
                var cue=book.Book.Calendar?.Cues.SingleOrDefault(c => c.SceneId == scene.Id &&
                    StoryEngine.MatchText(c.Label) == StoryEngine.MatchText(name));
                bool preparedCue=cue != null;
                if (cue == null && writerForRequest() is { Enabled:true } director)
                    cue=await director.ExternalEventAsync(book,save,name,passage);
                if (cue == null) throw new InvalidOperationException("Choose a supported event or describe one grounded in this passage.");
                var directed=ReaderIntentions.Direct(book.Book,save.State,cue,passage,!preparedCue);
                return (directed.Action,directed.State,null);
            }
            if (ReaderIntentions.Control(book.Book,save.State,request,visibleChoices) is { } control)
                return (control.Action,control.State,null);
            if (SocialDynamics.AnswerTarget(scene, save.State, request) is { } answer)
            {
                var spoken = await SpeakAsync(book,save,answer.Target,answer.Words,writerForRequest,answer.Mode);
                return (spoken.Action,spoken.State,null);
            }
            if (CharacterDialogue.IsDirectUtterance(request) && CharacterDialogue.NaturalRequest(scene,request) is { } addressed)
            {
                var spoken=await SpeakAsync(book,save,addressed.Target,addressed.Words,writerForRequest,addressed.Mode);
                return (spoken.Action,spoken.State,null);
            }
            ReaderIntentions.ValidateUtterance(request);
            if (ReaderIntentions.FollowUp(scene,save.State,request) is { } follow)
            {
                var reply=await SpeakAsync(book,save,follow.Target,follow.Words,writerForRequest,follow.Mode);
                return (reply.Action,reply.State,null);
            }
            request = ReaderIntentions.Complete(scene,save.State,visibleChoices,request,book.Book);
        }
        else if (!ReaderIntentions.Available(scene,save.State) && StoryEngine.MatchAction(available,request)==null &&
            !StoryEngine.NamesPreparedAction(book.Book,save.State,request) && !ReaderIntentions.IsControl(request))
        {
            // Imported narrator passages and viewpoint pickers also have real
            // choices. Rephrase only the labels this segment makes visible.
            ReaderIntentions.ValidateUtterance(request);
            request=ReaderIntentions.Complete(scene,save.State,visibleChoices,request,book.Book);
        }
        if (CharacterDialogue.QuotedRequest(scene,request) is { } speech && StoryEngine.MatchAction(available,request) is null)
        {
            if (!CharacterDialogue.CanQuote(scene,scene.ViewpointId))
                throw new InvalidOperationException("This character can send a signal here. Describe the signal without quoted words.");
            var spoken = await SpeakAsync(book,save,speech.Target,speech.Words,writerForRequest,speech.Mode);
            return (spoken.Action,spoken.State,null);
        }
        if (ReaderIntentions.Available(scene,save.State) && StoryEngine.MatchAction(visibleChoices,request)==null &&
            !StoryEngine.NamesPreparedAction(book.Book,save.State,request))
            CharacterDialogue.ClarifyIndirect(scene,request);
        var visible = scene.Interventions.Count == 0 ? null : PassageLayout.VisibleText(book,save);
        if (ReaderIntentions.Freedom(save.State) == NarrativeFreedom.Faithful &&
            StoryEngine.MatchAction(visibleChoices,request) == null)
        {
            if (sourceThrough==null && PhysicalItems.Wait(book.Book,save.State,request) is { } wait)
                return (wait.Action,wait.State,null);
            await SuggestLocalActionAsync(book,save.State,localInterpreter,visibleChoices,request,() => PassageLayout.VisibleText(book,save));
            throw new InvalidOperationException("Choose a prepared action, or switch to Guided or Free.");
        }
        // An explicit request for help needs only a local, reversible choice.
        if(GoalPlanning.Question(book.Book,save.State,request,visibleChoices) is {} route)
            throw new ClarificationNeeded([route.NextStep],route.Reason);
        if(ReaderIntentions.IsGoalQuestion(request) && StoryEngine.MatchAction(visibleChoices,request)==null &&
            ReaderIntentions.Alternative(visibleChoices,request) is { } suggestion) throw suggestion;
        var resolved = await ResolveAsync(book, save.State, available, request, writerForRequest, search,
            interpretWithModel: !prepared, visiblePassage:visible, visibleChoices:visibleChoices,
            observationText:()=>ObservationText(book,save),sourceThrough:sourceThrough,localInterpreter:localInterpreter);
        if (resolved is { } known) return (known.Action, known.State, null);
        var interpreter=writerForRequest();
        if (interpreter is { Enabled:true } writer)
        {
            // The model can propose a prepared action. It cannot confirm what
            // the reader meant by a request the local resolver did not match.
            var decision = await writer.ResolveOrImagineAsync(book, save, request, prepared ? visibleChoices : []);
            if (decision.Action is { } offered && available.Contains(offered))
                throw SuggestedInterpretation(visibleChoices,offered.Id);
            if (decision.Action is { IsConcept:true } discovered && !available.Contains(discovered))
                return (discovered,ReadingConcepts.Commit(book.Book,save.State,discovered,StoryWriter.ConceptEvidence(book,save)),null);
            if (decision.Action is { Attempt:not null } action)
                return (action,WorldLaws.Commit(book.Book,save.State,action),null);
            if (decision.Detour is not null) return (null, null, decision.Detour);
        }
        if (ReaderIntentions.Clarify(visibleChoices,request) is { Count:>0 } alternatives)
            throw new ClarificationNeeded(alternatives);
        if (ReaderIntentions.Alternative(visibleChoices,request) is { } question)throw question;
        throw new UnmatchedAction(interpreter?.Enabled==true,ReaderIntentions.ExplainMiss(scene,request,interpreter?.Enabled==true));
    }

    public static async Task<(string Text, string Source, List<SpokenSpan>? Speech)> RenderAsync(PublishedBook book, SavedRun save, StoryAction action,
        Reading next, string? request, Func<StoryWriter?> writerForRequest, bool fullyDynamic = false)
    {
        var origin = book.Scene(save.State.SceneId).At(save.State);
        var destination = book.Scene(next.SceneId).At(next);
        var turn = StoryEngine.ResolvedTurn(book.Book,save.State,action,next);
        if (action.FulfillsIntention is int revision)
        {
            var decision = save.State.Directives.FindLast(d => d.Revision == revision && d.Intention != null);
            return (turn.Passage,action.Connection != null || decision?.Intention?.Reflection == null
                ? Moment.ComparisonSource : Moment.ReflectionSource,null);
        }
        if (origin.ReplyReturn is { } reply && next.SceneId == reply.SourceId &&
            origin.Actions.Any(a => a.Id == action.Id))
            return (turn.Passage, "authored", action.Speech);
        if (destination.ReplyReturn?.EntryAction == action.Id)
            return (destination.Passage, "authored", null);
        if (action.Id == WorldStudy.ActionId) return (turn.Passage,"study",null);
        if (action.Id is "reader:instruction" or "correct-reading" or CharacterRecall.ActionId) return (turn.Passage,"reader",null);
        if (action.Id == StoryEnvironment.ActionId)
            return WithConversation(book.Book,destination,next,Append(turn.Passage,Discoveries(destination,next)
                .Concat(CharacterReality.Observations(book.Book,destination,next)).Concat(WorldRules.Observations(destination,next)
                .Except(WorldRules.Observations(origin,save.State)))),"environment",null);
        // Choosing a role opens its own first passage. The picker has no character
        // whose point of view or dialogue should be prepended to the manuscript.
        if (PovChoices.IsPicker(book.Book, origin) && next.SceneId != origin.Id)
            return (Opening(destination,next), "authored", null);

        // Freeze the arrival, local discoveries and observable reactions first. Only the
        // immediate action text between the two fixed parts may be composed live.
        var layout = PreparePassage(book.Book,origin,destination,next,request);
        string? narration = null;
        List<SpokenSpan>? speech = null;
        // A selected action has no typed prompt. Only an explicit reading preference
        // can request prose for it. A viewpoint change hides the departing outcome.
        if (action.ContinuationOf == null && (request is null ? fullyDynamic : CanPersonalize(request,action)) &&
            origin.ViewpointId == destination.ViewpointId && ReaderIntentions.Freedom(save.State) != NarrativeFreedom.Faithful &&
            StoryWriter.CanNarrate(book.Book,origin,action,turn,next,fullyDynamic) &&
            writerForRequest() is { Enabled:true } writer)
        {
            var visible = PassageLayout.VisibleText(book,save);
            (narration,speech) = await writer.NarrateWithSpeakersAsync(book,save.State,action,next,visible,save.Moments[^1],save);
        }
        var outcome = narration ?? turn.Passage;
        if (next.Environment != null && action.Id != "speak-to-character" && action.Interaction == null)
        {
            var adapted = StoryEnvironment.Adapt(origin,new(outcome,speech ?? turn.Speech ?? [],[]),next.Environment);
            if (adapted.Passage != outcome)
            {
                outcome = adapted.Passage;
                speech = [..adapted.Speech];
            }
        }
        var text = layout.Render(outcome);
        var source = action.Interaction != null ? action.Interaction.Reviewed ||
            SocialDynamics.Transcript(next)?.Response is "reviewed" or "reviewed-signal" or "reviewed-silence" ? "ai" : "reader" :
            action.IsConcept ? "reviewed rule" : narration is not null || action.HasGeneratedReply ?
            "ai" : action.Id=="speak-to-character" ? "reader" : "authored";
        return WithConversation(book.Book,destination,next,text,source,speech);
    }

    public static string ComposePassage(BookEdition book, Scene origin, Scene destination, Reading next, string outcome, string? request = null) =>
        WithConversation(book,destination,next,PreparePassage(book,origin,destination,next,request).Render(outcome),"authored",null).Text;

    private static (string Text,string Source,List<SpokenSpan>? Speech) WithConversation(BookEdition book,
        Scene destination,Reading next,string text,
        string source,List<SpokenSpan>? speech)
    {
        List<SpokenSpan>? combined = null;
        foreach (var heard in SocialDynamics.Overheard(book,destination,next,thisTurn:true).Take(8).Reverse())
        {
            if (heard.Speech is { } span)
            {
                combined ??= [..speech ?? next.Turns[^1].Speech ?? []];
                combined.Add(span with { Start=text.Length+2+span.Start });
            }
            text += "\n\n"+heard.Line;
        }
        if (SocialDynamics.Transcript(next) is not { Detail: { } exchange } record) return (text,source,combined ?? speech);
        var start = text.Length + 2;
        var lines = combined ?? new List<SpokenSpan>(speech ?? next.Turns[^1].Speech ?? []);
        if (record.Speech != null) lines.AddRange(record.Speech.Select(line=>line with { Start=start+line.Start }));
        return ($"{text}\n\n{exchange}",record.GeneratedWording ? "ai" : source,lines);
    }

    private sealed record PassagePlan(string Prefix, string Following, string[] Discoveries)
    {
        internal string Render(string outcome) => Append(Prefix + outcome + Following,Discoveries);
    }

    private static PassagePlan PreparePassage(BookEdition book, Scene origin, Scene destination, Reading next, string? request)
    {
        var discoveries = Discoveries(destination,next).Concat(CharacterReality.Observations(book,destination,next))
            .Concat(StoryTime.Changes(destination,next)).ToList();
        if (StoryEnvironment.Consequence(book,origin,destination,next) is { } consequence)
            discoveries.Add(consequence);
        if (origin.Id == destination.Id)
        {
            var turn = next.Turns[^1];
            if (turn.ConditionChanges != null)
                discoveries.AddRange(WorldRules.Observations(destination,next,"sight").Where(text =>
                    destination.World?.Exposures.Any(e=>e.Observation == text && turn.ConditionChanges.ContainsKey(e.ItemId)) == true));
            if (turn.ActionId is "survey-scene" or "observe-surroundings" ||
                SceneObservation.InspectionTarget(request ?? turn.Label) is not { } target) return new("","",[..discoveries]);
            var details = string.Join(" ", IncidentalActions.VisiblePlacements(destination, next, target, SceneObservation.LooksInside(request ?? turn.Label)));
            return new("",details.Length == 0 ? "" : $"\n\n{details}",[..discoveries]);
        }
        var opening=ReadingWork.Current?.Chapters?.Open(book,destination,next) ??
            SceneContinuity.Passage(destination,next);
        discoveries.AddRange(WorldRules.Observations(destination,next));
        var (prefix,separator) = PassageLayout.Transition(origin,destination);
        var following = separator + opening;
        var reactions = string.Join(" ", IncidentalActions.ObservableBehavior(destination, next)
            .Concat(EmotionalContinuity.ObservableBehavior(book,destination,next))
            .Concat(IncidentalActions.VisiblePlacements(destination, next)));
        return new(prefix,reactions.Length == 0 ? following : $"{following}\n\n{reactions}",[..discoveries]);
    }

    private static string Append(string text, IEnumerable<string> paragraphs) =>
        string.Join("\n\n",paragraphs.Where(p => !text.Contains(p,StringComparison.Ordinal)).Prepend(text));

    private static IEnumerable<string> Discoveries(Scene destination, Reading state) =>
        state.CharacterMemories.Where(m => m.Kind is "event-observation" or "anticipation" && m.Revision == state.Revision &&
            m.CharacterId == destination.ViewpointId && m.SceneId == destination.Id).Select(m => m.Item)
            .Concat(EvidenceHistory.VerifiedHere(destination, state))
            .Concat(Correspondence.Discoveries(destination, state)).Distinct();

    private static InvalidOperationException SuggestedInterpretation(IReadOnlyList<StoryAction> visible,string id,
        Action<bool>? evidence=null)
    {
        var proposed=visible.FirstOrDefault(a=>a.Id==id);
        if (proposed==null || proposed.Label.Length>600 || StoryEngine.MatchAction(visible,proposed.Label)!=id)
            return new InvalidOperationException("Choose a visible action or give a more specific request.");
        var offer=new ClarificationNeeded([proposed.Label],"Did you mean this action? Choose it to proceed, or revise your request.");
        if (evidence!=null && ReadingWork.Current is {} work)
            InterpretationConfirmation.Attach(offer,work.Identity,id,evidence);
        return offer;
    }

    private sealed record MatchRequest(string Words) : IAgentQuestion<string?>;
    private sealed record CompatiblePhrases(string Words) : IAgentQuestion<MenuPhrases>;
    private sealed record MenuPhrases(string Words,string[] Labels);
    private sealed record InterpretRequest(string Words) : IAgentQuestion<Interpretation>;
    private sealed record Interpretation(string? ActionId,ClarificationNeeded? Alternative=null);
    private sealed record VisibleConditions(string Words) : IAgentQuestion<IReadOnlyList<string>>;

    private static AgentBus InterpretationBus(PublishedBook book,Reading state)
    {
        var work=ReadingWork.Current;
        if (work!=null && (work.Identity.ReadingId!=state.Id || work.Identity.EditionDigest!=book.Digest))
            throw new AgentDeclinedException("The request does not belong to the active reading.");
        return work?.OpenAgents() ?? AgentBus.Offline();
    }

    private static async Task SuggestLocalActionAsync(PublishedBook book,Reading state,ILocalActionInterpreter? interpreter,
        IReadOnlyList<StoryAction> choices,string request,Func<string> visiblePassage)
    {
        if (interpreter is not { Enabled:true } || choices.Count is 0 or >24 || request.Length > 240 ||
            ReaderIntentions.IsControl(request) || ReaderIntentions.IsGoalQuestion(request) ||
            CharacterDialogue.IsDirectUtterance(request)) return;
        using var bus=InterpretationBus(book,state);
        // The current visible pool is the whole vocabulary. A spelling repair
        // can narrow it, but cannot fetch another action or authorize a turn.
        var visible=choices.ToArray();
        bus.Handle<CompatiblePhrases,MenuPhrases>(AgentDirectory.CompatiblePhrases,
            (_,question,_) =>
            {
                var words=RepairTransposedLetters(question.Words,visible);
                var labels=visible.Where(c=>c.Label.Length is >0 and <=240 && StoryEngine.MatchAction(visible,c.Label)==c.Id &&
                    ReaderIntentions.CompatibleActionGoal(words,c.Label)).Select(c=>c.Label).ToArray();
                return ValueTask.FromResult(new MenuPhrases(words,labels));
            });
        Action<bool>? evidence=null;
        bus.Handle<MatchRequest,string?>(AgentDirectory.MatchRequest,
            async (reader,question,token) =>
            {
                var (words,labels)=await reader.AskAsync(new CompatiblePhrases(question.Words),token);
                if (labels.Length==0) return null;
                var index=await ReadingWork.InferAsync("Reader interpreter","Match action",true,null,ReadingPriority.Foreground,
                    _=>interpreter.SuggestAsync(words,visiblePassage(),Array.AsReadOnly(labels)),default);
                evidence=ReadingWork.Current?.Quality(AgentRole.ReaderInterpreter,"Match action");
                return index is int selected && selected>=0 && selected<labels.Length
                    ? StoryEngine.MatchAction(visible,labels[selected]) : null;
            });
        bus.AllowInference<MatchRequest>(1);
        var chapter=book.Scene(state.SceneId).Chapter;
        var suggestion=await bus.AskAsync(AgentRole.Orchestrator,new MatchRequest(request),chapter:chapter>0 ? chapter : null);
        if (suggestion!=null) throw SuggestedInterpretation(choices,suggestion,evidence);
    }

    private static async Task SuggestSceneActionAsync(PublishedBook book,Scene scene,Reading state,StoryWriter writer,
        IReadOnlyList<StoryAction> choices,string request,string? visiblePassage,SemanticGraph graph,IWorldSearch? search)
    {
        using var bus=InterpretationBus(book,state);
        // A source cut has no access to the full scene's observations.
        if (visiblePassage==null)
            bus.Handle<VisibleConditions,IReadOnlyList<string>>(AgentDirectory.VisibleConditions,
                async (_,question,_)=>await FindObservationsAsync(book,scene,state,question.Words,search));
        Action<bool>? evidence=null;
        bus.Handle<InterpretRequest,Interpretation>(AgentDirectory.InterpretRequest,
            async (reader,question,token) =>
            {
                IReadOnlyList<string> context=visiblePassage==null
                    ? await reader.AskAsync(new VisibleConditions(question.Words),token) : [];
                if (state.Environment is { } active) context=[active.Summary,..context];
                context=[..context,..graph.Context(question.Words,4)];
                try
                {
                    var id=await writer.InterpretAsync(scene,choices,question.Words,context,
                        visiblePassage ?? SceneContinuity.Passage(scene,state),offerAlternatives:true);
                    evidence=ReadingWork.Current?.Quality(AgentRole.ReaderInterpreter,"Interpret request");
                    return new(id);
                }
                catch (ClarificationNeeded alternative) { return new(null,alternative); }
            });
        bus.AllowInference<InterpretRequest>(1);
        var answer=await bus.AskAsync(AgentRole.Orchestrator,new InterpretRequest(request),chapter:scene.Chapter>0 ? scene.Chapter : null);
        if (answer.Alternative!=null) throw answer.Alternative;
        if (answer.ActionId!=null) throw SuggestedInterpretation(choices,answer.ActionId,evidence);
    }

    // A one-swap spelling correction is a hint only when the entire repaired
    // command names a single available action. It still needs confirmation.
    private static string RepairTransposedLetters(string request,IReadOnlyList<StoryAction> choices)
    {
        if (request.Length > 64) return request;
        var letters = request.ToCharArray();
        string? repaired = null, match = null;
        for (var i = 1; i < letters.Length; i++)
        {
            if (letters[i-1]==letters[i] || !char.IsLetter(letters[i-1]) || !char.IsLetter(letters[i])) continue;
            (letters[i-1],letters[i]) = (letters[i],letters[i-1]);
            var candidate = new string(letters);
            (letters[i-1],letters[i]) = (letters[i],letters[i-1]);
            if (StoryEngine.MatchAction(choices,candidate) is not { } action) continue;
            if (match is not null && action!=match) return request;
            repaired = candidate;
            match = action;
        }
        return repaired ?? request;
    }

    private static string ObservationText(PublishedBook book,SavedRun save)
    {
        var state=save.State;
        if (state.Turns.LastOrDefault()?.ActionId==WorldStudy.ActionId)
            return state.Studies.FindLast(s=>s.SceneId==state.SceneId && s.ActorId==book.Scene(state.SceneId).ViewpointId &&
                save.Moments[^1].Text.Contains(s.Evidence,StringComparison.Ordinal))?.Evidence ?? "";
        if (state.Turns.LastOrDefault()?.ActionId is "reader:instruction" or "correct-reading" or "speak-to-character" or CharacterRecall.ActionId)
            return SceneContinuity.Passage(book.Scene(state.SceneId).At(state),state);
        return PassageLayout.VisibleText(book,save);
    }

    public static async Task<(StoryAction Action, Reading State)?> ResolveAsync(PublishedBook published, Reading state,
        IReadOnlyList<StoryAction> available, string request, Func<StoryWriter?> writerForRequest, IWorldSearch? search=null,
        bool interpretWithModel = true, string? visiblePassage = null, IReadOnlyList<StoryAction>? visibleChoices = null,
        Func<string>? observationText=null,int? sourceThrough=null,ILocalActionInterpreter? localInterpreter=null)
    {
        var book = published.Book;
        var scene = published.Scene(state.SceneId).At(state);
        if (scene.Interventions.Count>0 && (visibleChoices==null || visiblePassage==null))
            throw new InvalidOperationException("The current source segment is required for this request.");
        if (ReaderIntentions.RequestGuidance(visibleChoices ?? available, request) is { } guidance) throw guidance;
        var id = StoryEngine.MatchAction(visibleChoices ?? available, request);
        if (id is null)
        {
            if (ContextualReasoning.Blocked(book, scene, state, request, visibleChoices ?? available) is { } blocked)
                throw blocked;
            CharacterDialogue.CheckSpokenRequest(scene,request);
            if (StoryEngine.NamesPreparedAction(book,state,request) || ReadingWorld.NamesInteraction(state,request) ||
                ReadingConcepts.NamesStep(book,state,scene,request))
            {
                if(GoalPlanning.Next(book,state,request,visibleChoices ?? available) is {} plan)
                    throw new ClarificationNeeded([plan.NextStep],plan.Reason);
                var cause=ReaderIntentions.InFrench(request)
                    ? "Cette action n’est pas disponible pour ce personnage à cet instant."
                    : "This character can’t take that action in the current situation.";
                if(ReaderIntentions.Alternative(visibleChoices ?? available,request,cause) is { } option) throw option;
                throw new InvalidOperationException(cause);
            }
            if (WorldLaws.NamesOperation(scene,request) || PhysicalItems.NamesUse(book,scene,request))
                throw new InvalidOperationException("That object is unavailable for use here.");
            if (sourceThrough==null && PhysicalItems.Wait(book,state,request) is { } wait)
                return wait;
            var graph=SemanticWorld.For(book,state,visiblePassage);
            if(graph.Suggest(visibleChoices ?? available,request) is {} suggestionFromEvidence)throw suggestionFromEvidence;
            if (sourceThrough==null && IncidentalActions.TryPlace(book, scene, state, request) is { } placed)
                return placed;
            var observedText=visiblePassage ?? observationText?.Invoke();
            if ((scene.Interventions.Count>0 || scene.ViewpointId=="source-narrator") &&
                SceneObservation.TryReadSource(book,published.Guide,state,request,observedText ?? "") is {} cited)
                return cited;
            if (SceneObservation.TryObserve(book, published.Guide, state, request,observedText) is { } observation)
                return observation;
            if (SceneObservation.SuggestInspection(book,published.Guide,state,request,observedText,visibleChoices ?? available) is {} question)
                throw question;
            if (sourceThrough==null && IncidentalActions.ParsePickup(request) is { } pickup && (!IncidentalActions.IsProtected(book, pickup) ||
                IncidentalActions.CanRetrieve(scene, state, pickup) || IncidentalActions.IsCarried(scene, state, pickup)))
            {
                if (ReadingWorld.NamesObject(state,pickup.Name) && !IncidentalActions.CanRetrieve(scene,state,pickup) &&
                    !IncidentalActions.IsCarried(scene,state,pickup))
                    throw new InvalidOperationException("That object is unavailable here.");
                if (!IncidentalActions.CanAttempt(book, scene, state, pickup))
                {
                    if (scene.Capabilities?.CanCarry == false)
                    {
                        var message=ReaderIntentions.InFrench(request) ?
                            "Ce personnage ne peut pas transporter cet objet. Essayez une action sur place." :
                            "This character cannot carry objects here. Try using something in place.";
                        var local=ReaderIntentions.InPlace(visibleChoices ?? available,pickup.Name);
                        if(local.Length!=0)throw new ClarificationNeeded(local,message);
                        throw new InvalidOperationException(message);
                    }
                    if (pickup.Container is not null && scene.Capabilities?.CanUseStorage == false)
                        throw new InvalidOperationException("This character cannot use personal storage here.");
                    if (IncidentalActions.CanAttempt(book,scene,state,pickup,inferPersonalStorage:true) &&
                        writerForRequest() is {Enabled:true} author &&
                        await author.IsPlausiblePickupAsync(published,state,pickup,inferPersonalStorage:true,visiblePassage:visiblePassage))
                        return IncidentalActions.PickUp(book,state,pickup,plausibilityConfirmed:true,storageConfirmed:true);
                    throw new InvalidOperationException("That item cannot be picked up or stored here.");
                }
                var plausible = IncidentalActions.IsCarried(scene, state, pickup) || IncidentalActions.CanRetrieve(scene, state, pickup) || IncidentalActions.IsLocallyPlausible(book, scene, pickup, state)
                    || writerForRequest() is { } judge && await judge.IsPlausiblePickupAsync(published,state,pickup,visiblePassage:visiblePassage);
                return IncidentalActions.PickUp(book, state, pickup, plausible);
            }
            if (GoalPlanning.ReturnToKnownPlace(book,state,request,visibleChoices ?? available) is {} returnPlan)
                throw new ClarificationNeeded([returnPlan.NextStep],returnPlan.Reason);
            var offered=visibleChoices ?? available;
            await SuggestLocalActionAsync(published,state,localInterpreter,offered,request,() => observedText ?? "");
            if (interpretWithModel && !StoryWriter.ChecksAgency(scene) && StoryWriter.CanInterpret(offered,request) &&
                writerForRequest() is { Enabled:true } writer)
                await SuggestSceneActionAsync(published,scene,state,writer,offered,request,visiblePassage,graph,search);
        }
        if (id is null) return null;
        return ApplyChoice(book, state, available, id, sourceThrough);
    }

    public static Reading RememberMenu(Reading state, Moment previous, bool observedPassage = false,
        ushort observedPerspectives = 0)
    {
        if (previous.Menu is not { Count: > 0 } && !observedPassage) return state;
        var turns = new List<Turn>(state.Turns);
        turns[^1] = turns[^1] with
        {
            ObservedPassage = observedPassage,
            ObservedPerspectives = observedPassage ? observedPerspectives : (ushort)0,
            Offered = previous.Menu is { Count: > 0 } menu
                ? menu.Select(c => c.Id).Take(StoryEngine.MaximumSuggestions).ToList() : turns[^1].Offered
        };
        return state with { Turns = turns };
    }

    private static async Task<IReadOnlyList<string>> FindObservationsAsync(PublishedBook published, Scene scene, Reading state, string request, IWorldSearch? search)
    {
        var visible = published.VisibleWorld(scene, state).ToDictionary(entry => entry.Id, StringComparer.Ordinal);
        IEnumerable<WorldEntry> entries = visible.Values;
        if (search != null && published.DatabaseBacked)
        {
            var ids = await search.SearchWorldAsync(published.Book.Id, published.Book.Edition, visible.Keys.ToArray(), request);
            if (ids.Count > 0) entries = ids.Where(visible.ContainsKey).Select(id => visible[id]);
        }
        return published.SituationContext(scene,state)
            .Concat(published.Experiences(scene,state).Take(6))
            .Concat(WorldRules.Observations(scene,state))
            .Concat(SceneContinuity.VisibleConditions(published.Book,scene,state))
            .Concat(IncidentalActions.VisiblePlacements(scene,state))
            .Concat(IncidentalActions.ObservableBehavior(scene,state))
            .Concat(EmotionalContinuity.ObservableBehavior(published.Book,scene,state))
            .Concat(entries.Take(12).Select(entry => $"{entry.Name}. {entry.Description}")).Take(24).ToArray();
    }

}
