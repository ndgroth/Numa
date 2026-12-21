namespace Numa.Core;

public sealed record WalkReceipt(string Origin, string Destination, int Metres);
internal sealed record WalkStop(string Image,string Arrival,WorldOption Inspect,int Minutes);

public sealed record MapWalk(string ActionId, string PlaceId, string Label, int Minutes, int Metres,
    IReadOnlyList<MapPoint> Path);

public sealed partial class StoryGeography
{
    private sealed record Footpath(Scene Origin, string PlaceId, MapPlace Destination, MapWalk Walk);
    private ILookup<string, Footpath> footpaths = Array.Empty<Footpath>().ToLookup(p => p.PlaceId);
    private IReadOnlyDictionary<(string Actor, string Location), MapScene> priorSites =
        new Dictionary<(string, string), MapScene>();

    // A geographic path can serve other listeners at the same place in
    // this chapter. Never borrow another role's scene, prose or privileges.
    private void IndexFootpaths(BookEdition book, IReadOnlyDictionary<string, ActionRule> shared)
    {
        StoryAction? PlainWalk(MapJourney leg)
        {
            if (leg.Mode != "walk" || leg.Path.Count < 2 || leg.Deadlines is { Count: > 0 }) return null;
            var origin = book.FindScene(leg.SceneId)!;
            if (origin.World is not null || origin.Interventions.Count != 0) return null;
            var action = origin.Actions.Find(a => a.Id == leg.ActionId);
            if (action is null && shared.TryGetValue(leg.ActionId, out var rule) &&
                rule.Visited.Count == 0 && rule.Unvisited.Count == 0) action = rule.Action;
            return action is { To: not null, Minutes: > 0 and <= 1440, Requires.Count: 0, Forbids.Count: 0,
                Add.Count: 0, Remove.Count: 0, SituationRequires.Count: 0, SituationChanges.Count: 0,
                ArcRequires.Count: 0, ArcChanges.Count: 0, Timing: null, Held: null, Object: null,
                KnowledgeRequires: null, BeliefRequires: null, MessageRequires: null, TeamRequires: null,
                DisclosureRequires: null, Pursuit: null, Handoff: null, Exchange: null } ? action : null;
        }

        var paths = new List<Footpath>();
        foreach (var (index, leg) in Journeys.Index())
        {
            if (PlainWalk(leg) is not { To: { } target } go) continue;
            var destination = Place(Destination(leg.SceneId, leg.ActionId)!)!;
            if (destination.Kind is not ("beach" or "landmark" or "vista" or "waterfront" or "town")) continue;
            var origin = At(leg.SceneId)!.PlaceId;
            var source = book.FindScene(leg.SceneId)!;
            if (book.FindScene(target)!.Chapter != source.Chapter ||
                !JourneysFrom(target).Any(back => PlainWalk(back) is { } home &&
                    home.To == leg.SceneId && home.Minutes == go.Minutes)) continue;
            paths.Add(new(source, origin, destination, new($"map-walk-{index}", destination.Id,
                $"Walk to {destination.Name}", go.Minutes, leg.Metres, leg.Path)));
        }
        footpaths = paths.OrderByDescending(p => p.Origin.Chapter).ToLookup(p => p.PlaceId, StringComparer.Ordinal);

        // A repeated label is useful only when the edition puts it at one
        // unambiguous site for these eyes, with a verified public departure.
        priorSites = Scenes.Select(s => (Site:s, Scene:book.FindScene(s.SceneId)!))
            .GroupBy(pair => (pair.Scene.ViewpointId, pair.Scene.Location))
            .Where(group => group.Select(p => p.Site.PlaceId).Distinct(StringComparer.Ordinal).Count() == 1)
            .SelectMany(group => group.Where(p => footpaths[p.Site.PlaceId].Any(path => path.Origin.Id == p.Scene.Id))
                .OrderBy(p => p.Scene.Chapter).Take(1))
            .ToDictionary(p => (p.Scene.ViewpointId, p.Scene.Location), p => p.Site);
    }

    public MapScene? EarlierSite(BookEdition book, Scene scene) =>
        scene.ViewpointId != "source-narrator" && At(scene.Id) is null &&
        priorSites.TryGetValue((scene.ViewpointId, scene.Location), out var site) &&
        book.FindScene(site.SceneId) is { } origin && origin.Chapter < scene.Chapter &&
        origin.PlaceId == scene.PlaceId ? site : null;

