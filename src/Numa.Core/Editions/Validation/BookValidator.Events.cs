namespace Numa.Core;

internal static partial class BookValidator
{
    private static void ValidateItems(BookEdition book)
    {
        var index = new Dictionary<string,PhysicalItemDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in book.PhysicalItems)
        {
            if (item is null || !IncidentalActions.ValidSurface(item.Name) || !index.TryAdd(item.Name,item) ||
                item.Size is < 1 or > 100 || item.Value < 0 || item.FreshFor is < 1 or > 525600 || item.Stock is < 1 or > 40 ||
                item.UseVerb is { } verb && (!IncidentalActions.ValidSurface(verb) || verb.Contains(' ') ||
                    string.IsNullOrWhiteSpace(item.UsePassage)) ||
                item.UseVerb is null && (item.UsePassage is not null || item.StalePassage is not null) ||
                item.UsePassage?.Length > 600 || item.StalePassage?.Length > 600)
                throw new BookValidationException("Invalid or repeated physical item definition.");
        }
        book.ItemTypes = index;
        foreach (var scene in book.Scenes)
            if (scene.StorageLimits.Count > 64 || scene.StorageLimits.Any(l => l.Value is < 1 or > 100 ||
                !scene.Containers.Concat(scene.Surfaces).Contains(l.Key,StringComparer.OrdinalIgnoreCase)))
                throw new BookValidationException($"Invalid storage limits in '{scene.Id}'.");
    }

    private static void ValidateEvents(BookEdition book, IReadOnlyDictionary<string, Scene> scenes,
        IReadOnlyDictionary<string, FactDefinition> facts)
    {
        PlanForecast.ValidateChoices(book);
        if (book.EventRules.Count > BookEdition.EventRuleLimit)
            throw new BookValidationException($"An edition supports at most {BookEdition.EventRuleLimit} event rules.");
        book.EventsById = Index(book.EventRules,r => r.Id,"eventRules");
        book.EventChildren=book.EventRules.Where(r=>r.AfterEvent!=null).ToLookup(r=>r.AfterEvent!,StringComparer.Ordinal);
        foreach (var child in book.EventRules.Where(r=>r.AfterEvent!=null))
        {
            if (book.FormatVersion<12 || child.Trigger!=null || child.OnEntry.Count!=0 || child.AlsoTriggeredBy.Count!=0 ||
                child.PlanId!=null && child.Initiative==null || child.AtMinute!=null || child.Repetitions!=1)
                throw new BookValidationException($"'{child.Id}' needs one causal trigger and a relative delay in format 12.");
            var link=child;
            var seen=new HashSet<string>{link.Id};
            while (link.AfterEvent is { } parent)
                if (seen.Count>16 || !seen.Add(parent) || !book.EventsById.TryGetValue(parent,out link!))
                    throw new BookValidationException($"'{child.Id}' has an unknown, cyclic or excessively long cause chain.");
        }
        var factIds = facts.Keys.ToHashSet(StringComparer.Ordinal);
        bool At(Scene scene, string actor) => actor == scene.ViewpointId || scene.People.Any(p => p.Id == actor);
        foreach (var actor in book.Scenes.SelectMany(s => s.People).Where(p => p.Agency?.RefuseWhen.Count > 0))
        {
            var reasons = actor.Agency!.RefuseWhen;
            References(reasons,factIds,actor.Id);
            if (reasons.Any(id => !facts[id].KnownTo.Contains(actor.Id) && facts[id].Relationship?.From != actor.Id))
                throw new BookValidationException($"'{actor.Id}' can refuse based on knowledge available to them.");
        }
        bool Trigger(StoryTrigger? trigger) => trigger is not null && scenes.TryGetValue(trigger.SceneId,out var scene) &&
            (scene.Actions.Any(a => a.Id == trigger.ActionId) ||
             book.Rules.Any(r => r.Action.Id == trigger.ActionId && r.AppliesTo(scene)));
        foreach (var rule in book.EventRules)
        {
            if (rule.Trigger is not null && !Trigger(rule.Trigger) ||
                rule.Trigger is null && rule.AfterEvent==null && rule.Crossing==null && rule.OnEntry.Count == 0 && rule.AlsoTriggeredBy.Count == 0 ||
                !scenes.TryGetValue(rule.SiteSceneId,out var site) || !At(site,rule.ActorId) ||
                rule.ActorId == "source-narrator" || rule.Delay is < 0 or > 525600 || rule.Repetitions is < 1 or > 32 ||
                rule.AtMinute is < 0 || rule.AtMinute is not null && rule.Delay != 0 ||
                string.IsNullOrWhiteSpace(rule.Intention) || rule.Intention.Length > 500 ||
                rule.Topic is { Length: > 80 } || rule.AlsoTriggeredBy.Count > 16 || rule.AlsoTriggeredBy.Any(t => !Trigger(t)) ||
                rule.ResetBy.Count > 16 || rule.ResetBy.Any(t => t == rule.Trigger || rule.AlsoTriggeredBy.Contains(t) || !Trigger(t)) ||
                rule.Opportunity is { } opportunity && !Trigger(opportunity))
                throw new BookValidationException($"Invalid event trigger, actor or timing in '{rule.Id}'.");
            References(rule.OnEntry,scenes.Keys.ToHashSet(StringComparer.Ordinal),rule.Id);
            EventConsequences.Validate(book,rule,site);
            rule.Routine?.Validate(book,rule,site);
            rule.Initiative?.Validate(book, rule, site, scenes);
            PlanForecast.Validate(book, rule);
            rule.Expectation?.Validate(book, site, rule, facts);
            if (rule.Hint is { } hint && (book.FormatVersion<12 || site.Interventions.Count!=0 ||
                hint.WithinMinutes is <1 or >1440 || string.IsNullOrWhiteSpace(hint.Sense) || hint.Sense.Length>40 ||
                string.IsNullOrWhiteSpace(hint.Text) || hint.Text.Length>260 || hint.Text.Any(char.IsControl) ||
                hint.Evidence is not {Length:>=3 and <=240} || !site.Passage.Contains(hint.Evidence,StringComparison.Ordinal) ||
                hint.Text==rule.Intention || rule.Discoveries.Any(d=>d.Text==hint.Text)))
                throw new BookValidationException($"'{rule.Id}' needs a local sensory cue distinct from its outcome.");
            if (rule.OnEntry.Count > 32) throw new BookValidationException($"Event '{rule.Id}' has too many entry scenes.");
            foreach (var ids in new[] { rule.Requires, rule.Forbids, rule.Maintain, rule.ActorKnows, rule.Add, rule.Remove })
                References(ids,factIds,rule.Id);
            Disjoint(rule.Requires,rule.Forbids,rule.Id);
            Disjoint(rule.Add,rule.Remove,rule.Id);
            if (rule.RelationshipRequires is { } relationship && (book.FormatVersion<11 ||
                rule.PlanId==null && rule.Initiative?.Request==null ||
                !At(site,relationship.SubjectId) || !SocialDynamics.ValidRequirement(rule.ActorId,relationship)))
                throw new BookValidationException($"'{rule.Id}' needs a local relationship belonging to its planning actor in format 11.");
            if (rule.PlanId != null && (book.FormatVersion < 10 || string.IsNullOrWhiteSpace(rule.PlanId) ||
                    rule.PlanId.Length > 200 || rule.PlanId.Any(char.IsControl) || rule.Repetitions != 1) ||
                rule.PlanId == null && (rule.ActorBelieves != null || rule.AfterDevelopment != null || rule.WhenEnvironment != null) ||
                rule.ActorBelieves is { } belief && (belief.CharacterId != rule.ActorId ||
                    string.IsNullOrWhiteSpace(belief.Topic) || belief.Topic.Length > 80 ||
                    string.IsNullOrWhiteSpace(belief.Text) || belief.Text.Length > 600) ||
                rule.WhenEnvironment != null && !EnvironmentCondition.KnownKind(rule.WhenEnvironment) ||
                rule.AfterDevelopment is { } key && site.World?.Development?.Any(t=>
                    t.Actor(site) == rule.ActorId && t.Key == key) != true)
                throw new BookValidationException($"Event '{rule.Id}' needs a format 10 plan with the actor's own knowledge and development.");
            if (rule.Witnesses.Count > 16 || rule.Witnesses.Any(id => !At(site,id)) ||
                rule.ActorKnows.Any(id => !facts[id].KnownTo.Contains(rule.ActorId) && facts[id].Relationship?.From != rule.ActorId))
                throw new BookValidationException($"Event '{rule.Id}' needs local witnesses and knowledge available to its actor.");
            foreach (var id in rule.Add.Concat(rule.Remove))
                if (facts[id].Fixture is { } fixture && !site.Fixtures.Contains(fixture))
                    throw new BookValidationException($"Event '{rule.Id}' cannot change a fixture outside its site.");
            if (rule.Add.Any(id => book.ExclusiveFacts.GetValueOrDefault(id,[]).Any(rule.Add.Contains)))
                throw new BookValidationException($"Event '{rule.Id}' sets incompatible states.");
            if (rule.Discoveries.Count > 32 || rule.Discoveries.Select(d => d.SceneId).Distinct().Count() != rule.Discoveries.Count)
                throw new BookValidationException($"Event '{rule.Id}' has too many or duplicate discovery sites.");
            foreach (var discovery in rule.Discoveries)
            {
                if ((discovery.Interrupt || discovery.Sense != null) && book.FormatVersion < 25 ||
                    discovery.Sense != null && discovery.Sense is not ("sight" or "hearing") ||
                    !scenes.TryGetValue(discovery.SceneId,out var observer) || string.IsNullOrWhiteSpace(discovery.Text) ||
                    discovery.Text.Length > 600 || observer.Id != site.Id &&
                    (site.PlaceId is null || observer.PlaceId != site.PlaceId) && !site.Fixtures.Intersect(observer.Fixtures).Any() &&
                    !((rule.Initiative?.Ambition?.Followup?.SceneId==observer.Id || rule.Initiative?.Reaction!=null) &&
                      AmbitionIndex.SamePlace(site,observer)))
                    throw new BookValidationException($"Event '{rule.Id}' needs a discovery at its site.");
                References(discovery.Requires ?? [],factIds,rule.Id);
            }
        }
        EventConsequences.Index(book);
        book.Plans = book.EventRules.Where(r => r.PlanId != null).ToLookup(r=>r.PlanId!,StringComparer.Ordinal);
        foreach (var plan in book.Plans)
        {
            var first = plan.First();
            if (plan.Any(rule => rule.Forecast != null) &&
                PlanForecast.Problem(plan.Select(rule => rule.Forecast), first.ActorId,
                    actor => At(scenes[first.SiteSceneId], actor)) is { } problem)
                throw new BookValidationException($"Plan '{plan.Key}' · {problem}");
            var alternatives=book.FormatVersion>=BookEdition.AdaptationFormat && first.Initiative?.Relationship!=null ? 10 : 8;
            if (plan.Count()<2 || plan.Count()>alternatives || plan.Any(r => r.ActorId != first.ActorId ||
                r.SiteSceneId != first.SiteSceneId || r.Delay != first.Delay || r.AtMinute != first.AtMinute ||
                r.Initiative?.GraceMinutes != first.Initiative?.GraceMinutes ||
                r.AfterEvent != first.AfterEvent || r.Initiative?.AfterResult != first.Initiative?.AfterResult ||
                r.Initiative?.Resumption != first.Initiative?.Resumption ||
                r.Initiative?.MessageId != first.Initiative?.MessageId ||
                r.Initiative?.Request != first.Initiative?.Request ||
                r.Trigger != first.Trigger || r.Permanent != first.Permanent || r.Contest!=first.Contest ||
                !r.OnEntry.SequenceEqual(first.OnEntry) ||
                !r.AlsoTriggeredBy.SequenceEqual(first.AlsoTriggeredBy) || !r.ResetBy.SequenceEqual(first.ResetBy)))
                throw new BookValidationException($"Plan '{plan.Key}' requires 2 to {alternatives} alternatives with the same actor, site, trigger and timing.");
        }
        PredictionLearning.Validate(book, scenes);
        CharacterSchedules.Validate(book, scenes);
        StrategyStep.Validate(book, scenes);
        Initiative.ValidateContinuations(book);
        IndependentReaction.ValidatePlans(book);
        GoalResumption.Validate(book,scenes);
        book.Ambitions=AmbitionIndex.Validate(book,scenes);
        book.RelayTopics = book.EventRules.Where(r => r.Initiative?.Relay != null)
            .Select(r => (r.SiteSceneId,Topic:r.Topic!)).Distinct().ToLookup(p => p.SiteSceneId,p => p.Topic,StringComparer.Ordinal);
        var permanent = book.EventRules.Where(r => r.Permanent).SelectMany(r => r.Add).ToHashSet(StringComparer.Ordinal);
        if (permanent.Count > 0)
        {
            var actions = book.Scenes.SelectMany(s => s.Actions).Concat(book.Rules.Select(r => r.Action));
            if (actions.SelectMany(a => a.EffectiveRemovals).Any(permanent.Contains) ||
                book.EventRules.SelectMany(r => r.Remove.Concat(r.Add.SelectMany(id => book.ExclusiveFacts.GetValueOrDefault(id,[])))).Any(permanent.Contains))
                throw new BookValidationException("A permanent event must keep the facts it establishes.");
        }
        book.Discoveries = book.EventRules.SelectMany(r => r.Discoveries.Select(d => (Rule: r, Discovery: d)))
            .ToLookup(x => x.Discovery.SceneId,StringComparer.Ordinal);
        book.EventOpportunities = book.EventRules.Where(r => r.Opportunity != null)
            .ToLookup(r => (r.Opportunity!.SceneId,r.Opportunity.ActionId));
        book.EventTriggers = book.EventRules
            .SelectMany(r => r.ResetBy.Concat(r.AlsoTriggeredBy).Append(r.Trigger).OfType<StoryTrigger>().Distinct().Select(t => (Trigger: t, Rule: r)))
            .ToLookup(x => (x.Trigger.SceneId,x.Trigger.ActionId),x => x.Rule);
        book.EventEntries = book.EventRules.SelectMany(r => r.OnEntry.Select(id => (SceneId: id, Rule: r)))
            .ToLookup(x => x.SceneId,x => x.Rule,StringComparer.Ordinal);
    }
}
