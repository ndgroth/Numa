using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    private IEnumerable<ReviewEntry> Events()
    {
        foreach (var rule in book?.EventRules ?? draft?.EventRules ?? [])
        {
            var triggers = rule.AlsoTriggeredBy.Concat(rule.Trigger is { } trigger ? [trigger] : []);
            yield return new(rule.Id, rule.Initiative == null ? "Scheduled story event" : "Character initiative", rule.Id, rule.Intention)
            {
                Chapters = SceneChapters(triggers.Select(t => t.SceneId).Concat(rule.OnEntry).Append(rule.SiteSceneId)
                    .Concat(rule.Discoveries.Select(d => d.SceneId))),
                Fields = [F("Actor", rule.ActorId), F("Site", rule.SiteSceneId), F("Topic", rule.Topic),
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

    private IEnumerable<ReviewField> InitiativeFields(StoryEventRule rule)
    {
        if (rule.Initiative is not { } initiative) yield break;
        var site = At(rule.SiteSceneId);
        var actor = site?.ViewpointId == rule.ActorId ? site.ViewpointName :
            site?.People.Find(p => p.Id == rule.ActorId)?.Name;
        yield return F("Decision maker", actor ?? draft?.Cast.Find(c => c.Id == rule.ActorId)?.Name ?? rule.ActorId);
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
            yield return F("Source", inquiry.SourceId);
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
