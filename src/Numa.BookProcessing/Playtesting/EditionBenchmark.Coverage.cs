using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed partial record EditionBenchmark
{
    private sealed record Structural(int Depth,int Psychology,int World,int Scenes,int Linked,int Recurring,
        int SourceChapters,int CitedChapters,int Contacts,int Directed,int Quotes,int Exact,int Autonomous);

    private static Structural Coverage(PublishedBook edition,RouteProfile[] routes,CancellationToken token)
    {
        var book=edition.Book;
        var relationships=book.Facts.Where(f=>f.Relationship!=null).Select(f=>f.Id).ToHashSet(StringComparer.Ordinal);
        var responses=(book.Responses ?? []).Select(r=>r.Effect.SceneId)
            .Concat(book.EventRules.Where(r=>r.Initiative!=null).Select(r=>r.SiteSceneId))
            .ToHashSet(StringComparer.Ordinal);
        var dependencies=new HashSet<string>(StringComparer.Ordinal);
        var initiatives=book.EventRules.Where(r=>r.Initiative!=null).Select(r=>r.SiteSceneId).ToHashSet(StringComparer.Ordinal);
        var originals=book.Scenes.Where(s=>book.FormatVersion>=BookEdition.LiteraryFormat &&
            s.ViewpointId==FullBookCompiler.BaselineId && !s.Ending)
            .ToLookup(s=>s.Chapter,s=>s.Passage);
        var chapters=new HashSet<int>();
        var quotations=new HashSet<(int Chapter,string Quote)>();
        int contacts=0,directed=0,exact=0,autonomous=0;
        bool Earlier(string from,Scene current) =>
            book.FindScene(from) is {} prior && prior.ViewpointId==current.ViewpointId &&
            prior.HistoryScope==current.HistoryScope && prior.Chapter<current.Chapter;
        foreach (var response in book.Responses ?? [])
            if (book.FindScene(response.Effect.SceneId) is {} target && Earlier(response.Cause.SceneId,target))
                dependencies.Add(target.Id);
        foreach (var rule in book.EventRules)
        foreach (var discovery in rule.Discoveries)
            if (book.FindScene(discovery.SceneId) is {} target && Earlier(rule.SiteSceneId,target))
                dependencies.Add(target.Id);

        var none=new HashSet<string>(StringComparer.Ordinal);
        int depth=0,psychology=0,world=0,scenes=0,linked=0,recurring=0;
        foreach (var route in routes)
        {
            token.ThrowIfCancellationRequested();
            bool motivated=false,connected=false;
            bool social=false,directional=false,independent=false;
            // Each history keeps its own chronology. An unrelated branch in
            // the same chapter cannot supply this decision's prerequisite.
            var effects=new Dictionary<(string? History,string Fact),int>();
            var choices=new Dictionary<(string? History,int Chapter),HashSet<string>>();
            foreach (var scene in route.Scenes)
            {
                token.ThrowIfCancellationRequested();
                scenes++;
                if (originals.Contains(scene.Chapter))
                {
                    foreach (var quote in scene.LiteraryCues.Select(c=>c.Quote).Concat(scene.Perspectives.Select(p=>p.Quote)))
                    {
                        if (!quotations.Add((scene.Chapter,quote))) continue;
                        if (!originals[scene.Chapter].Any(text=>text.Contains(quote,StringComparison.Ordinal))) continue;
                        chapters.Add(scene.Chapter);
                        exact++;
                    }
                }
                social|=scene.People.Count>0;
                directional|=scene.Perspectives.Any(p=>p.TowardId!=null) || scene.ResponsePolicies is {Count:>0} ||
                    scene.Actions.Any(a=>a.EmotionalEffect!=null || a.Add.Any(relationships.Contains));
                independent|=initiatives.Contains(scene.Id) || scene.People.Any(p=>p.Agency!=null);
                if (Prepared(edition.Guide,scene,none)) world++;
                motivated|=responses.Contains(scene.Id) || scene.Perspectives.Count>0 ||
                    scene.ResponsePolicies is {Count:>0} || scene.People.Any(p=>p.Agency!=null) ||
                    scene.LiteraryCues.Any(c=>c.Kind is "motive" or "belief" or "relationship");
                connected|=dependencies.Contains(scene.Id) ||
                    scene.LiteraryLinks.Any(l=>Earlier(l.EarlierSceneId,scene)) ||
                    scene.Perspectives.Any(p=>p.EarlierSceneId is {} id && Earlier(id,scene));
                foreach (var action in scene.Actions)
                {
                    if (!RouteReview.IsSceneChoice(action)) continue;
                    var key=(scene.HistoryScope,scene.Chapter);
                    if (!choices.TryGetValue(key,out var labels))
                        choices.Add(key,labels=new(StringComparer.OrdinalIgnoreCase));
                    labels.Add(action.Label.Trim());
                    motivated|=action.Motives is {Count:>0} || action.EmotionalEffect!=null ||
                        action.PerspectiveRequires!=null || action.BeliefRequires!=null ||
                        action.Add.Any(relationships.Contains) || action.Requires.Any(relationships.Contains);
                    if (connected) continue;
                    connected=action.PerspectiveRequires is {} perspective && Earlier(perspective.SceneId,scene) ||
                        action.Requires.Concat(action.Forbids).Any(f=>
                            effects.TryGetValue((scene.HistoryScope,f),out int at) && at<scene.Chapter);
                    foreach (var fact in action.Add)
                        effects.TryAdd((scene.HistoryScope,fact),scene.Chapter);
                }
            }
            if (choices.GroupBy(c=>c.Key.History).Any(history=>
                history.Skip(1).Any(chapter=>!chapter.Value.SetEquals(history.First().Value)))) depth++;
            if (motivated) psychology++;
            if (social)
            {
                contacts++;
                if (directional) directed++;
                if (independent) autonomous++;
            }
            if (route.Scenes[0].Chapter<route.Scenes[^1].Chapter)
            {
                recurring++;
                if (connected) linked++;
            }
        }
        return new(depth,psychology,world,scenes,linked,recurring,originals.Count,chapters.Count,contacts,directed,
            quotations.Count,exact,autonomous);
    }

    private static bool Prepared(WorldGuide guide,Scene scene,IReadOnlySet<string> none)
    {
        if (string.IsNullOrWhiteSpace(scene.PlaceId) &&
            (string.IsNullOrWhiteSpace(scene.Location) || scene.Location==FullBookCompiler.UnspecifiedLocation))
            return false;
        return scene.Fixtures.Count>0 || scene.IncidentalItems.Count>0 || scene.Possessions.Count>0 ||
            scene.InitialPlacements.Count>0 || scene.ItemUses is {Count:>0} ||
            scene.Capabilities is {Limits.Count:>0} or {Abilities.Count:>0} ||
            scene.World is {Requirements.Count:>0} or {Routes.Count:>0} or {Laws.Count:>0} or
                {Perceptions.Count:>0} or {Exposures.Count:>0} or {OutOfReach.Count:>0} ||
            WorldRules.CanSense(scene,scene.ViewpointId,"sight") &&
            guide.ForScene(scene.Chapter,scene.Id,none).Any(e=>
                !string.IsNullOrWhiteSpace(e.InspectAs) || !string.IsNullOrWhiteSpace(e.PhysicalItemId));
    }
}
