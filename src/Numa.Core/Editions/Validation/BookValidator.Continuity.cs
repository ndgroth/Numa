namespace Numa.Core;

internal static partial class BookValidator
{
    private static void ValidateSceneContinuity(BookEdition book,IReadOnlyDictionary<string,FactDefinition> facts)
    {
        var fixtureFacts = facts.Values.Where(f => f.Fixture is not null).ToDictionary(f => f.Id);
        book.FixtureFacts = fixtureFacts;
        var fixtures = fixtureFacts.Values.Select(f => f.Fixture!).ToHashSet(StringComparer.Ordinal);
        foreach (var fact in fixtureFacts.Values)
        {
            Identifier(fact.Fixture,$"{fact.Id}.fixture");
            if (fact.Kind != "condition" || fact.ReaderVisible || fact.Relationship is not null || fact.KnownTo.Count != 0)
                throw new BookValidationException($"Fixture condition '{fact.Id}' must be a private physical fact.");
        }
        var possessions = book.Scenes.SelectMany(s => s.Possessions).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var ids = facts.Keys.ToHashSet(StringComparer.Ordinal);
        void CheckGuard(Scene scene, PossessionGuard? guard)
        {
            if (guard is null) return;
            if (!possessions.Contains(guard.ItemId) || guard.HolderId != scene.ViewpointId && !scene.People.Any(p => p.Id == guard.HolderId))
                throw new BookValidationException($"'{scene.Id}' uses an unknown object or an absent holder.");
        }
        void CheckLocal(Scene scene, StoryAction action)
        {
            CheckGuard(scene,action.Held);
            if (action.VisitsFixtures is null) throw new BookValidationException($"'{action.Id}' has invalid visited fixtures.");
            if (action.VisitsFixtures.Count>0) References(action.VisitsFixtures,fixtures,$"{action.Id}.visitsFixtures");
            if (fixtureFacts.Count==0) return;
            foreach (var id in action.Requires.Concat(action.Forbids))
                if (fixtureFacts.TryGetValue(id,out var f) && !scene.Fixtures.Contains(f.Fixture!))
                    throw new BookValidationException($"'{action.Id}' references fixture '{f.Fixture}' outside its declared scenes.");
            foreach (var id in action.Add.Concat(action.Remove))
                if (fixtureFacts.TryGetValue(id,out var f) && !scene.Fixtures.Contains(f.Fixture!) && !action.VisitsFixtures.Contains(f.Fixture!))
                    throw new BookValidationException($"'{action.Id}' changes fixture '{f.Fixture}' without reaching it.");
        }
        var custodyScenes = new HashSet<Scene>();
        var placements = book.Scenes.SelectMany(s => s.InitialPlacements.Select(p => (s.PlaceId,p.Id,p.Surface))).ToHashSet();
        // A complete section can cover several locations. A claim from one of its
        // playable encounters keeps that encounter's particular site and object.
        var localClaims = book.Scenes.Where(s => s.ViewpointId != "source-narrator")
            .SelectMany(s => s.InitialPlacements.Select(p => (s.Chapter,s.PlaceId,p.Id,p.Surface))
                .Concat(s.LocationClaims.OfType<LocationClaim>().Select(c => (s.Chapter,s.PlaceId,c.ItemId,c.Surface))))
            .ToHashSet();
        foreach (var scene in book.Scenes)
        {
            var claimEnd = 0;
            if (scene.LocationClaims.Count > 32 || scene.SituationClaims.Count > 32)
                throw new BookValidationException($"Too many passage claims in '{scene.Id}'.");
            foreach (var claim in scene.LocationClaims)
            {
                if (claim is null || !placements.Contains((claim.PlaceId,claim.ItemId,claim.Surface)) ||
                    claim.PlaceId != scene.PlaceId && (scene.ViewpointId != "source-narrator" ||
                        !localClaims.Contains((scene.Chapter,claim.PlaceId,claim.ItemId,claim.Surface))) ||
                    string.IsNullOrWhiteSpace(claim.ParagraphId))
                    throw new BookValidationException($"Invalid location claim in '{scene.Id}'.");
            }
            foreach (var claim in scene.SituationClaims)
                if (claim?.SituationId is not string id || !book.SituationsById.TryGetValue(id,out var definition) ||
                    claim.Expected < definition.Minimum || claim.Expected > definition.Maximum ||
                    claim.Follows < definition.Minimum || claim.Follows > definition.Maximum)
                    throw new BookValidationException($"Invalid situation claim in '{scene.Id}'.");
            // Existing saves number the location spans first. Sorting for validation
            // or applying edits must never change those persisted indexes.
            scene.Claims = [..scene.LocationClaims,..scene.SituationClaims];
            foreach (var claim in scene.Claims.OrderBy(c => c.Start))
            {
                if (string.IsNullOrWhiteSpace(claim.Quote) ||
                    string.IsNullOrWhiteSpace(claim.Alternative) || claim.Alternative.Length > 500 || claim.Alternative.Any(char.IsControl) ||
                    claim.Start < claimEnd || claim.Start > scene.Passage.Length - claim.Quote.Length ||
                    !scene.Passage.AsSpan(claim.Start,claim.Quote.Length).SequenceEqual(claim.Quote))
                    throw new BookValidationException($"Invalid or overlapping passage claim in '{scene.Id}'.");
                claimEnd = claim.Start + claim.Quote.Length;
                if (SpeechAttribution.QuotationRanges(scene.Passage).Any(q => q.Start.Value < claimEnd && q.End.Value > claim.Start) ||
                    scene.Speech.Any(s => s.Start < claimEnd && s.Start + s.Length > claim.Start) ||
                    scene.Interventions.Any(i => i.Offset > claim.Start && i.Offset < claimEnd))
                    throw new BookValidationException($"A claim in '{scene.Id}' crosses dialogue or a source marker.");
            }
            if (scene.Fixtures is null || scene.Fixtures.Count > 64 || scene.Arrivals is null || scene.Arrivals.Count > 64)
                throw new BookValidationException($"Invalid physical details in '{scene.Id}'.");
            if (scene.Fixtures.Count>0) References(scene.Fixtures,fixtures,$"{scene.Id}.fixtures");
            if (scene.ViewpointId == "source-narrator" && scene.Arrivals.Count != 0)
                throw new BookValidationException($"'{scene.Id}' must retain its complete source passage.");
            foreach (var arrival in scene.Arrivals)
            {
                if (arrival is null || arrival.Requires is null || arrival.Requires.Count == 0 && arrival.Held is null)
                    throw new BookValidationException($"'{scene.Id}' needs a condition for each alternative opening.");
                Required(arrival.Passage,$"{scene.Id}.arrivals.passage");
                CheckSpeech(scene,arrival.Passage,arrival.Speech);
                if (scene.Claims.Count > 0) arrival.Claims = BindClaims(scene,arrival);
                CheckGuard(scene,arrival.Held);
                References(arrival.Requires,ids,$"{scene.Id}.arrivals.requires");
                if (arrival.Requires.Where(fixtureFacts.ContainsKey).GroupBy(id=>fixtureFacts[id].Fixture).Any(g=>g.Count()>1))
                    throw new BookValidationException($"'{scene.Id}' needs compatible fixture states in each opening.");
                foreach (var id in arrival.Requires)
                {
                    var fact = facts[id];
                    if (fact.Fixture is { } fixture ? !scene.Fixtures.Contains(fixture) : !FactVisibility.ForViewpoint(fact,scene))
                        throw new BookValidationException($"'{scene.Id}' cannot disclose the condition '{id}' in its opening.");
                }
            }
            foreach (var action in scene.Actions) CheckLocal(scene,action);
            if (scene.Actions.Any(a=>a.Held is not null)) custodyScenes.Add(scene);
        }
        foreach (var rule in book.Rules)
        {
            if (rule.Action.Held is null && rule.Action.VisitsFixtures is {Count:0} &&
                !rule.Action.Add.Concat(rule.Action.Remove).Concat(rule.Action.Requires).Concat(rule.Action.Forbids).Any(fixtureFacts.ContainsKey)) continue;
            foreach (var scene in book.Scenes.Where(rule.AppliesTo))
            {
                CheckLocal(scene,rule.Action);
                if (rule.Action.Held is not null) custodyScenes.Add(scene);
            }
        }
        foreach (var scene in custodyScenes)
        {
            var choices=scene.Actions.Concat(book.Rules.Where(r=>r.AppliesTo(scene) && r.Visited.Count==0 && r.Unvisited.Count==0).Select(r=>r.Action));
            if (!choices.Any(a=>a.Held is null && a.Exchange is null && a.Handoff is null && a.Requires.Count==0 && a.Forbids.Count==0))
                throw new BookValidationException($"'{scene.Id}' needs a choice available if the object is elsewhere.");
        }
    }

    // Alternative openings may retain a location assertion at a different offset.
    // Bind that span once so both opening conditions apply before narration.
    private static PassageClaim?[] BindClaims(Scene scene, SceneArrival arrival)
    {
        var claims = new PassageClaim?[scene.Claims.Count];
        var quotes = SpeechAttribution.QuotationRanges(arrival.Passage).ToArray();
        for (var i = 0; i < claims.Length; i++)
        {
            var claim = scene.Claims[i];
            var start = arrival.Passage.IndexOf(claim.Quote,StringComparison.Ordinal);
            if (start < 0) continue;
            var end = start + claim.Quote.Length;
            if (start != arrival.Passage.LastIndexOf(claim.Quote,StringComparison.Ordinal) ||
                quotes.Any(q => q.Start.Value < end && q.End.Value > start) ||
                arrival.Speech.Any(s => s.Start < end && s.Start + s.Length > start) ||
                claims.Any(c => c != null && c.Start < end && c.Start + c.Quote.Length > start))
                throw new BookValidationException($"'{scene.Id}' needs an unambiguous location claim outside speech in its alternative opening.");
            claims[i] = claim with { Start = start };
        }
        return claims;
    }
}
