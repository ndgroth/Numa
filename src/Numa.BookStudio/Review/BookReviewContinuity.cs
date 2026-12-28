using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    private IEnumerable<ReviewEntry> Events()
    {
        if (draft!=null && reviewedAmbitions!=null)
            foreach (var entry in AmbitionEntries(reviewedAmbitions,draft.Cast,ambitionCoverage)) yield return entry;
        if (draft?.Initiatives is { Version:1 or 2 } study)
            foreach (var entry in IndependentGoals(study,draft.Cast)) yield return entry;
        if (draft!=null && reviewedGoals!=null)
        {
            foreach (var entry in RevisitedGoals(reviewedGoals,draft.Cast,goalCoverage)) yield return entry;
            foreach (var entry in IndependentGoals(reviewedGoals,draft.Cast)) yield return entry;
        }
        foreach (var rule in book?.EventRules ?? draft?.EventRules ?? [])
        {
            if (rule.Initiative?.Resumption!=null && draft!=null && reviewedGoals==null) continue;
            if (rule.Initiative?.Ambition!=null && draft!=null && reviewedAmbitions==null) continue;
            if (rule.Initiative?.Relay?.Circle!=null && draft!=null &&
                (reviewedAmbitions==null || !AmbitionReview.Segments(reviewedAmbitions).Any(s=>s.Circle!=null))) continue;
            var triggers = rule.AlsoTriggeredBy.Concat(rule.Trigger is { } trigger ? [trigger] : []);
            yield return new(rule.Id, rule.Initiative == null ? "Scheduled story event" : "Character initiative", rule.Id, rule.Intention)
            {
                Chapters = SceneChapters(triggers.Select(t => t.SceneId).Concat(rule.OnEntry).Append(rule.SiteSceneId)
                    .Concat(rule.Discoveries.Select(d => d.SceneId))),
                Fields = [F("Actor", rule.Initiative == null ? rule.ActorId : null), F("Site", rule.SiteSceneId), F("Topic", rule.Topic),
                    .. InitiativeFields(rule),
                    F("Plan",rule.PlanId), F("Required development",rule.AfterDevelopment),
                    F("Required relationship",rule.RelationshipRequires is { } social
                        ? $"{social.SubjectId} · {social.Aspect} {social.Minimum}–{social.Maximum}" : null),
                    F("Environment",rule.WhenEnvironment), F("Actor believes",rule.ActorBelieves?.Text),
                    F("Triggered by", Join(triggers.Select(Trigger))), F("On entry", Join(rule.OnEntry)),
                    F("Delay in story minutes", Number(rule.Delay)), F("At story minute", Number(rule.AtMinute)),
                    F("Repetitions", Number(rule.Repetitions)), F("Reset by", Join(rule.ResetBy.Select(Trigger))),
                    F("Requires", Join(rule.Requires)), F("Forbids", Join(rule.Forbids)), F("Must remain true", Join(rule.Maintain)),
                    F("Actor must know", Join(rule.ActorKnows)), F("Adds", Join(rule.Add)), F("Removes", Join(rule.Remove)),
                    F("Witnesses", Join(rule.Witnesses)), F("Location independent", Yes(rule.LocationIndependent)),
                    F("Permanent", Yes(rule.Permanent)), F("Opportunity to act", rule.Opportunity is { } chance ? Trigger(chance) : null),
                    .. rule.Discoveries.Select(d => F($"Discovery in {d.SceneId}", WithRequirement(d.Text, d.Requires)
                        + (d.Sense == null ? "" : $" (requires {d.Sense})") + (d.Interrupt ? " (interrupts a wait)" : "")))],
                Evidence = Reference(rule.Evidence)
            };
        }
        foreach (var variation in draft?.WorldVariations ?? [])
            yield return new(variation.Subject, "Proposed world variation", variation.Id)
            {
                Chapters = DraftScenes.Where(s => s.Order == variation.First.Order && s.Viewpoint == variation.First.Viewpoint ||
                    s.Order == variation.Return.Order && s.Viewpoint == variation.Return.Viewpoint).Select(s => s.Chapter).Distinct(),
                Fields = variation.States.Select(state => F(state.Change?.Label ?? state.Description, $"{state.AtFirst} → {state.AtReturn}")),
                Evidence = Cite([variation.FirstEvidence], "First encounter").Concat(Cite([variation.ReturnEvidence], "Later encounter"))
            };
        foreach (var fact in book?.Facts ?? draft?.Facts ?? [])
            yield return new(fact.Label, $"Fact · {fact.Kind}", fact.Id)
            {
                Fields = [F("Known to", Join(fact.KnownTo)), F("Reader-visible", Yes(fact.ReaderVisible)), F("Fixture", fact.Fixture),
                    F("Relationship", fact.Relationship is { } r ? $"{r.From} → {r.To} · {r.Aspect}" : null),
                    F("Recognized assertions", Join(fact.Assertions))]
            };
    }

    private static IEnumerable<ReviewEntry> IndependentGoals(InitiativeStudy study,IEnumerable<CastProfile> cast)
    {
        var coverage = IntelligenceReport.InitiativeCoverage(study);
        yield return new(coverage.Dimension,"Private review",Summary:coverage.Evidence)
        {
            Fields=[F("Completed checks",$"{coverage.Passed} of {coverage.Total}"),F("What to check",coverage.NextCheck)]
        };
        var people = cast.DistinctBy(c => c.Id).ToDictionary(c => c.Id,c => c.Name);
        string Name(string id) => people.GetValueOrDefault(id,"Unnamed character");
        foreach (var goal in study.Goals.OrderBy(g => g.Chapter).ThenBy(g => g.Order))
        {
            var actor = Name(goal.ActorId);
            var contact = Name(goal.SourceId);
            var sharing = study.Version >= 2 ? goal.Sharing : null;
            yield return new($"{actor} → {contact} · {goal.Topic}","Independent goals · Private review",
                Summary:$"Proposed question · {goal.Question}")
            {
                Chapters=[goal.Chapter],
                Fields=[
                    F("Viewpoint",Name(goal.Viewpoint)), F("Private objective",goal.Objective),
                    F("Proposed timing",$"{actor} may ask {contact} {StoryMinutes(goal.Delay)} after entry."),
                    F("If unanswered",$"Reconsider after {StoryMinutes(goal.RetryAfter)} if the question is still open."),
                    F("Alternative inspection",goal.Observation.Quote),
                    F("Other contact",goal.AlternateId is { } other ? Name(other) : null),
                    F("Proposed alternative question",goal.AlternateQuestion),
                    .. SharingFields(actor,sharing,Name)
                ],
                Evidence=GoalCitations(goal,sharing)
            };
        }
    }

    private static string StoryMinutes(int count) => count == 1 ? "1 story minute" : $"{count} story minutes";

    private static IEnumerable<ReviewField> SharingFields(string actor,SharingPlan? plan,Func<string,string> name)
    {
        if (plan == null) yield break;
        var recipient = name(plan.RecipientId);
        if (plan.RivalId is { } rival)
            yield return F("Competing loyalties",
                $"{actor} may share the report with {recipient} or {name(rival)}. Their relationships can affect who receives support.");
        else
            yield return F("Proposed report",$"{actor} may share the report with {recipient}.");
        yield return F("Sharing condition",
            $"After {StoryMinutes(plan.Delay)}, {actor} still needs a current account they can share. A plan alone gives nobody knowledge.");
        if (plan.NextId is { } next && plan.NextDelay is int delay)
            yield return F("Possible onward report",
                $"Only if {recipient} receives the report can they consider passing it to {name(next)} after {StoryMinutes(delay)}.");
    }

    private static IEnumerable<ReviewCitation> GoalCitations(IndependentGoal goal,SharingPlan? plan)
    {
        yield return new("Goal evidence",goal.Evidence.Quote,goal.Evidence.ParagraphId);
        yield return new("Inspection evidence",goal.Observation.Quote,goal.Observation.ParagraphId);
        if (plan == null) yield break;
        yield return new("Sharing evidence",plan.Evidence.Quote,plan.Evidence.ParagraphId);
        if (plan.RivalEvidence is { } rival)
            yield return new("Rival claim",rival.Quote,rival.ParagraphId);
        if (plan.NextEvidence is { } next)
            yield return new("Onward report evidence",next.Quote,next.ParagraphId);
    }

    private IEnumerable<ReviewField> InitiativeFields(StoryEventRule rule)
    {
        if (rule.Initiative is not { } initiative) yield break;
        var site = At(rule.SiteSceneId);
        string Name(string id) => (site?.ViewpointId == id ? site.ViewpointName :
            site?.People.Find(p => p.Id == id)?.Name) ?? draft?.Cast.Find(c => c.Id == id)?.Name ?? id;
        yield return F("Decision maker",Name(rule.ActorId));
        if (initiative.Resumption is {} resumed)
        {
            yield return F("Earlier conversation required",resumed.EarlierRuleId);
            yield return F("Time since that conversation",$"At most {StoryMinutes(resumed.MaxAgeMinutes)} when deciding.");
            if (initiative.Inquiry==null && initiative.Relay==null)
                yield return F("Possible response","Keep the information private.");
        }
        if (rule.AfterEvent is { } parent) yield return F("After event",parent);
        if (initiative.AfterResult is { } outcome) yield return F("Required outcome",outcome);
        if (initiative.Relay is { } relay)
        {
            yield return F("Intended recipient",Name(relay.ToId));
            yield return F("Expected account",relay.Expected);
            yield return F("Possible misunderstanding",relay.MisunderstoodAs);
            if (relay.Support) yield return F("Offer of support",$"{Name(rule.ActorId)} may back {Name(relay.ToId)}.");
            if (initiative.AfterResult == "received")
                yield return F("Receipt required",$"{Name(rule.ActorId)} must have received the earlier report.");
        }
        if (initiative.Alignment is { } alignment)
        {
            yield return F("Potential beneficiary",Name(alignment.BackId));
            yield return F("Competing beneficiary",Name(alignment.RivalId));
        }
        yield return F("Goal value", Number(initiative.Value));
        yield return F("Action cost", Number(initiative.Cost));
        yield return F("Disclosure cost", Number(initiative.DisclosureCost));
        yield return F("Minutes allowed for postponement", Number(initiative.GraceMinutes));
        if (initiative.Request is { } request)
        {
            yield return F("Requester", site?.ViewpointName ?? site?.ViewpointId);
            yield return F("Words the listener must hear", request.Evidence);
            yield return F("Decline after a known broken or overdue promise", Yes(request.DeclineAfterBreach));
        }
        if (initiative.MessageId != null)
        {
            yield return F("Incoming message", initiative.MessageId);
            yield return F("Reply action", site?.Actions.Find(a => a.Id == initiative.ResponseId)?.Label ?? initiative.ResponseId);
        }
        if (initiative.Inquiry is { } inquiry)
        {
            yield return F("Question", inquiry.Question);
            yield return F("Source",inquiry.SourceId is { } source ? Name(source) : null);
            yield return F("Observation", inquiry.Observation);
            yield return F("Required sense", inquiry.Sense);
        }
    }

    private static string Trigger(StoryTrigger trigger) => $"{trigger.SceneId} → {trigger.ActionId}";
    private static string WithRequirement(string text, IReadOnlyCollection<string>? requires) =>
        requires is { Count: > 0 } ? $"{text}\nRequires {Join(requires)}" : text;

    private IEnumerable<ReviewEntry> Items()
    {
        foreach (var item in book?.PhysicalItems ?? draft?.PhysicalItems ?? [])
            yield return new(item.Name, "Engine item definition")
            {
                Fields = [F("Portable", Yes(item.Portable)), F("Size", Number(item.Size)), F("Value", Number(item.Value)),
                    F("Stock", Number(item.Stock)), F("Fresh for (minutes)", Number(item.FreshFor)), F("Use verb", item.UseVerb),
                    F("Use outcome", item.UsePassage), F("Stale outcome", item.StalePassage), F("Consumed on use", Yes(item.ConsumedOnUse))]
            };
        foreach (var scene in Scenes.OrderBy(s => s.Chapter))
        {
            foreach (var possession in scene.Possessions)
                yield return new(possession.Name, "Starting custody", possession.Id, $"Held by {possession.HolderId} in {scene.Title}")
                {
                    Chapters = [scene.Chapter], Fields = [F("First holder", possession.FirstHolderId), F("Scene", scene.Id)]
                };
            foreach (var item in scene.InitialPlacements)
                yield return new(item.Name, "Initial placement", item.Id, $"{scene.Title} · {item.Surface}")
                { Chapters = [scene.Chapter], Fields = [F("Scene", scene.Id)] };
            foreach (var use in scene.ItemUses ?? [])
                yield return new(use.Label, "Item action", use.ItemId, scene.Title)
                { Chapters = [scene.Chapter], Fields = [F("Outcome", use.Passage), F("Consumed on use", Yes(use.ConsumedOnUse))] };
            foreach (var handoff in scene.SourceHandoffs)
                yield return new(handoff.Transfer.ItemId, "Source handoff", handoff.Transfer.ItemId,
                    $"{handoff.Transfer.FromId} → {handoff.Transfer.ToId}")
                { Chapters = [scene.Chapter], Fields = [F("Scene", scene.Id), F("Source wording", handoff.Quote)] };
        }
        foreach (var scene in DraftScenes)
        {
            foreach (var detail in scene.Details.Where(detail => detail.Kind is "prop" or "object"))
                yield return new(detail.Name, $"Scene item · {detail.Basis}", detail.PlacedItemId, detail.Description)
                {
                    Chapters = [scene.Chapter], Fields = [F("Scene", scene.Title), F("Initial surface", detail.InitialSurface),
                        F("Wording if absent", detail.WhenAbsent?.Text)], Evidence = Cite(detail.Evidence)
                };
            foreach (var claim in scene.LocationClaims)
                yield return new(claim.ItemId, "Source placement", claim.ItemId, $"{scene.Title} · {claim.Surface}")
                { Chapters = [scene.Chapter], Fields = [F("Wording if moved", claim.Alternative)], Evidence = Cite([claim.Evidence]) };
            foreach (var possession in scene.Possessions)
                yield return new(possession.Name, $"Source custody · {possession.Basis}", possession.Id, possession.HolderId)
                { Chapters = [scene.Chapter], Fields = [F("Scene", scene.Title)], Evidence = Cite([possession.Evidence]) };
            foreach (var use in scene.ItemUses ?? [])
                yield return new(use.Use.Label, $"Source item action · {use.Basis}", use.Use.ItemId, scene.Title)
                { Chapters = [scene.Chapter], Fields = [F("Outcome", use.Use.Passage), F("Consumed on use", Yes(use.Use.ConsumedOnUse))], Evidence = Cite([use.Evidence]) };
        }
        foreach (var handoff in draft?.SourceHandoffs ?? [])
            yield return new(handoff.Name, "Cited handoff", handoff.Transfer.ItemId, $"{handoff.Transfer.FromId} → {handoff.Transfer.ToId}")
            { Evidence = Cite([handoff.Evidence]) };
    }

    private IEnumerable<ReviewEntry> Arcs()
    {
        foreach (var thread in draft?.Threads ?? [])
            yield return new(thread.Title, $"Manuscript thread · {thread.Kind}", thread.Id)
            {
                Chapters = thread.Beats.Select(beat => beat.Chapter).Distinct(),
                Fields = [.. thread.Beats.Select(beat => F($"Section {beat.Chapter}", beat.Description)),
                    F("Opening action", thread.Connection?.Opening.Label), F("Follow-up action", thread.Connection?.Followup.Label),
                    F("Alternative opening", thread.Connection?.Alternative?.Opening.Label),
                    F("Alternative follow-up", thread.Connection?.Alternative?.Followup.Label)],
                Evidence = thread.Beats.SelectMany(beat => Cite([beat.Evidence], $"Section {beat.Chapter}"))
            };
        foreach (var arc in book?.Arcs ?? [])
            yield return new(arc.Title, $"Playable story arc{(arc.Kind is { } kind ? $" · {kind}" : "")}", arc.Id)
            {
                Chapters = SceneChapters(arc.Beats.SelectMany(b => b.Scenes)),
                Fields = [F("Reader-visible", Yes(arc.ReaderVisible)),
                    .. arc.Beats.Select(beat => F(beat.Title, Join(new[] { beat.Id,
                        beat.Scenes.Count > 0 ? $"Scenes {Join(beat.Scenes)}" : null,
                        beat.Requires.Count > 0 ? $"Requires {Join(beat.Requires)}" : null,
                        beat.Forbids.Count > 0 ? $"Forbids {Join(beat.Forbids)}" : null, beat.Evidence }.OfType<string>())))],
                Evidence = arc.Beats.SelectMany(beat => Reference(beat.Evidence))
            };
    }

    private IEnumerable<ReviewEntry> Progression()
    {
        foreach (var entry in authored?.Chapters ?? [])
            yield return new(entry.Title ?? $"Chapter {entry.Chapter}", $"Manuscript notes · {authored?.NotesEdition ?? "edition unknown"}",
                Summary: entry.Baseline)
            {
                Chapters = [entry.Chapter], Fields = [F("Story time", entry.Time), F("Viewpoint knowledge", entry.MaxCanKnow),
                    F("Possible variation", entry.AuthorableVariation), F("Related chapters", Join(entry.RelatedChapters)),
                    F("Cast references", Join(entry.Cast)), F("Recorded adaptation status", entry.Status)],
                Evidence = Reference(entry.Source)
            };
        foreach (var scenario in book?.Scenarios ?? [])
            yield return new(scenario.Title, "Scenario", scenario.Id, At(scenario.Scene)?.Title)
            {
                Chapters = SceneChapters([scenario.Scene]),
                Fields = [F("Entry scene", scenario.Scene), F("Start minute", Number(scenario.StartMinute)),
                    F("Initial facts", Join(scenario.InitialFacts)), .. scenario.SituationChanges.Select(change => F(change.SituationId, Change(change)))]
            };
        var rulesByScene = (book?.Rules ?? []).SelectMany(rule => rule.Scenes.Select(scene => (scene, rule))).ToLookup(pair => pair.scene, pair => pair.rule);
        foreach (var rule in (book?.Rules ?? []).Where(r => r.Scenes.Count == 0))
            yield return new(rule.Action.Label, "Shared action rule", rule.Action.Id)
            {
                Fields = [.. RuleFields(rule), .. ActionFields(rule.Action)]
            };
        foreach (var scene in Scenes.OrderBy(s => s.Chapter))
            yield return new(scene.Title, scene.Ending ? "Ending" : "Playable scene", scene.Id, $"{scene.ViewpointName ?? scene.ViewpointId} · {scene.Location}")
            {
                Chapters = [scene.Chapter],
                Fields = [F("Opening passage", scene.Passage), .. scene.Actions.SelectMany(ActionFields),
                    .. rulesByScene[scene.Id].SelectMany(rule => RuleFields(rule).Concat(ActionFields(rule.Action))),
                    .. scene.Interventions.Select(stop => F("Source stop", $"{stop.ParagraphId} · {stop.AfterQuote ?? stop.ActionId}"))]
            };
        foreach (var scene in DraftScenes.OrderBy(s => s.Order))
            yield return new(scene.Title, "Adapted scene", scene.Viewpoint, scene.Location)
            {
                Chapters = [scene.Chapter],
                Fields = [F("Draft order", Number(scene.Order)), F("Opening passage", scene.Passage),
                    .. scene.Choices.Select(choice => F(choice.Label, WithRequirement(choice.Outcome, choice.Requires))),
                    F("Exploration", scene.Exploration is { } branch ? $"{branch.Opening.Label} → {branch.Followup.Label}" : null)],
                Evidence = Cite(scene.Evidence)
            };
    }

    private static IEnumerable<ReviewField> RuleFields(ActionRule rule) =>
        [F("Rule locations", Join(rule.Locations)), F("Requires past visits", Join(rule.Visited)), F("Requires unvisited", Join(rule.Unvisited))];

    private static IEnumerable<ReviewField> ActionFields(StoryAction action) =>
        [F("Choice", action.Label), F("Outcome", action.Passage), F("Next scene", action.To), F("Story minutes", action.Minutes == 0 ? null : Number(action.Minutes)),
            F("Requires", Join(action.Requires)), F("Forbids", Join(action.Forbids)),
            F("Adds facts", Join(action.Add)), F("Removes facts", Join(action.Remove)),
            F("Arc requirements", Join(action.ArcRequires.Select(arc => $"{arc.ArcId} · {arc.Stage}"))),
            F("Arc changes", Join(action.ArcChanges.Select(arc => $"{arc.ArcId} · {arc.Stage} · {arc.Status}"))),
            F("Handoff", action.Handoff is { } handoff ? $"{handoff.ItemId} · {handoff.FromId} → {handoff.ToId}" : null),
            F("Exchange", action.Exchange is { } exchange ? $"{exchange.PersonId} · give {exchange.GiveId} · receive {exchange.ReceiveId}" : null),
            F("Later response", action.EmotionalEffect?.LaterBehavior)];
}
