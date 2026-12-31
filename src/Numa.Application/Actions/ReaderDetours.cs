using Numa.Core;

namespace Numa.Web.Services;

public static partial class ReaderDetours
{
    public const string FollowDetour = "studio-follow-consequence";
    private const string ReturnFromDetour = "studio-return-to-story";

    // Every independent path ends on a generated leaf. Check permission for
    // the whole path before offering its first irreversible commitment.
    internal static bool CanDevelop(BookEdition book,Scene scene,Reading state,bool episode=false) =>
        book.AuthorPolicy is not { } policy || AuthorialIntegrity.CanInventSequence(book,scene) &&
            (state.Branch == null || policy.AlternativeEndings) && (!episode || policy.Reconvergence);

    internal static bool Authorized(BookEdition book,Scene scene,Reading state,ReaderDetour detour) =>
        book.AuthorPolicy is not { } policy || CanDevelop(book,scene,state,detour.Goal != null || detour.ReturnAction != null) &&
            (policy.AlternativeEndings || !detour.Independent && detour.Chapter == null &&
                !detour.Choices.Any(c => c.Commitment != null || c.Next != null || c.Objective != null));

    internal static bool CanProposeIntention(PublishedBook book, SavedRun save, string? request, string current)
        => ReaderActions.IsStoryPrompt(request) && save.Moments[^1] is { Narration:null, SourceOffset:null } &&
            ReaderPlans.CanMarkPhrase(book,save,current);

    public static async Task<SavedRun> OfferConsequenceAsync(StoryWriter writer, PublishedBook book, SavedRun save, bool afterSideScene = false)
    {
        if (!ReaderActions.IsStoryPrompt(save.Moments[^1].Request) ||
            ReaderIntentions.Freedom(save.State) == NarrativeFreedom.Faithful || save.State.Branch is not null ||
            !writer.Enabled || save.Moments.Count < 3 ||
            !CanDevelop(book.Book,book.Scene(save.State.SceneId),save.State)) return save;
        // Prepared voice editions promise zero generation for bundled choices.
        if(book.Book.NarrativeStyle?.Voice is not null && !afterSideScene)return save;
        var advanced=EmergentThreads.Advanced(book.Book,save.State);
        var last = save.Moments[^1];
        var menu = last.Menu;
        if (menu is null) return save;
        // Two custom turns or progress on a thread may support an opportunity.
        // Never displace the only way forward or perform the proposed action.
        if (save.Moments.TakeLast(5).Any(m => m.OfferedDetour is not null)) return save;
        var recent=save.Moments.TakeLast(9).ToArray();
        var previousChoices=recent.Skip(1).SkipLast(1).Where((m,i)=>m.Request is not null && m.Detour is null &&
            recent[i].Detour is null && m.ViewpointId==last.ViewpointId && book.Scene(m.SceneId).ViewpointId==last.ViewpointId);
        if (!afterSideScene && !previousChoices.Any() && !advanced) return save;
        var choices = menu.ToList();
        if (choices.Count == StoryEngine.MaximumSuggestions)
        {
            var legal = StoryEngine.Available(book.Book, save.State);
            var optional = choices.FindLastIndex(c => legal.Any(a => a.Id == c.Id && !a.IsIncidental && a.Requires.Count == 0 &&
                a.Id != save.State.SceneId + ".explored.action" && (a.To is null || a.To == save.State.SceneId)));
            if (optional < 0) return save;
            choices.RemoveAt(optional);
        }
        var decision=await writer.ResolveOrImagineAsync(book,save,null,[],considerObservation:!afterSideScene);
        if(decision.Action is {IsConcept:true} observed)
        {
            var scene=book.Scene(save.State.SceneId).At(save.State);
            var revisedState=ReadingConcepts.ObserveRule(book.Book,save.State,observed,SceneContinuity.Passage(scene,save.State));
            if(ReferenceEquals(revisedState,save.State))return save;
            var available=StoryEngine.Available(book.Book,revisedState);
            var first=available.FirstOrDefault(a=>a.IsConcept && a.Label==observed.Label);
            if(first==null || StoryEngine.MatchAction(available,first.Label)!=first.Id)return save;
            var notice=last with {Menu=[..choices,new(first.Id,first.Label)]};
            return save with {State=revisedState,Moments=[..save.Moments.Take(save.Moments.Count-1),notice]};
        }
        var proposed = decision.Detour;
        if (proposed is null || !Authorized(book.Book,book.Scene(save.State.SceneId),save.State,proposed)) return save;
        var revised = last with { OfferedDetour = proposed, Menu = [..choices, new(FollowDetour, proposed.Title)] };
        return save with { Moments = [..save.Moments.Take(save.Moments.Count - 1), revised] };
    }

