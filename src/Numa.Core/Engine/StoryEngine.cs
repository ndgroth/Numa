using System.Text;

namespace Numa.Core;

public static class StoryEngine
{
    public const int MaximumSuggestions = 4;

    public static IEnumerable<string> ViewpointTraits(BookEdition book, Scene scene, Reading reading) =>
        (book.Characters.FirstOrDefault(character => character.Id == scene.ViewpointId)?.ViewpointTraits ?? [])
            .Concat(scene.ViewpointTraits).Concat(IncidentalActions.TraitsFor(scene, reading)).Distinct(StringComparer.Ordinal);

    public static IReadOnlyList<ArcPosition> CurrentBeats(BookEdition book, Reading reading) =>
        BeatsAt(book, CurrentScene(book, reading), reading);

    // Display callers already have the validated scene and may retain only the
    // recent receipts used to derive a visible thread.
    internal static IReadOnlyList<ArcPosition> BeatsAt(BookEdition book, Scene scene, Reading reading)
    {
        if (book.Arcs.Count == 0) return EmergentThreads.Visible(book,reading);
        var index = book.BeatIndex ?? IndexBeats(book, book.Scenes.ToDictionary(s => s.Id), book.Facts.ToDictionary(f => f.Id));
        var held = reading.Facts.ToHashSet(StringComparer.Ordinal);
        var positions = index[scene.Id].Where(entry => entry.Beat.Requires.All(held.Contains) && !entry.Beat.Forbids.Any(held.Contains))
            .Select(entry => entry.Position);
        var seen = reading.Progress.Where(p => p.Change.KnownTo.Contains(scene.ViewpointId)).Reverse()
            .DistinctBy(p => p.Change.ArcId).Where(p => p.Change.ReaderLabel is not null).ToDictionary(p => p.Change.ArcId);
        return positions.Where(p => !seen.ContainsKey(p.ArcId)).Concat(book.Arcs.Where(a => a.ReaderVisible && seen.ContainsKey(a.Id))
            .Select(a => new ArcPosition(a.Id,a.Title,seen[a.Id].Change.Stage,seen[a.Id].Change.ReaderLabel!,true) { Kind = a.Kind }))
            .Concat(EmergentThreads.Visible(book,reading)).ToList();
    }

    internal static ILookup<string, AnchoredBeat> IndexBeats(BookEdition book, IReadOnlyDictionary<string, Scene> scenes,
        IReadOnlyDictionary<string, FactDefinition> facts) =>
        (from arc in book.Arcs
         from beat in arc.Beats
         let guards = beat.Requires.Concat(beat.Forbids).Select(id => facts[id]).ToArray()
         from id in beat.Scenes
         // Even the absence of a private event can give away what happened offscreen.
         let visible = arc.ReaderVisible && guards.All(fact => FactVisibility.ForViewpoint(fact, scenes[id]))
         select new AnchoredBeat(id, beat, new(arc.Id, arc.Title, beat.Id, beat.Title, visible) { Kind = arc.Kind }))
        .ToLookup(entry => entry.SceneId, StringComparer.Ordinal);

    public static Reading Start(BookEdition book, string? scenarioId = null)
    {
        book.Validate();
        return new EditionOpening(book).Start(scenarioId);
    }

    public static IReadOnlyList<StoryAction> Available(BookEdition book, Reading reading)
    {
        var scene = CurrentScene(book, reading);
        if (reading.Branch is not null || ReadingWorld.Position(reading) >= 0)
            return ReadingWorld.Available(book,scene,reading);
        var facts = reading.Facts.ToHashSet(StringComparer.Ordinal);
        var visited = Visited(reading);
        var choices = EligibleActions(book, scene, facts, visited);
        FilterAuthored(book,scene,reading,facts,choices,includeReplies:true);
        choices.RemoveAll(a=>!ExchangeRule.Eligible(book,scene,reading,a));
        if (scene.ReplyReturn != null)
            return choices.Where(a => scene.Actions.Any(local => local.Id == a.Id)).ToList();
        if (!scene.Ending)
        {
            if (ScenePossessions.CanTransfer(scene))
                choices.AddRange(IncidentalActions.Transfers(book, scene, reading));
            choices.AddRange(IncidentalActions.Reactions(scene, reading));
            choices.AddRange(CharacterExchanges.Requests(book, scene, reading));
            choices.AddRange(EmotionalContinuity.Followups(book,scene,reading));
            book.ResponseIndex?.OfferRecalls(book,scene,reading,choices);
            choices.AddRange(PhysicalItems.Uses(book,scene,reading));
            if (book.FormatVersion >= 21) choices.AddRange(DeductionDialogue.Actions(book,scene,reading));
            choices.AddRange(CharacterAccounts.Reports(book,scene,reading));
            choices.AddRange(ReadingWorld.Available(book,scene,reading));
            choices.AddRange(ReadingWorld.Recall(book,scene,reading,choices));
            choices.AddRange(WorldLaws.Discover(book,scene,reading,choices));
            choices.AddRange(StoryTime.Actions(book,scene,reading));
            choices.AddRange(PovChoices.ChapterPeers(book,scene.At(reading)).Select(role => role.Action));
            EncounterChoices.Append(book, scene, reading, choices);
            choices.AddRange(ReaderIntentions.Responses(book,scene,reading));
            choices.RemoveAll(a=>ReadingConcepts.Denied(scene,reading,a) || !Embodiment.Eligible(scene,reading,a));
            choices.AddRange(ReadingConcepts.Actions(book,scene,reading,choices));
            ConsequenceActions.Append(book,scene,reading,choices);
            ActionDiscovery.Append(book,scene,reading,choices);
            SocialInteractions.Append(book,scene,reading,choices);
            InteriorLife.Offer(book,scene,reading,choices);
        }
        if (book.FormatVersion >= 20) Correspondence.ResolveAnswers(book,scene,reading,choices);
        if (scene.HistoryScope != null && book.FormatVersion >= BookEdition.FutureFormat)
            choices.RemoveAll(a => !HistoryReturn.Eligible(book,scene,reading,a,visited));
        ParticipationRules.Filter(reading, choices);
        book.Continuations?.Append(book, scene, reading, choices);
        EncounterMemory.KeepSoleExit(book, scene, reading, choices);
        return choices;
    }