    public IEnumerable<MapWalk> WalksFrom(BookEdition book, Reading state, MapScene site) =>
        WalkOptions(book, state, site).Select(o => o.Walk);

    // Use the ordinary local-visit receipt. Returning, forking, the clock and
    // remembered places all use the same path as other reading-specific trips.
    public Reading Walk(BookEdition book, Reading state, MapScene site, string actionId)
    {
        var (walk, action, addition) = WalkOptions(book, state, site).FirstOrDefault(o => o.Walk.ActionId == actionId);
        if (walk is null) throw new InvalidOperationException("This walk is no longer available.");
        var ready = addition is null ? state : state with { Additions = [.. state.Additions, addition] };
        return StoryEngine.ApplyResolved(book, ready, action);
    }

    private IEnumerable<(MapWalk Walk, StoryAction Action, WorldAddition? Addition)> WalkOptions(
        BookEdition book, Reading state, MapScene site)
    {
        var scene = book.FindScene(state.SceneId)!.At(state);
        if (scene.Ending || scene.Interventions.Count != 0 || scene.ReplyReturn is not null ||
            scene.ViewpointId == "source-narrator" || state.Branch != null || ReadingWorld.Position(state) >= 0 ||
            ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful || JourneysFrom(scene.Id).Any() ||
            state.Events.Any(e => e.Outcome == EventOutcome.Pending) || !ReferenceEquals(At(site.SceneId), site) ||
            scene.World?.Routes.Count > 0 || scene.Capabilities?.Limits.Count > 0) yield break;
        if (site.SceneId != scene.Id && !ReferenceEquals(EarlierSite(book, scene), site) && (At(scene.Id) != null ||
            PovChoices.ChapterOpening(book, scene) is not { } link ||
            link.Chapter.Id != site.SceneId || link.Chapter.Location != scene.Location)) yield break;
        var from = Place(site.PlaceId)!;
        foreach (var path in footpaths[site.PlaceId].Where(p => p.Origin.Chapter == scene.Chapter ||
            p.Origin.Chapter < scene.Chapter && p.Origin.ViewpointId == scene.ViewpointId)
            .DistinctBy(p => p.Destination.Id))
        {
            var walk = path.Walk;
            if (!site.KnownPlaces.Contains(walk.PlaceId) || state.Minute > int.MaxValue - 2 * walk.Minutes ||
                scene.Actions.Any(a => a.Id == walk.ActionId)) continue;
            var to = path.Destination;
            var duration = walk.Minutes == 1 ? "one minute" : $"{walk.Minutes} minutes";
            var arrival=$"You leave {from.Name} on foot. After {duration} you reach {to.Name}.";
            if (book.WalkStops.TryGetValue(to.Id,out var stop) && WorldRules.CanSense(scene,scene.ViewpointId,"sight") &&
                PassageSafety.Allows(book,scene,state,stop.Arrival))
                arrival+="\n\n"+stop.Arrival;
            var go = new WorldOption(walk.Label,arrival);
            var back = new WorldOption($"Walk back to {from.Name}", $"After {duration} on foot, you are back at {from.Name}.");
            var route = new WorldRoute(to.Name, go, back, walk.Minutes)
                { MapWalk = new(from.Id, to.Id, walk.Metres) };
            int index = state.Additions.FindIndex(a => a.SceneId == scene.Id && a.ViewpointId == scene.ViewpointId &&
                a.Detail.Route?.MapWalk == route.MapWalk);
            WorldAddition? addition = null;
            if (index < 0)
            {
                index = state.Additions.Count;
                var detail = new WorldDetail("place", to.Name, to.Name, go.Outcome, $"Remember {to.Name}",
                    $"The walk from {from.Name} to {to.Name} took {duration}.") { Route = route };
                addition = new(state.Revision + 1, scene.Id, scene.ViewpointId, scene.Location, detail);
            }
            var action = new StoryAction { Id = walk.ActionId, Label = go.Label, Passage = go.Outcome,
                Minutes = walk.Minutes, WorldAction = new("go", index, index) };
            if (ReadingWorld.Allows(book, scene, state, action) &&
                ReadingWorld.Allows(book, scene, state, new StoryAction { Id = $"world-{index}-back",
                    Label = back.Label, Passage = back.Outcome, Minutes = walk.Minutes, WorldAction = new("back", index, -1) }))
                yield return (walk, action, addition);
        }
    }
}