    public static async Task<SavedRun> ContinueAsync(StoryWriter? writer, SavedRun save, PublishedBook book,
        string? request, string? actionId, Func<PublishedBook,Reading,Task<List<ChoiceCard>>> menuForScene)
    {
        var last = save.Moments[^1];
        if (last.Detour is null && actionId == FollowDetour && last.OfferedDetour is { } offered)
            return await RecordAsync(save, book, menuForScene, offered, offered.Title, offered.Passage, null, false);
        var detour = last.Detour ?? throw new InvalidOperationException("That side scene is unavailable.");
        if (request != null && ReaderConnections.Request(request) ||
            request?.StartsWith("study:",StringComparison.OrdinalIgnoreCase) == true ||
            request?.StartsWith("notice:",StringComparison.OrdinalIgnoreCase) == true)
            throw new InvalidOperationException("Study a detail from a playable character passage.");
        if (detour.Ending || detour.Independent != (save.State.Branch is not null))
            throw new InvalidOperationException("Fork before this decision to follow another route.");
        if (WantsChapter(save,actionId,request))
        {
            if (writer is not { Enabled:true } || await writer.NextChapterAsync(book,save) is not { } chapter)
                throw new InvalidOperationException("The next chapter could not be reviewed. Your saved choices are still available.");
            return await RecordAsync(save,book,menuForScene,chapter,chapter.Title,chapter.Passage,request,false);
        }
        var local = ReadingWorld.Available(book.Book,book.Scene(save.State.SceneId),save.State);
        var matched = request == null ? actionId : StoryEngine.MatchAction(local,request);
        var world = local.FirstOrDefault(a => matched == a.Id ||
            detour.Visiting && a.WorldAction?.Kind == "back" && request?.ToLowerInvariant() is "return" or "go back");
        if (world != null)
            return await WorldMomentAsync(book,save,ReadingWorld.Perform(book.Book,save.State,world.Id),request,menuForScene);
        if (actionId == ReturnFromDetour || request?.Trim().ToLowerInvariant() is "return" or "return to the story" or "go back")
        {
            if (detour.Visiting) throw new InvalidOperationException("Follow the route back first.");
            if (detour.Independent) throw new InvalidOperationException("Fork before this decision to follow the original route.");
            var scene = book.Scene(save.State.SceneId);
            var resumed = await RecordAsync(save, book, menuForScene, null, "Return to the story", SceneContinuity.Passage(scene,save.State), request, false);
            return detour.Goal == null && request is not null && writer is { Enabled:true } && HasOffScriptSequence(save)
                ? await OfferConsequenceAsync(writer, book, resumed, afterSideScene:true) : resumed;
        }
        if (!Authorized(book.Book,book.Scene(save.State.SceneId),save.State,detour))
            throw new InvalidOperationException("The author has restricted this side scene. Return to the story or fork before the decision.");
        var selected = detour.Choices.Select((choice, index) => (choice, index)).Where(item =>
            actionId == $"detour-{item.index}" || request is not null && (string.Equals(item.choice.Label, request, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(MenuLabel(detour,item.choice),request,StringComparison.OrdinalIgnoreCase))).ToArray();
        if (selected.Length == 1)
        {
            var (choice, index) = selected[0];
            if (detour.Independent || choice.Commitment is not null)
            {
                var next = new ReaderDetour(choice.Label,choice.Location ?? detour.Location,choice.Outcome,choice.Next ?? [])
                    { Independent = true, Speech = choice.Speech,
                        Chapter=choice.Objective is { } objective ? new(objective,choice.Commitment!) : null };
                return await RecordAsync(save,book,menuForScene,next,choice.Label,choice.Outcome,request,true,choice.Speech,choice.Commitment);
            }
            var remaining = detour with { Choices = detour.Choices.Where((_, i) => i != index).ToList() };
            return await RecordAsync(save, book, menuForScene, remaining, choice.Label, choice.Outcome, request, true, choice.Speech);
        }
        if (request != null && (ReadingWorld.NamesInteraction(save.State,request) ||
            WorldLaws.NamesOperation(book.Scene(save.State.SceneId),request) ||
            IncidentalActions.ParsePickup(request) is { } pickup && ReadingWorld.NamesObject(save.State,pickup.Name)))
            throw new InvalidOperationException("That action is unavailable here.");
        if (request is not null && writer is not null && !(detour.Independent && detour.Visiting) &&
            await writer.ImagineDetourAsync(book, save, request) is { } further)
        {
            if (detour.Visiting)
            {
                if (further.Choices.Any(c => c.Commitment != null))
                    throw new InvalidOperationException("Follow the route back before starting another branch.");
                further = further with { Visiting=true,Home=detour.Home,Location=detour.Location };
            }
            return await RecordAsync(save, book, menuForScene, further, further.Title, further.Passage, request, false);
        }
        throw new InvalidOperationException(detour.Independent
            ? "Choose an action on this branch or fork before the decision."
            : "Try one of the local actions, or return to the story.");
    }

    internal static string? Warning(ReaderDetour detour, DetourChoice choice) =>
        choice.Commitment is not null ? "New branch" :
        choice.Intention is not null ? "Saves an intention" :
        detour.Independent && choice.Next is null ? "Ending" : null;

    private static string MenuLabel(ReaderDetour detour, DetourChoice choice) =>
        Warning(detour, choice) is { } warning ? $"{choice.Label} ({warning.ToLowerInvariant()})" : choice.Label;

    // The opening alone is a proposed diversion. Two subsequent committed actions in it
    // supply new material for a possible consequence when the reader rejoins the book.
    public static bool HasOffScriptSequence(SavedRun save) => save.Moments.Count >= 3 &&
        save.Moments.TakeLast(3).All(m => m.Detour is not null && m.ViewpointId == save.Moments[^1].ViewpointId);

    public static async Task<SavedRun> RecordAsync(SavedRun save, PublishedBook book,
        Func<PublishedBook,Reading,Task<List<ChoiceCard>>> menuForScene, ReaderDetour? detour,
        string label, string passage, string? request, bool remember, List<SpokenSpan>? speech = null, string? commitment = null)
    {
        // A return can display an entire imported chapter, while the journal turn is just the navigation action.
        var scene = book.Scene(save.State.SceneId);
        PersonalIntention? intention = null;
        if ((detour?.Independent == true) != (save.State.Branch is not null || commitment is not null))
            throw new InvalidOperationException("This choice belongs to a different route.");
        if (detour is not null)
        {
            // An older run can contain an offer created before the current continuity checks.
            var visible = scene.Interventions.Count > 0 ? PassageLayout.VisibleText(book,save) : null;
            var baseline = visible ?? SceneContinuity.Passage(scene,save.State);
            var physical = ItemContinuity.For(scene,save.State,baseline[..Math.Min(1000,baseline.Length)],
                inScene:scene.Interventions.Count == 0,style:book.Book.NarrativeStyle);
            var current = !remember && (detour.Additions != null || detour.Choices.Any(c => c.Intention != null))
                ? PassageLayout.VisibleText(book,save) : null;
            if (current != null && detour.Choices.Any(c => c.Intention != null) &&
                !CanProposeIntention(book,save,request,current))
                detour = detour with { Choices = detour.Choices.Select(c => c with { Intention = null }).ToList() };
            var permitted = Permitted(book.Book,scene,save.State,detour,visible,physical,out _,
                selected:remember ? new(label,passage) : null,
                evidence:current == null ? null : Evidence(current));
            if (permitted is null || !remember && (permitted.Choices.Count == 0 && !permitted.Recollection ||
                permitted.Title != label || permitted.Passage != passage))
                throw new InvalidOperationException("That side scene no longer fits the current situation.");
            detour = permitted;
            // Read only the choice which was actually offered on the previous
            // page. Recheck it against any changes since opening the encounter.
            if (remember && !detour.Independent && !detour.Visiting &&
                save.Moments[^1].Detour is { Independent:false, Visiting:false } priorScene &&
                priorScene.Choices.FirstOrDefault(c => c.Label == label && c.Outcome == passage) is
                    { Commitment:null, Intention:{ } selected } &&
                ReaderIntentions.CanRemember(book.Book,scene,save.State,selected,passage,physical))
                intention = selected;
        }
        Reading state;
        if (detour == null && book.Book.AuthorPolicy != null)
        {
            // A plain exit remains available even when creative routes are off.
            // It can only restore this encounter's own published passage.
            if (remember || speech != null || save.Moments[^1].Detour is not { Independent:false,Visiting:false } ||
                save.Moments[^1].SceneId != scene.Id || ReadingWorld.Position(save.State) >= 0)
                throw new InvalidOperationException("This return is unavailable.");
            state = StoryEngine.ResumeDetour(book.Book,save.State);
            if (label != state.Turns[^1].Label || passage != SceneContinuity.Passage(scene,save.State))
                throw new InvalidOperationException("This return does not match the original passage.");
        }
        else state = StoryEngine.RecordDetour(book.Book,save.State,label,detour is null ? label : passage,remember,
            detour is { Independent:true } ? new(commitment,detour.Ending) : null);
        if (intention != null) state = ReaderIntentions.RememberDecision(scene,state,intention);
        if (detour?.Chapter is { } chapter)
        {
            state = ReadingWorld.StartChapter(book.Book,state,scene,detour.Title,detour.Location,chapter.Objective,chapter.Progress);
            detour = detour with { Chapter=null };
        }
        if (detour?.Additions is { } additions)
        {
            state = ReadingWorld.Record(book.Book,state,scene,detour.Location,additions);
            detour = detour with { Additions = null };
        }
        if (detour?.Goal is { } goal && (VerifiedGoal(book,state,goal) == null ||
            (remember ? save.Moments[^1].Detour?.Goal != goal :
                GoalFor(book,save) is not { } aim || AdvanceGoal(book,save,aim,detour,goal.Progress) != goal)))
            throw new InvalidOperationException("The changed route no longer fits this reading.");
        if (detour != null)
            detour = detour with { ReturnAction = OfferReturn(book,save,state,detour) };
        List<ChoiceCard> menu = detour is null ? await menuForScene(book, state) : Menu(book,state,detour);
        var moment = new Moment(label, scene.Id, detour?.Location ?? scene.Location,
            state.Branch?.Chapters.LastOrDefault()?.Number ?? scene.Chapter, state.Minute, [..state.Facts],
            passage, detour is null ? PassageLayout.Illustration(scene,state) : null, request, detour is null ? "authored" : "ai", menu, scene.ViewpointId,
            [..state.PersonalItems], [..state.CharacterMemories], [..state.CharacterBeliefs], [..state.CharacterTraits])
            { Detour = detour, GeneratedSpeech = remember ? speech : detour?.Speech,
                ArrivalIndex = SceneContinuity.ArrivalIndex(scene,state), ChangedClaims=SceneContinuity.ChangedClaims(scene,state) };
        var departure = SourceReading.CurrentCut(save);
        var last = save.Moments[^1];
        var cut = departure ?? (last.SceneId == scene.Id && last.Detour != null ? last.ReturnCut : null);
        // Older saves only marked the original passage with ReadThrough.
        var prior = cut == null && last.Detour != null ? save.Moments.LastOrDefault(m => m.Detour == null) : null;
        if (prior?.SceneId == scene.Id && prior.Narration == null)
            cut = SourceReading.DepartureCut(scene, prior);
        if (cut is int offset && scene.Interventions.Any(marker => marker.Offset == offset))
        {
            if (detour is { Independent: false }) moment = moment with { ReturnCut = offset };
            else if (detour == null)
                moment = moment with { SourceOffset = offset, Text = SourceReading.ResumeAfter(label, scene, offset, moment.ChangedClaims) };
        }
        else if (detour == null && prior?.SceneId == scene.Id && prior.Narration is { } source)
        {
            // Reopen only the same approved excerpt of the linked chapter.
            var reopened = CharacterReading.Open(book,state,moment with { Request = null });
            if (reopened.Narration?.SceneId == source.SceneId && reopened.SourceOffset == prior.SourceOffset)
                moment = reopened with { Request = request };
        }
        return save with { State=state, Moments=SourceReading.Append(save,moment,scene,departure) };
    }

    internal static string Evidence(string current) => current[..Math.Min(current.Length,1200)];

    // The same checks protect a fresh proposal and a stored option from an older edition.
    internal static ReaderDetour? Permitted(BookEdition book, Scene scene, Reading state, ReaderDetour candidate,
        string? visible, ItemContinuity items, out PassageIssue? failure, DetourChoice? selected = null, string? evidence = null)
    {
        PassageIssue? Check(string text) => PassageSafety.Check(book,scene,state,text,visiblePassage:visible,items:items);
        var freedom = ReaderIntentions.Freedom(state);
        if (!Authorized(book,scene,state,candidate) || freedom == NarrativeFreedom.Faithful ||
            candidate.Independent && freedom != NarrativeFreedom.Free)
        {
            failure = PassageIssue.Condition;
            return null;
        }
        failure = Check(candidate.Title) ?? Check(candidate.Location) ?? Check(candidate.Passage);
        if (candidate.Recollection && (candidate.Independent || candidate.Visiting || candidate.Choices.Count > 0 ||
            candidate.Speech is not null || candidate.Additions is not null || candidate.Chapter is not null))
            failure = PassageIssue.InvalidText;
        if (selected is not null) failure ??= Check(selected.Label) ?? Check(selected.Outcome);
        if (candidate.Additions is { } additions)
        {
            if (evidence is null || !ReadingWorld.Fits(book,scene,state,additions,evidence,candidate.Passage))
                failure ??= PassageIssue.InvalidText;
            foreach (var detail in additions)
            {
                failure ??= Check(detail.Name) ?? Check(detail.Observation) ?? Check(detail.Recall) ?? Check(detail.Memory);
                foreach (var text in InteractionText(detail)) failure ??= Check(text);
            }
        }
        if (failure.HasValue) return null;

        PassageIssue? CheckChoice(DetourChoice choice)
        {
            if (WorldLaws.NamesOperation(scene,choice.Label)) return PassageIssue.Condition;
            var issue = Check(choice.Label) ?? Check(choice.Outcome);
            if (choice.Location is { } location) issue ??= Check(location);
            if (choice.Next is { } next)
                foreach (var child in next) issue ??= CheckChoice(child);
            return issue;
        }

        var choices = new List<DetourChoice>();
        foreach (var choice in candidate.Choices)
        {
            if (choice.Commitment != null && freedom != NarrativeFreedom.Free) continue;
            var issue = CheckChoice(choice);
            if (issue is null)
            {
                var keep = choice.Intention is not { } proposal || !candidate.Independent && !candidate.Visiting &&
                    choice.Commitment == null && (selected != null || evidence?.Contains(proposal.Evidence,StringComparison.Ordinal) == true) &&
                    ReaderIntentions.CanRemember(book,scene,state,proposal,choice.Outcome,items);
                choices.Add(keep ? choice : choice with { Intention = null });
            }
            else if (candidate.Independent || issue == PassageIssue.Custody && selected is null)
            {
                // A new proposal declares one object ledger for the entire scene.
                // Any omitted transfer invalidates that declaration.
                failure = issue;
                return null;
            }
            else failure ??= issue;
        }
        return candidate with { Choices = choices };
    }
}