    // Test an authored movement before exposing a response to an exchange.
    // The exchange itself is still required by Available and ApplyResolved.
    // Do not call Available here, since it is asking this very question.
    internal static bool RouteFeasible(BookEdition book,Scene scene,Reading reading,StoryAction route)
    {
        var facts=reading.Facts.ToHashSet(StringComparer.Ordinal);
        if (!scene.Actions.Contains(route) || !IsEligible(route,facts) ||
            !ExchangeRule.CapabilityAllows(book,scene,reading,route)) return false;
        var choices=new List<StoryAction>{route};
        FilterAuthored(book,scene,reading,facts,choices,includeReplies:false);
        return choices.Contains(route) && !ReadingConcepts.Denied(scene,reading,route) &&
            Embodiment.Eligible(scene,reading,route) && HistoryReturn.Eligible(book,scene,reading,route);
    }

    private static void FilterAuthored(BookEdition book,Scene scene,Reading reading,HashSet<string> facts,
        List<StoryAction> choices,bool includeReplies)
    {
        if (book.Ambitions is {} ambitions)
            choices.RemoveAll(action=>!ambitions.Eligible(scene,reading,action));
        PerspectiveHistory.Filter(book,scene,reading,choices);
        if (includeReplies && book.FormatVersion >= ReplyHistory.SpokenFormat && reading.SocialHistory.Count > 0)
            ReplyHistory.Append(book, scene, reading, choices);
        if (book.ResponseIndex is { } responses)
            choices.RemoveAll(a => !responses.Eligible(scene, reading, a));
        if (book.FormatVersion >= 20) ActivityProgress.Project(book,scene,reading,choices);
        choices.RemoveAll(a => !WorldRules.Eligible(book,scene,reading,a) || !Situations.Eligible(book,scene,reading,a) ||
            a.Pursuit is { } pursuit && !EmergentThreads.Meets(book,scene,reading,pursuit) ||
            !SocialDynamics.Eligible(scene,reading,a) || a.Hearing?.Eligible(scene,reading)==false ||
            !ParticipationRules.Eligible(book,scene,reading,a) ||
            !InteriorLife.Eligible(book,scene,reading,a) || !IndependentReaction.Eligible(book,scene,reading,a) ||
            !EvidenceHistory.Eligible(book, scene, reading, a) ||
            !Correspondence.Eligible(book, scene, reading, a) ||
            a.Inspection is { } inspection && !inspection.Accessible(book,scene,reading) ||
            !Carriers.Eligible(book, scene, reading, a) || !Cooperation.Eligible(book,scene, reading, a) ||
            !CharacterReality.Eligible(scene,reading,a) ||
            !SceneContinuity.Matches(a.Held,reading) || !StoryProgress.Matches(book,scene,reading,a.Object) ||
            !a.ArcRequires.All(r => StoryProgress.Meets(reading,r,scene.ViewpointId)) ||
            !CharacterAccounts.Matches(reading,a.BeliefRequires) ||
            !KnowledgeHistory.Matches(reading, scene.ViewpointId, a.KnowledgeRequires) ||
            a.Handoff is { } handoff && (handoff.SourceEvent is {} occurred && facts.Contains(occurred) ||
                !ScenePossessions.CanHandOver(scene,reading,handoff)) ||
            a.Exchange is { } deal && !ScenePossessions.CanExchange(scene, reading, deal));
    }

