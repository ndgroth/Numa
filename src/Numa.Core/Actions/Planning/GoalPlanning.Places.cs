namespace Numa.Core;

public static partial class GoalPlanning
{
    // An inspect request names the visible carrier, never its hidden contents.
    // Accept an entire known name, not a word shared by several objects.
    private static string? InspectionObject(string goal)
    {
        string request = StoryEngine.MatchText(goal);
        if (request.StartsWith("check ",StringComparison.Ordinal)) request = "inspect " + request[6..];
        if (CommandPhrasing.Parse(request,true) is not
            { Verb: "inspect" or "look inside" or "examiner" or "regarder dans", Cautious:false } parsed)
            return null;
        return parsed.Object;
    }

    private static bool Inspect(StoryAction action,Scene site,string? name)
    {
        if (name == null || action.Carrier is not { Kind:"inspect" } carrier) return false;
        var item = site.InitialPlacements.Find(p => p.Id == carrier.CarrierId);
        return item != null && CommandPhrasing.Parse("inspect " + item.Name,false)?.Object == name;
    }

    private static string? LocalInspection(BookEdition book,Reading state,string goal,IReadOnlyList<StoryAction> current)
    {
        if (InspectionObject(goal) is not { } name || book.FindScene(state.SceneId) is not { } scene) return null;
        var choices = current.Where(a => Inspect(a,scene,name)).Take(2).ToArray();
        return choices is [var one] ? one.Id : null;
    }

