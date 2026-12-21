namespace Numa.Core;

internal static partial class BookValidator
{
    private static void ValidateWorld(BookEdition book,IReadOnlyDictionary<string,Scene> scenes,
        IReadOnlyDictionary<string,FactDefinition> facts)
    {
        var worldScenes = book.Scenes.Where(s=>s.World!=null).ToArray();
        if (worldScenes.Length==0) return;
        foreach (var scene in worldScenes)
            if (book.FormatVersion < 8 || scene.World is not { IsValid:true } ||
                scene.ViewpointId=="source-narrator" || scene.Id=="choose-viewpoint" || scene.Interventions.Count!=0)
                throw new BookValidationException($"'{scene.Id}' needs valid world rules on a character scene in format 8.");

        var conditions = worldScenes.SelectMany(s=>s.World!.Exposures).Select(e=>(e.ItemId,e.Condition))
            .Concat(worldScenes.SelectMany(s=>s.World!.Laws ?? []).Select(l=>l.Operation).OfType<LawOperation>()
                .SelectMany(op=>op.Targets.SelectMany(id=>new[]{op.Condition,op.Trial?.PartialCondition}.OfType<string>()
                    .Select(value=>(ItemId:id,Condition:value)))))
            .ToLookup(e=>e.ItemId,e=>e.Condition,StringComparer.Ordinal);
        var profiles = new Dictionary<(string,string),DevelopmentTrack>();
        var bodies = new Dictionary<(string,string),PhysicalProfile>();
        foreach (var scene in worldScenes)
        {
            var world = scene.World!;
            var placed = scene.InitialPlacements.Select(p=>p.Id).ToHashSet(StringComparer.Ordinal);
            var known = scene.Possessions.Select(p=>p.Id).Concat(placed).ToHashSet(StringComparer.Ordinal);
            var actions = scene.Actions.ToDictionary(a=>a.Id,StringComparer.Ordinal);
            if (world.Opportunities != null || world.Contexts != null)
                ContextualReasoning.Validate(book, scene, actions);
            if (world.Body is { } body)
            {
                var key=(scene.ViewpointId,body.Key);
                if (book.FormatVersion<12 || body.Demands.Any(d=>!actions.ContainsKey(d.ActionId)) ||
                    bodies.TryGetValue(key,out var priorBody) && body with { Demands=priorBody.Demands } != priorBody)
                    throw new BookValidationException($"'{scene.Id}' needs a consistent physical profile and local actions.");
                foreach(var practice in body.Demands.Select(d=>d.Practice).OfType<PractisedEffort>())
                    if(!scene.Passage.Contains(practice.Evidence,StringComparison.Ordinal) ||
                        world.Development?.Any(t=>t.Actor(scene)==scene.ViewpointId && t.Key==practice.Track &&
                            t.Kind=="ability" && !t.Dependent)!=true)
                        throw new BookValidationException($"'{scene.Id}' needs local evidence and a practised ability for a change of effort.");
                bodies[key]=body;
            }
            if (world.Social is { } social)
            {
                if (book.FormatVersion < 11)
                    throw new BookValidationException($"'{scene.Id}' needs format 11 for social rules.");
                if(book.FormatVersion<12 && social.Conversations.Any(c=>c?.WhenNegotiating!=null))
                    throw new BookValidationException($"'{scene.Id}' needs format 12 for negotiations.");
                if (book.FormatVersion < 15 && social.Conversations.Any(c=>c?.HasDialoguePolicy == true))
                    throw new BookValidationException($"'{scene.Id}' needs format 15 for dialogue policies.");
                var local = actions.Values.Where(a=>a.To==null || a.To==scene.Id).Select(a=>a.Id).ToHashSet(StringComparer.Ordinal);
                var cast = scene.People.Select(p=>p.Id).ToHashSet(StringComparer.Ordinal);
                if (SocialDynamics.Problem(social,scene.ViewpointId,cast,local,world.Development ?? []) is { } problem)
                    throw new BookValidationException($"'{scene.Id}' {problem}");
            }
            if (world.Reality is { } reality)
            {
                if (book.FormatVersion<12)
                    throw new BookValidationException($"'{scene.Id}' needs format 12 for character experience.");
                var local = actions.Values.Where(a=>a.To==null || a.To==scene.Id).Select(a=>a.Id).ToHashSet(StringComparer.Ordinal);
                var cast = scene.People.Select(p=>p.Id).ToHashSet(StringComparer.Ordinal);
                scene.CalculationLabels = reality.Calculations==null ? null : [];
                if (CharacterReality.Problem(reality,scene.ViewpointId,cast,local,world.Social?.Conversations ?? [],
                    scene.CalculationLabels) is { } issue)
                    throw new BookValidationException($"'{scene.Id}' {issue}");
                if (book.FormatVersion < 20 && CharacterReality.Requires20(reality))
                    throw new BookValidationException($"'{scene.Id}' needs format 20 for chained or alternative deductions.");
                if (book.FormatVersion < 21 && CharacterReality.Requires21(reality))
                    throw new BookValidationException($"'{scene.Id}' needs format 21 for applied reasoning.");
                if (book.FormatVersion < 22 && CharacterReality.Requires22(reality))
                    throw new BookValidationException($"'{scene.Id}' needs format 22 for evidence links and persuasion.");
                if (book.FormatVersion < 23 && CharacterReality.Requires23(reality))
                    throw new BookValidationException($"'{scene.Id}' needs format 23 for uncertain measurements or investigations.");
            }
            foreach (var law in world.Laws ?? [])
            {
                bool Skill(string key) => world.Development?.Any(t=>t.Actor(scene)==scene.ViewpointId && t.Key==key)==true;
                if (book.FormatVersion<11 || scene.Ending ||
                    actions.Keys.Concat(book.Rules.Select(r=>r.Action.Id)).Any(id=>id.StartsWith("law.",StringComparison.Ordinal)) ||
                    law.Governs.Any(id=>!actions.TryGetValue(id,out var a) || a.To is { } to && scenes[to].ViewpointId!=scene.ViewpointId) ||
                    law.RequiresTool is { } tool && !known.Contains(tool) ||
                    law.RequiresFunction is { } function && (book.FormatVersion < 15 ||
                        !book.PhysicalItems.Any(item => item.Functions?.Any(f => f.Key == function) == true)) ||
                    law.RequiresSkill is { } skill && !Skill(skill) ||
                    law.RequiresFact is { } fact && (!facts.TryGetValue(fact,out var f) || !FactVisibility.ForViewpoint(f,scene)) ||
                    law.Operation?.Trial?.HelpfulSkill is { } helpful && !Skill(helpful) ||
                    law.Operation is { } op && op.Targets.Any(id=>!known.Contains(id) ||
                        op.From is { } prior && !conditions[id].Contains(prior)))
                    throw new BookValidationException($"'{scene.Id}' has an invalid law or an ungrounded target.");
            }
            var tracks = new HashSet<(string,string)>();
            foreach (var track in world.Development ?? [])
            {
                var actor = track.Actor(scene);
                var key = (actor,track.Key);
                if(track.Adaptation is { } schedule && (book.FormatVersion<12 ||
                    !scene.Passage.Contains(schedule.Evidence,StringComparison.Ordinal)))
                    throw new BookValidationException($"'{scene.Id}' needs an exact local citation for the adaptation rate.");
                if (book.FormatVersion < 10 || !tracks.Add(key) ||
                    actor != scene.ViewpointId && (!scene.People.Any(p=>p.Id==actor) ||
                        track.Before.Count + track.After.Count != 0) ||
                    track.Before.Concat(track.After).Concat(track.Experiences.Select(e=>e.ActionId))
                        .Any(id => !actions.TryGetValue(id,out var action) ||
                            action.To is { } to && scenes[to].ViewpointId != scene.ViewpointId) ||
                    track.EquipmentId is { } equipment && (!known.Contains(equipment) ||
                        track.BlockedCondition is { } blocked && !conditions[equipment].Contains(blocked)) ||
                    profiles.TryGetValue(key,out var existing) && !track.SameScale(existing))
                    throw new BookValidationException($"'{scene.Id}' needs consistent development for a local actor, object and actions in format 10.");
                profiles[key] = track;
            }
            if (world.WitnessSenses.Keys.Any(id=>id==scene.ViewpointId || !scene.People.Any(p=>p.Id==id)) ||
                world.OutOfReach.Any(id=>!known.Contains(id)) ||
                world.Exposures.Any(e=>!placed.Contains(e.ItemId)))
                throw new BookValidationException($"'{scene.Id}' references a missing witness, object or exposed placement.");
            foreach (var route in world.Routes)
            {
                if (!actions.TryGetValue(route.ActionId,out var action) || action.To is not { } target ||
                    !scenes.TryGetValue(target,out var destination) || destination.ViewpointId != scene.ViewpointId ||
                    string.Equals(destination.PlaceId ?? destination.Location,scene.PlaceId ?? scene.Location,StringComparison.OrdinalIgnoreCase) ||
                    route.Minutes < action.Minutes ||
                    route.RequiresFact is { } fact && (!facts.TryGetValue(fact,out var barrier) ||
                        barrier.Fixture is { } fixture && !scene.Fixtures.Contains(fixture) || action.Forbids.Contains(fact)))
                    throw new BookValidationException($"'{scene.Id}.{route.ActionId}' needs a reachable destination, positive travel time and local barrier.");
            }
            foreach (var gate in world.Requirements)
                if (!actions.TryGetValue(gate.ActionId,out var action) ||
                    action.To is { } to && scenes[to].ViewpointId != scene.ViewpointId ||
                    gate.ItemId is { } id && (!known.Contains(id) ||
                        gate.BlockedCondition is { } blocked && !conditions[id].Contains(blocked,StringComparer.OrdinalIgnoreCase)) ||
                    gate.RestoreItemId is { } restore && (!known.Contains(restore) || !conditions.Contains(restore)))
                    throw new BookValidationException($"'{scene.Id}.{gate.ActionId}' needs a local action, known object and supported condition.");
        }
        NarrativeDepth.Validate(book,scenes);
    }
}