    public static IReadOnlySet<string> Visited(Reading reading)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { reading.SceneId };
        foreach (var turn in reading.Turns)
        {
            visited.Add(turn.FromSceneId);
            visited.Add(turn.SceneId);
        }
        return visited;
    }

    public static IReadOnlyList<StoryAction> MenuPool(BookEdition book, Reading reading)
    {
        var choices = Available(book, reading);
        var scene = CurrentScene(book, reading);
        if (PovChoices.IsPicker(book, scene)) return choices;
        return choices.Where(a => !ReadingControls.Utility(a)).ToList();
    }

    public static IReadOnlySet<string> VisitedForViewpoint(BookEdition book, Reading reading, string viewpointId)
    {
        return Visited(reading).Where(id=>book.FindScene(id)?.ViewpointId==viewpointId).ToHashSet(StringComparer.Ordinal);
    }

    public static IReadOnlyList<StoryAction> Suggest(BookEdition book, Reading reading)
    {
        var scene = CurrentScene(book, reading);
        var held = reading.Facts.ToHashSet(StringComparer.Ordinal);
        var visited = Visited(reading);
        var choices = ReadingControls.AfterInterventions(scene, MenuPool(book, reading));
        if (choices.Count == 0) return [];
        var shared = book.RulesByAction;
        var recentEvidence = choices.Count > MaximumSuggestions
            ? DecisionEvidence.Latest(book, scene, reading) : null;
        var recent = reading.Turns.TakeLast(8).Where(t => book.ScenesById.TryGetValue(t.FromSceneId,out var previous) &&
            previous.ViewpointId == scene.ViewpointId).ToArray();
        var interests = recent.Where(t => t.Topic != null).CountBy(t => t.Topic!,StringComparer.Ordinal)
            .ToDictionary(x => x.Key,x => x.Value,StringComparer.Ordinal);
        var quiet = recent.TakeLast(3).Count(t => t.ActionId is "survey-scene" or "observe-surroundings" or "wait-in-place" ||
            book.ScenesById[t.FromSceneId].Actions.Any(a => a.Id == t.ActionId && a.Quiet)) >= 2;
        var lastUse = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var turn in reading.Turns.TakeLast(32))
            if (turn.FromSceneId == scene.Id || shared.ContainsKey(turn.ActionId))
                lastUse[turn.ActionId] = turn.Revision;

        var due = ReaderIntentions.Visible(book,scene,reading,choices).Select(card => card.ReadyAction).OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var pattern=ReaderPattern.Learn(book,reading);
        var alternatives=ReadingWorld.PurposeAlternatives(book,scene,reading,choices);
        var profile = choices.Count > 1 ? ProfileChoiceRanking.For(book, scene, reading) : null;
        var ranked = choices.Select(action =>
        {
            shared.TryGetValue(action.Id, out var rule);
            var evidence = action.Requires.Count + action.SituationRequires.Count + (rule?.Visited.Count ?? 0);
            var changesState = action.SituationChanges.Count > 0 ||
                action.Add.Any(id => !held.Contains(id)) || action.EffectiveRemovals.Any(held.Contains);
            var destination = action.To is not null && action.To != scene.Id;
            return new
            {
                Action = action,
                LastUse = lastUse.GetValueOrDefault(action.Id, -1),
                BuildsOnDecision = action.ContinuationOf != null || recentEvidence?.Supports(action) == true ||
                    !lastUse.ContainsKey(action.Id) && Wardrobe.RecalledChoice(scene,action),
                Earned = book.ResponseIndex?.IsOpportunity(scene, action) == true,
                Priority = due.Contains(action.Id) || StoryEvents.IsTimely(book,scene,reading,action),
                Interest = action.Topic is null ? 0 : interests.GetValueOrDefault(action.Topic),
                Personal = pattern.Interest(action),
                Preference = profile?.Preference(action) ?? 0,
                Skipped = recent.Count(t => t.ActionId != action.Id && t.FromSceneId == scene.Id && t.Offered?.Contains(action.Id) == true),
                Quiet = quiet && action.Quiet,
                Evidence = evidence,
                ChangesState = changesState,
                Destination = destination,
                NewDestination = destination && !visited.Contains(action.To!)
            };
        }).OrderBy(choice => choice.Action.IsConversation && (choice.Preference <= 0 || choice.Skipped > 0))
          .ThenByDescending(choice => choice.Priority)
          .ThenByDescending(choice => choice.Action.Forecast?.Evaluate(reading, scene.ViewpointId).Score ?? 0)
          .ThenByDescending(choice => EncounterChoices.IsResponse(choice.Action))
          .ThenByDescending(choice => choice.BuildsOnDecision)
          .ThenByDescending(choice => alternatives?.Contains(choice.Action.Id)==true)
          .ThenByDescending(choice => choice.Action.SourceUse?.Discovered == true || choice.Action.IsConcept)
          .ThenByDescending(choice => choice.Interest)
          .ThenByDescending(choice => choice.Quiet)
          .ThenBy(choice => choice.LastUse)
          // A recent pass over the same suggestion cancels its profile boost.
          // Reader commitments, forecasts and previous use retain priority.
          .ThenByDescending(choice => choice.Personal + ProfileChoiceRanking.Adjusted(choice.Preference, choice.Skipped > 0))
          .ThenBy(choice => choice.Skipped)
          .ThenByDescending(choice => choice.Evidence)
          .ThenByDescending(choice => choice.NewDestination)
          .ThenByDescending(choice => choice.ChangesState)
          .ToList();

        // Keep a route onward on the menu. The remaining places reflect opportunities the
        // reader has earned, changes they can still make, and choices they have yet to try.
        var earned = book.ResponseIndex == null ? null : ranked.FirstOrDefault(choice => choice.Earned);
        var forward = ranked.FirstOrDefault(choice => choice.NewDestination) ??
            ranked.FirstOrDefault(choice => choice.Destination);
        if (forward?.Earned == true)
            forward = ranked.FirstOrDefault(choice => choice.NewDestination && !choice.Earned) ??
                ranked.FirstOrDefault(choice => choice.Destination && !choice.Earned) ?? forward;
        var menu = new List<StoryAction>(MaximumSuggestions);
        if (forward is not null) menu.Add(forward.Action);
        if (reading.Turns.LastOrDefault()?.Participation?.Progress is { } sequence && sequence.Completed < sequence.Total)
        {
            void Keep(StoryAction? option)
            {
                if (option != null && !menu.Contains(option)) menu.Add(option);
            }
            Keep(choices.FirstOrDefault(a => a.Participation is { Kind:"withdrawn", ByPartner:false }));
            Keep(choices.FirstOrDefault(a => a.Participation is { Kind:"withdrawn", ByPartner:true, Stage:not null }) ??
                choices.FirstOrDefault(a => a.Participation?.Kind is "resumed" or "voluntary"));
            Keep(choices.FirstOrDefault(a => a.Participation is { Kind:"suspended", ByPartner:false }));
        }
        // A visible attempt needs an immediate opportunity to resist,
        // alongside the ordinary way onward and any mandatory stop controls.
        foreach (var choice in choices.Where(a=>a.ExchangeRequires?.Stage is "resist" or "go" or "summoned")
            .OrderByDescending(a=>a.ExchangeRequires!.Stage=="resist"))
            if (menu.Count<MaximumSuggestions && !menu.Contains(choice)) menu.Add(choice);
        // Keep an earned invitation visible alongside the option to decline.
        if (earned is not null && menu.Count < MaximumSuggestions && !menu.Contains(earned.Action)) menu.Add(earned.Action);
        if (reading.Turns.LastOrDefault()?.Participation is { Kind:"agreed", Progress:null })
        {
            foreach (var choice in new[] { choices.FirstOrDefault(a => a.Participation is { Kind:"withdrawn", ByPartner:false }),
                choices.FirstOrDefault(a => a.Participation?.Kind == "voluntary") })
            if (choice != null && menu.Count<MaximumSuggestions && !menu.Contains(choice)) menu.Add(choice);
        }
        // ReplyHistory puts the nearest deadlines first. Reserve the decision
        // together so a crowded menu never shows acceptance without refusal.
        static bool OfferDecision(StoryAction action) => action.ReplyFollowUp?.Kind is "accept" or "decline";
        foreach (var group in choices.Where(OfferDecision).GroupBy(a => a.ReplyFollowUp!.Cause.Key))
        {
            if (group.Count() > MaximumSuggestions - menu.Count) break;
            menu.AddRange(group);
        }
        var timely = OpportunityWindows.Timely(book, scene, reading, choices)
            .FirstOrDefault(action => !OfferDecision(action) && !menu.Contains(action));
        foreach (var choice in choices.Where(a=>a.Interaction?.ExchangeFollowUp==true))
            if (menu.Count < MaximumSuggestions && !menu.Contains(choice)) menu.Add(choice);
        foreach (var choice in choices.Where(a=>a.AfterReaction!=null || a.AfterInterior!=null || a.IsInterior || a.ExchangeRequires!=null))
            if (menu.Count < MaximumSuggestions && !menu.Contains(choice)) menu.Add(choice);
        var transfer = ranked.FirstOrDefault(choice => choice.Action.AnswersLoanRequest) ??
            ranked.FirstOrDefault(choice => choice.Action.FollowupOfRevision.HasValue) ??
            ranked.FirstOrDefault(choice => (choice.Action.Transfer is not null || choice.Action.CharacterReaction) && choice != forward);
        if (menu.Count < MaximumSuggestions && transfer is not null && !menu.Contains(transfer.Action)) menu.Add(transfer.Action);
        var exploration = ranked.FirstOrDefault(choice => choice.Action.Id == scene.Id + ".followed-up.action" ||
            choice.Action.Id == scene.Id + ".explored.action");
        if (menu.Count < MaximumSuggestions && timely != null && !menu.Contains(timely)) menu.Add(timely);
        foreach (var choice in ranked.Where(c => c.Action.ContinuationOf != null))
            if (menu.Count < MaximumSuggestions && !menu.Contains(choice.Action)) menu.Add(choice.Action);
        if (menu.Count < MaximumSuggestions && book.ResponseIndex?.NextEncounter(book,scene,reading) != null &&
            choices.FirstOrDefault(c=>c.Id=="clock:decision" && c.IsReaderControl) is { } pending &&
            !menu.Contains(pending)) menu.Add(pending);
        if (book.Ambitions is {} ambitions)
        {
            var local=choices.Where(c=>!menu.Contains(c) && ambitions.IsLocalChoice(scene,c)).ToArray();
            if (local.Length<=MaximumSuggestions-menu.Count) menu.AddRange(local);
            if (menu.Count<MaximumSuggestions && ambitions.NextVisible(book,scene,reading)!=null &&
                choices.FirstOrDefault(c=>c.Id=="clock:decision" && c.IsReaderControl) is {} wait &&
                !menu.Contains(wait)) menu.Add(wait);
        }
        foreach (var reply in choices.Where(c => c.IsReplyFollowUp && !OfferDecision(c)))
            if (menu.Count < MaximumSuggestions && !menu.Contains(reply)) menu.Add(reply);
        var pause = ranked.FirstOrDefault(c => c.Action.PauseFor != null && c.Skipped == 0);
        if (menu.Count < MaximumSuggestions && pause != null && !menu.Contains(pause.Action)) menu.Add(pause.Action);
        if (menu.Count < MaximumSuggestions && exploration is not null && !menu.Contains(exploration.Action))
            menu.Add(exploration.Action);
        menu.AddRange(ranked.Where(choice => !OfferDecision(choice.Action) && !menu.Contains(choice.Action))
            .OrderByDescending(choice => !choice.Destination && choice.Action.EmotionalEffect != null && choice.LastUse < 0)
            .Take(MaximumSuggestions - menu.Count).Select(choice => choice.Action));
        return menu;
    }

    public static Reading Apply(BookEdition book, Reading reading, string actionId, int? sourceThrough = null)
    {
        var scene = CurrentScene(book, reading);
        var allowed = Available(book,reading);
        var action = allowed.FirstOrDefault(candidate => candidate.Id == actionId);
        if (action is null)
            throw new InvalidOperationException($"Action '{actionId}' is unavailable in scene '{scene.Id}'.");
        if (sourceThrough is int cut && !scene.Interventions.Any(i => i.ActionId == actionId && i.Offset == cut))
            throw new InvalidOperationException("This action is unavailable at the requested source position.");
        return DecisionAnalysis.Resolve(book,reading,scene,action,allowed,sourceThrough);
    }

    // Composition consumes the receipt of the actual transition. A caller cannot
    // substitute another action, passage or branch after effects have resolved.
    public static Turn ResolvedTurn(BookEdition book, Reading before, StoryAction action, Reading after)
    {
        var origin = CurrentScene(book,before);
        var destination = CurrentScene(book,after);
        ContinuationIndex.Verify(book, before, action);
        if (!HistoryReturn.Eligible(book,origin,before,action) ||
            before.Id != after.Id || after.Revision != before.Revision + 1 ||
            after.Turns.LastOrDefault() is not { } turn || turn.Revision != after.Revision ||
            turn.FromSceneId != origin.Id || turn.SceneId != destination.Id ||
            turn.Minute != after.Minute || turn.Label != action.Label || turn.ContinuationOf != action.ContinuationOf ||
            turn.ReportedSpeech != action.ReportedSpeech ||
            turn.Wear != (ActionTiming.WasInterrupted(turn) ? null : Wardrobe.Receipt(origin,before,action)) ||
            turn.Participation != ParticipationRules.Receipt(book,origin,before,action) ||
            turn.Interior != (ActionTiming.WasInterrupted(turn) ? null : InteriorLife.Receipt(book,origin,before,action)) ||
            !IndependentReaction.Eligible(book,origin,before,action))
            throw new InvalidOperationException("The resolved turn does not match this reading and action.");
        var elapsed = turn.Minute - before.Minute;
        var duration = WorldRules.Duration(origin, action);
        var outcome = action.Result(book,origin,before);
        if (!(outcome.Response?.Matches(turn.Response) ?? turn.Response == null))
            throw new InvalidOperationException("The reaction does not match the witnessed choice.");
        if (action.RememberedResponse!=null && turn.OfferRevision!=action.RememberedResponse ||
            turn.OfferRevision is int offer && (book.ResponseIndex == null ||
            !book.ResponseIndex.Eligible(origin,before,action,out var from) || offer != from))
            throw new InvalidOperationException("The selected opportunity does not match the earlier reply.");
        if (action.Timing is { } timing && ActionTiming.WasInterrupted(turn))
        {
            if (action.Id != ActionTiming.SelectedActionId(turn) || destination.Id != origin.Id || elapsed <= 0 || elapsed > duration ||
                turn.Passage != timing.Interrupted || turn.Speech != null)
                throw new InvalidOperationException("The interrupted turn does not match this reading and action.");
        }
        else if (turn.ActionId != action.Id || turn.Passage != outcome.Passage ||
            destination.Id != (outcome.To ?? origin.Id) || elapsed != duration)
            throw new InvalidOperationException("The resolved turn does not match this reading and action.");
        return turn;
    }

    public static Reading RecordDetour(BookEdition book, Reading reading, string label, string passage, bool remember,
        BranchTurn? branch = null)
    {
        var scene = CurrentScene(book, reading);
        if (book.AuthorPolicy != null && (!AuthorialIntegrity.CanInventSequence(book,scene) ||
            branch != null && !book.AuthorPolicy.AlternativeEndings))
            throw new InvalidOperationException("This edition does not allow that side scene.");
        return RecordSideTurn(book,reading,scene,label,passage,remember,branch);
    }

    // Leaving an optional encounter must remain possible when additional
    // writing is disabled. Neither wording nor a branch can be supplied here.
    internal static Reading ResumeDetour(BookEdition book,Reading reading) =>
        RecordSideTurn(book,reading,CurrentScene(book,reading),"Return to the story","Return to the story",false,null);

    private static Reading RecordSideTurn(BookEdition book,Reading reading,Scene scene,
        string label,string passage,bool remember,BranchTurn? branch)
    {
        if (scene.Ending || string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(passage) || label.Length > 600 ||
            passage.Length > 4000 && (remember || passage != SceneContinuity.Passage(scene,reading)))
            throw new InvalidOperationException("This side scene is unavailable.");
        var route = ReadingWorld.Advance(reading,branch,passage);
        var next = ApplyResolved(book, reading, new StoryAction { Id = "reader-detour", Label = label, Passage = passage })
            with { Branch = route };
        if (!remember) return next;
        var memory = new CharacterMemory(scene.ViewpointId, scene.ViewpointId, "observed-detail", passage, scene.Id, next.Revision);
        return next with { CharacterMemories = [..next.CharacterMemories, memory] };
    }

    internal static Reading ApplyResolved(BookEdition book, Reading reading, StoryAction action, int? sourceThrough = null,
        WatchCondition? until = null) =>
        Transition(book,reading,action,sourceThrough,until,routePreview:false);

    // A proposed approach precedes its speech receipt. Test only approved
    // route legs, without asking Available to plan this same route again.
    internal static Reading? PreviewApproach(BookEdition book,Scene scene,Reading state,StoryAction route)
    {
        if (route.ExchangeRequires?.Stage is not ("go" or "summoned") ||
            scene.Id!=state.SceneId || !RouteFeasible(book,scene,state,route)) return null;
        try { return Transition(book,state,route,null,null,routePreview:true); }
        catch (InvalidOperationException) { return null; }
    }

    private static Reading Transition(BookEdition book,Reading reading,StoryAction action,int? sourceThrough,
        WatchCondition? until,bool routePreview)
    {
        if ((reading.Branch is not null || ReadingWorld.Position(reading) >= 0) &&
            action.Id != "reader-detour" && action.WorldAction == null)
            throw new InvalidOperationException("Fork before this decision to follow the original route.");
        var scene = CurrentScene(book, reading);
        if (action.WorldAction is { } world && !AuthorialIntegrity.AllowsWorldAction(book,scene,reading,world))
            throw new InvalidOperationException("This edition does not allow that additional action.");
        ContinuationIndex.Verify(book, reading, action);
        if (!HistoryReturn.Eligible(book,scene,reading,action))
            throw new InvalidOperationException("The reading has no verified return to this encounter.");
        if (!ParticipationRules.Eligible(book,scene,reading,action))
            throw new InvalidOperationException("That decision is unavailable in this encounter.");
        if (!IndependentReaction.Eligible(book,scene,reading,action))
            throw new InvalidOperationException("This reaction has not been observed.");
        if (!routePreview && !ExchangeRule.Eligible(book,scene,reading,action))
            throw new InvalidOperationException("This choice requires a different conversation.");
        var interior = InteriorLife.Receipt(book,scene,reading,action);
        if (book.Ambitions?.Eligible(scene,reading,action)==false)
            throw new InvalidOperationException("That opportunity is unavailable in this reading.");
        var minutes = WorldRules.Duration(scene,action);
        int? offeredBy = null;
        if (book.ResponseIndex?.Eligible(scene,reading,action,out offeredBy) == false)
            throw new InvalidOperationException("This opportunity is no longer available.");
        if (action.Pursuit is { } pursuit && !EmergentThreads.Meets(book,scene,reading,pursuit))
            throw new InvalidOperationException("This character has not earned that choice.");
        if (!Embodiment.Eligible(scene,reading,action) || ReadingConcepts.Denied(scene,reading,action))
            throw new InvalidOperationException("The current physical situation or a prior commitment prevents this action.");
        if (minutes > int.MaxValue - reading.Minute || reading.Revision == int.MaxValue)
            throw new InvalidOperationException("This turn exceeds the supported clock or revision range.");

        var before = reading;
        int? firstSituationChange = null;
        if (action.Timing is { } timing)
        {
            (reading, action, minutes) = timing.Resolve(book, scene, reading, action, minutes,until);
            firstSituationChange = reading.SituationHistory.Count;
            scene = scene.Canonical.At(reading);
        }
        var outcome = action.Result(book,scene,before);
        var destination = outcome.To is null ? scene : book.Scenes.First(s => s.Id == outcome.To);
        if (firstSituationChange == null && destination.ViewpointId == scene.ViewpointId &&
            StoryEvents.BeforeCompletion(book,scene,destination,reading,minutes,
                leavingSite:book.FormatVersion >= BookEdition.SimulationFormat && action.WorldAction?.Kind == "go") is { } elapsed)
        {
            reading = elapsed;
            firstSituationChange = reading.SituationHistory.Count;
            scene = scene.Canonical.At(reading);
            if (outcome.To == null) destination = scene;
            if (action.Participation != null && (!ParticipationRules.Eligible(book,scene,reading,action) ||
                !Situations.Eligible(book,scene,reading,action)))
                throw new InvalidOperationException("The circumstances changed before this decision could be completed.");
        }

        var facts = reading.Facts.ToHashSet(StringComparer.Ordinal);
        facts.ExceptWith(action.EffectiveRemovals);
        facts.UnionWith(action.Add);
        if (action.Hearing is {} hearing && (!scene.Actions.Contains(action) || !hearing.Eligible(scene,reading) ||
            !outcome.Passage.StartsWith(action.Passage,StringComparison.Ordinal)))
            throw new InvalidOperationException("The selected conversation is no longer available.");
        if (scene.WearSources != null && firstSituationChange != null && !Embodiment.Eligible(scene,reading,action))
            throw new InvalidOperationException("The physical conditions changed during this action.");
        var turn = new Turn
        {
            Revision = reading.Revision + 1,
            Minute = reading.Minute + minutes,
            FromSceneId = scene.Id,
            SceneId = destination.Id,
            Location = destination.Location,
            ActionId = action.Id,
            Attempt = action.Attempt,
            Label = action.Label,
            ReportedSpeech = action.ReportedSpeech,
            Speech = book.ResponseIndex?.Speech(outcome.Response, outcome.Passage, action.Speech)
                ?? (action.Speech.Count == 0 ? null : action.Speech),
            Passage = outcome.Passage,
            Wear = Wardrobe.Receipt(scene,before,action),
            Participation = ParticipationRules.Receipt(book,scene,before,action),
            Interior = interior,
            Response = outcome.Response,
            OfferRevision = offeredBy,
            ContinuationOf = action.ContinuationOf,
            ReviewFocus = action.ReviewFocus,
            ReviewKey = action.ReviewKey,
            Topic = action.Topic
        };

        // A private turn records only the decision. It cannot consume time,
        // advance work, teach a bystander, move an item or grant permission.
        if (interior!=null && ActionTiming.WasInterrupted(turn)) turn=turn with { Interior=null };
        if (action.IsInterior)
            return before with { Revision=turn.Revision, Turns=[..before.Turns,turn] };
        var items = action.Transfer is null ? reading.PersonalItems : reading.PersonalItems.Select(item =>
            item.Id == action.Transfer.ItemId ? item with { HolderId = action.Transfer.RecipientId, Container = null, Placement = null } : item).ToList();
        if (action.ItemUpdate is { } updated)
            items = items.Any(i => i.Id == updated.Id)
                ? items.Select(i => i.Id == updated.Id ? updated : i).ToList() : [..items,updated];
        var memories = new List<CharacterMemory>(reading.CharacterMemories);
        if (!action.IsConcept && action.SourceUse is { Discovered: true, InferenceEvidence: { } noticed })
            memories.Add(new(scene.ViewpointId, scene.ViewpointId, "observed-detail", action.SourceUse.Observation ?? noticed, scene.Id, turn.Revision,
                ItemId: action.ItemUpdate?.Id) { TriggerActionId = action.Id });
        if (action.RememberPassage ||
            action.Add.Any(id=>book.FixtureFacts.ContainsKey(id) && !reading.Facts.Contains(id)) ||
            action.Remove.Any(id=>book.FixtureFacts.ContainsKey(id) && reading.Facts.Contains(id)))
            memories.Add(new(scene.ViewpointId,scene.ViewpointId,"observed-detail",action.Passage,scene.Id,turn.Revision));
        if (action.Transfer is not null && action.SocialResponse is null)
            memories.Add(new(action.Transfer.RecipientId, scene.ViewpointId, "received-item",
                reading.PersonalItems.Single(item => item.Id == action.Transfer.ItemId).Name, scene.Id, turn.Revision,
                scene.People.Single(person => person.Id == action.Transfer.RecipientId).SubjectName, action.Transfer.ItemId));
        if (destination.ViewpointId == scene.ViewpointId && (action.WitnessSummary!=null || action.Hearing!=null))
            Attention.WitnessAction(scene, reading, action, turn.Revision, memories);
        else if (book.VisibleActions.TryGetValue((scene.Id, action.Id), out var sight))
            ActionSight.Record(sight, scene, reading, action, turn, memories);
        var beliefs = reading.CharacterBeliefs;
        if (action.Transfer is not null && action.SocialResponse is null)
        {
            var old = beliefs.FirstOrDefault(b => b.CharacterId == action.Transfer.RecipientId && b.SubjectId == scene.ViewpointId && b.Kind == "received-item");
            beliefs = beliefs.Where(b => b != old).ToList();
            beliefs.Add(new(action.Transfer.RecipientId, scene.ViewpointId, "received-item", Math.Min((old?.Strength ?? 0) + 1, 10)));
        }
        var result = reading with
        {
            SceneId = destination.Id,
            Minute = turn.Minute,
            Revision = turn.Revision,
            Facts = facts.Order(StringComparer.Ordinal).ToList(),
            PersonalItems = items,
            CharacterMemories = memories,
            CharacterBeliefs = beliefs,
            Turns = [.. reading.Turns, turn]
        };
        if (action.Id is WorldStudy.ActionId or CharacterRecall.ActionId) return result;
        if (action.FulfillsIntention != null)
            return ReaderIntentions.Record(book,scene,before,result,action);
        result = PredictionLearning.BeginChoice(book, scene, before, result, action);
        if (!ActionTiming.WasInterrupted(turn))
            result = ReaderIntentions.Record(book,scene,before,result,action);
        result = CorrectionHistory.RecordDecision(book,scene,before,result,action);
        result = ReadingConcepts.Record(book,scene,before,result,action);
        result = Embodiment.Record(scene,reading,result,action);
        if (action.Id == "reader:instruction") return ReaderIntentions.CompleteAmounts(book,scene,result);
        if (action.SocialResponse is { } response) result = CharacterExchanges.Remember(result, scene, response);
        if (action.Exchange is { } deal) result = ScenePossessions.Exchange(scene, result, deal);
        if (action.Handoff is { } handoff) result = ScenePossessions.HandOver(scene, result, handoff);
        if (action.Account is { } account) result = CharacterAccounts.Record(result,scene,account,book.FormatVersion);
        if (action.Hearing is {} spoken) result=spoken.RecordReports(book,scene,result,action);
        if (action.Inspection is { } inspection) result = inspection.Record(book,scene,before,result,action);
        if (scene.SearchAccess?.Contains(action.Id)==true) result=Inspection.RecordAccess(scene,action,result);
        if (action.Discretion is { } discretion) result=discretion.Record(scene,before,result);
        result = EvidenceHistory.Record(book, scene, result, action);
        result = EmotionalContinuity.Remember(result,scene,action);
        // Pagination is local. Commit only the events read through a selected marker
        // or the chapter's end. Switching to an earlier viewpoint starts its own encounter.
        if (scene.SourceHandoffs.Count > 0 || scene.SourceSituations.Count > 0)
        {
            if (destination.Id != scene.Id && destination.ViewpointId == "source-narrator" &&
                (destination.Ending || destination.Chapter > scene.Chapter))
                sourceThrough ??= scene.Passage.Length;
            else if (destination.Chapter == scene.Chapter && destination.ViewpointId != scene.ViewpointId)
                sourceThrough ??= destination.SourceEntryOffset;
            if (sourceThrough is int offset)
            {
                result = ScenePossessions.ReadSourceThrough(scene,result,offset);
                result = Situations.ReadSourceThrough(book,scene,result,offset);
            }
        }
        result = Situations.Apply(book,result,action.SituationChanges,SituationCause.Action,action.Id,scene.Id);
        bool revisit = destination.Id != scene.Id && destination.SituationChanges.Count > 0 &&
            result.Turns.Any(t => t.FromSceneId == destination.Id);
        if (destination.Id != scene.Id && !revisit)
            result = Situations.Enter(book,destination,result);
        result = ReadingWorld.RecordAction(scene,result,action);
        result = StoryTime.Advance(book,destination,reading,result,action);
        result = CharacterGrowth.Experience(scene,result,action);
        result = SocialDynamics.WitnessChoice(scene,result,action);
        if (book.FormatVersion >= ReplyConsequences.Format || action.IsReplyFollowUp)
            result = ReplyHistory.Record(book, scene, destination, result, action);
        if (book.FormatVersion >= 21)
            result = ObservableChanges.Action(book,scene,reading,result,action);
        result = StoryEvents.Advance(book,scene,destination,result,firstSituationChange:firstSituationChange);
        // A returning observer sees the outcome of an event due at the exact minute of arrival.
        if (revisit && book.FormatVersion >= 25) result = Situations.ObserveOnReturn(book,destination,result);
        result = Correspondence.Record(book, scene, result, action);
        result = Carriers.Record(book, scene, result, action);
        result = Cooperation.Record(book, scene, result, action);
        result = StoryProgress.Record(result,scene.Id,action.ArcChanges);
        result = WorldRules.Resolve(scene,destination,result,action);
        if (destination.Id != scene.Id) result = SceneContinuity.Enter(book,destination,result);
        result = OpportunityWindows.Advance(book, destination, before, result, action);
        result = CharacterGrowth.Observe(scene,destination,result);
        result = CharacterReality.Advance(destination,result,destination.Id==scene.Id ? action.Id : null);
        result = NarrativeDepth.Record(book,scene,destination,before,result,action);
        result = ReaderIntentions.CompleteAmounts(book,destination.At(result),result);
        if (action.Interaction == null && action.Id is not ("speak-to-character" or "reader-detour"))
            result = SocialDynamics.Advance(book,destination,result,destination.Id == scene.Id ? action.Id : null);
        if (book.FormatVersion >= 21)
            result = ObservableChanges.AfterTurn(book,scene,destination,before,result);
        result = ReaderIntentions.Notify(book,destination.At(result),before,result);
        if (routePreview) return result;
        if (action.Interaction==null && action.Id!="speak-to-character" && action.Listening==null)
        {
            result=ConfrontationPlan.OnVisit(book,destination.At(result),result);
            if (result.SocialHistory.Count!=0 && (destination.Id!=scene.Id || destination.Voices!=null) &&
                destination.People.Any(p=>p.CanConverse))
                result=SocialInteractions.RecallWhenPossible(book,destination.At(result),result);
            result=SocialInteractions.PursueObjective(book,scene,destination,result,action);
        }
        if (action.Listening is { } pair) return SocialInteractions.Listen(book,scene.At(result),result,pair);
        return action.Interaction is { } interaction
            ? SocialInteractions.Resolve(book,scene,before,result,action.Id,interaction) : result;
    }

    public static string? ResolveCustom(BookEdition book, Reading reading, string input) =>
        MatchAction(Available(book,reading),input);

    public static string? MatchAction(IReadOnlyList<StoryAction> available, string input)
    {
        var desired = MatchText(input);
        if (desired.Length == 0)
            return null;
        string? match = null;
        foreach (var action in available)
        {
            if (!NamesAction(action,input,desired)) continue;
            if (match is not null)
                return null;
            match = action.Id;
        }
        return match;
    }

    // Keep literal compound IDs for existing scripted readings. A bare verb
    // or a sentence that normalizes to an ID does not specify the target.
    private static bool NamesAction(StoryAction action,string input,string desired)
    {
        bool affirmative = action.Participation?.Kind is "agreed" or "voluntary" or "resumed";
        if (affirmative && input.TrimEnd().EndsWith('?')) return false;
        return MatchText(action.Label)==desired || action.Aliases.Any(alias=>MatchText(alias)==desired) ||
            !affirmative && input.AsSpan().Trim().SequenceEqual(action.Id) && action.Id.AsSpan().IndexOfAny("-_:.")>=0;
    }

    public static bool NamesPreparedAction(BookEdition book, Reading reading, string input)
    {
        var desired = MatchText(input);
        var scene = CurrentScene(book,reading);
        if (scene.Interior is {} moment && InteriorLife.Choices(moment).Any(a=>NamesAction(a,input,desired))) return true;
        return desired.Length > 0 && scene.Actions.Concat(book.Rules.Where(r => r.AppliesTo(scene)).Select(r => r.Action))
            .Any(a => NamesAction(a,input,desired));
    }

    internal static bool IsEligible(StoryAction action, HashSet<string> facts) =>
        action.Requires.All(facts.Contains) && !action.Forbids.Any(facts.Contains);

    private static List<StoryAction> EligibleActions(BookEdition book, Scene scene, HashSet<string> facts, IReadOnlySet<string> visited)
    {
        if (scene.Ending) return [];
        var choices = scene.Actions.Where(action => IsEligible(action, facts)).ToList();
        foreach (var rule in book.Rules)
            if (rule.AppliesTo(scene) && rule.Visited.All(visited.Contains) &&
                !rule.Unvisited.Any(visited.Contains) && IsEligible(rule.Action, facts))
                choices.Add(rule.Action);
        if (choices.Count == 0)
            throw new BookValidationException($"Scene '{scene.Id}' has no legal action and is not an ending.");
        return choices;
    }

    private static Scene CurrentScene(BookEdition book, Reading reading)
    {
        if (reading.BookId != book.Id || reading.Edition != book.Edition)
            throw new InvalidOperationException("The saved reading belongs to a different book or edition.");
        if (reading.Minute < 0 || reading.Revision != reading.Turns.Count)
            throw new InvalidOperationException("The saved reading has an inconsistent clock or turn count.");
        return book.FindScene(reading.SceneId)?.At(reading)
            ?? throw new InvalidOperationException($"The saved reading references unknown scene '{reading.SceneId}'.");
    }

    public static string MatchText(string? text)
    {
        var words = NormalizeWords(text);
        return words.StartsWith("i ",StringComparison.Ordinal) ? words[2..] : words;
    }

    internal static string NormalizeWords(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        var result = new StringBuilder(text.Length);
        var separator = false;
        foreach (var rune in text.Normalize(NormalizationForm.FormKC).EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune))
            {
                if (separator && result.Length > 0)
                    result.Append(' ');
                result.Append(Rune.ToLowerInvariant(rune));
                separator = false;
            }
            else
            {
                separator = true;
            }
        }
        return result.ToString();
    }
}