    // Away from a place the actor has their last encounter, not a live view
    // of the site. Search remembered choices with known public prerequisites.
    // Even a private move of the sought object cannot change the advice.
    public static GoalAdvice? ReturnToKnownPlace(BookEdition book, Reading state, string goal,
        IReadOnlyList<StoryAction> current)
    {
        if (goal.Length is < 2 or > 200 || current.Count == 0 || state.Turns.Count is 0 or > 4096 ||
            book.FindScene(state.SceneId)?.At(state) is not { } here ||
            !ReaderIntentions.Available(here,state) || ReaderIntentions.IsControl(goal) ||
            StoryEngine.MatchAction(current,goal) != null || LocalInspection(book,state,goal,current) != null)
            return null;

        var actor = here.ViewpointId;
        var past = state.Turns.TakeLast(128).Reverse().Where(t => t.Revision <= state.Revision &&
            book.FindScene(t.FromSceneId)?.ViewpointId == actor).ToArray();
        var places = past.Select(t => t.FromSceneId).Prepend(here.Id).Distinct().Take(32)
            .Select(id => book.FindScene(id)!).Where(s => s.Interventions.Count == 0 && !s.Ending)
            .ToDictionary(s => s.Id);
        var noun = InspectionObject(goal);
        if (noun != null)
        {
            // A new scene may revisit a room through a different doorway.
            // Require a previously visible, stable description of the same
            // object there before considering the offered return journey.
            var visited = places.Values.Where(s => s.Arrivals.Count == 0 && s.Claims.Count == 0 &&
                WorldRules.CanSense(s,actor,"sight")).ToArray();
            foreach (var link in current.Where(a => a.To != null && !places.ContainsKey(a.To)).Take(16))
            {
                if (book.FindScene(link.To!) is not { Ending:false, Interventions.Count:0 } stop ||
                    stop.ViewpointId != actor || !stop.Actions.Any(a => Inspect(a,stop,noun))) continue;
                if (visited.Any(prior => (prior.PlaceId != null && stop.PlaceId != null
                        ? prior.PlaceId == stop.PlaceId : prior.Location == stop.Location) &&
                    Mentions(StoryEngine.NormalizeWords(prior.Passage),noun))) places.Add(stop.Id,stop);
            }
        }
        if (places.Count < 2) return null;
        var known = FactVisibility.ForPrompt(book,here,state).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var disclosed = new HashSet<string>(known);
        var moved = new Dictionary<string,string>();
        foreach (var turn in past)
            foreach (var change in turn.Audit?.Changes ?? [])
            {
                if (!change.KnownTo.Contains(actor)) continue;
                if (change.Kind == "item") moved.TryAdd(change.Subject,change.Effect);
                if (change.Kind == "fact" && book.FactsById.TryGetValue(change.Subject,out var fact) &&
                    FactVisibility.ForViewpoint(fact,here))
                    disclosed.Add(change.Subject);
            }

        bool Familiar(StoryAction action) =>
            action.Requires.Concat(action.Forbids).All(disclosed.Contains) &&
            action.Message == null && action.MessageRequires == null && action.DisclosureRequires == null &&
            action.BeliefRequires == null && action.KnowledgeRequires == null && action.PerspectiveRequires == null && action.TeamRequires == null &&
            action.ArcRequires.Count == 0 && action.SituationRequires.Count == 0 && action.Pursuit == null;

        var routes = new Dictionary<string,StoryAction[]> { [here.Id] = current.ToArray() };
        var targets = new Dictionary<string,StoryAction>();
        foreach (var site in places.Values.Where(s => s.Id != here.Id))
        {
            var shown = new HashSet<string>(StringComparer.Ordinal);
            foreach (var turn in past.Where(t => t.FromSceneId == site.Id))
            {
                shown.Add(turn.ActionId);
                if (turn.Offered != null) shown.UnionWith(turn.Offered);
            }
            // Initial placements are observable during a visit even if the
            // optional inspection was outside the four suggestions.
            bool Recognized(StoryAction a) =>
                (a.Carrier is not { Kind:"inspect" } carrier || !moved.TryGetValue(carrier.CarrierId,out var last) ||
                    last == IncidentalActions.Place(site)) &&
                (shown.Contains(a.Id) || Inspect(a,site,noun) && WorldRules.CanSense(site,actor,"sight"));
            var choices = site.Actions.Concat(book.Rules.Where(r => r.AppliesTo(site)).Select(r => r.Action))
                .Where(a => Recognized(a) && Familiar(a)).Take(64).ToArray();
            routes[site.Id] = choices;
            var exact = StoryEngine.MatchAction(choices,goal);
            var matches = choices.Where(a => a.Id == exact || Inspect(a,site,noun)).Take(2).ToArray();
            if (matches is [var one]) targets.Add(site.Id,one);
        }
        if (targets.Count == 0 || targets.Values.Where(a => a.Carrier != null)
            .Select(a => a.Carrier!.CarrierId).Distinct().Take(2).Count() > 1) return null;

        // Only known transitions and already disclosed facts are projected.
        // Never consult a remote mailbox, a hidden event or an absent actor.
        var queue = new Queue<(string Scene,HashSet<string> Facts,string? First,int Depth)>();
        queue.Enqueue((here.Id,known,null,0));
        static string Signature(HashSet<string> facts) => string.Join(" ",facts.Order(StringComparer.Ordinal));
        var seen = new HashSet<(string Scene,string Facts)> { (here.Id,Signature(known)) };
        int expanded = 0;
        while (queue.TryDequeue(out var node))
        {
            if (node.First != null && targets.TryGetValue(node.Scene,out var target) &&
                StoryEngine.IsEligible(target,node.Facts))
            {
                string reason = ReaderIntentions.InFrench(goal)
                    ? "Revenez sur vos pas pour vérifier la situation. Elle a pu changer depuis votre visite."
                    : "Return to a familiar place and check again. Things may have changed since your last visit.";
                return new(node.First,reason,node.Depth+1);
            }
            if (node.Depth >= MaxDepth-1 || expanded >= MaxNodes) continue;
            foreach (var step in routes[node.Scene].OrderByDescending(a => a.To != null))
            {
                var next = step.To ?? node.Scene;
                if (!places.ContainsKey(next) || node.Depth == 0 &&
                        (step.Label.Length > 200 || StoryEngine.MatchAction(current,step.Label) != step.Id ||
                            !PassageSafety.Allows(book,here,state,step.Label)) ||
                    node.Depth > 0 && (!Familiar(step) || !StoryEngine.IsEligible(step,node.Facts))) continue;
                var facts = new HashSet<string>(node.Facts);
                facts.ExceptWith(step.EffectiveRemovals);
                facts.UnionWith(step.Add.Where(disclosed.Contains));
                if (!seen.Add((next,Signature(facts)))) continue;
                queue.Enqueue((next,facts,node.First ?? step.Label,node.Depth + 1));
                if (++expanded >= MaxNodes) break;
            }
        }
        return null;
    }
}
