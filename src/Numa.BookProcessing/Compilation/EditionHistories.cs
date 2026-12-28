using Numa.Core;

namespace Numa.BookStudio;

public static partial class EditionCompiler
{
    // These are normal edition scenes, actions and facts. No interpreter or provider
    // can route around the engine's eligibility checks. Only the compiler names them.
    internal static string HistoryKey(AlternativeHistory path) => "fork-" + path.Fingerprint[..20];

    private static void BindHistories(BookEdition book, StudioDraft draft, List<MapScene> mapAnchors)
    {
        if (draft.Histories is not { Paths.Count: >0 } histories) return;
        var scenes = book.Scenes.ToDictionary(s => s.Id);
        var routes = draft.Scenes.GroupBy(s => s.Viewpoint).ToDictionary(g => g.Key,g => g.OrderBy(s => s.Order).ToArray());
        foreach (var path in histories.Paths)
        {
            var route = routes[path.Viewpoint];
            var position = Array.FindIndex(route,s => s.Order == path.OriginOrder);
            var origin = scenes[RouteSceneId(path.Viewpoint,position)];
            var story = path.Story;
            var id = HistoryKey(path);
            var prepared = id + ".prepared";
            var dropped = id + ".withdrawn";
            var changed = id + ".committed";
            var effort = id + ".effort";
            var dilemma = id + ".dilemma";
            var reckoning = id + ".reckoning";
            var actor = path.Viewpoint;
            var trail = path.Continuation;
            var before = trail?.Encounters.Where(e=>e.Chapter<path.LaterChapter).ToArray() ?? [];
            var after = trail?.Encounters.Where(e=>e.Chapter>path.LaterChapter).ToArray() ?? [];
            var sites = trail?.Reconstruction==null ? null : route.ToDictionary(e=>e.Order);
            var compiledSites = path.Future==null ? null : route.Index().ToDictionary(
                row=>row.Item.Order,row=>scenes[RouteSceneId(actor,row.Index)]);
            var callbacks = (trail?.Encounters ?? []).Where(e=>e.Choice!=null)
                .ToDictionary(e=>e.Choice!.ConsequenceChapter);
            var finalSite = after.Length>0 ? sites?.GetValueOrDefault(after[^1].Order) : null;
            var spent = before.Sum(e=>e.Minutes);
            var learned = id+".investigated";
            var closing = id+".closing";
            if (trail?.Recall!=null)
                book.Facts.Add(new() { Id=learned, Kind="knowledge", Label=trail.Encounters.Single(e=>e.Investigate!=null).Investigate!.Label,
                    KnownTo=[actor], ReaderVisible=false });
            foreach (var fact in new[] { prepared,dropped,changed,effort })
            {
                var remembered = fact==effort && path.Future?.Encounters.Any(e=>e.PursuedPassage!=null)==true;
                book.Facts.Add(new() { Id=fact, Kind="event", Label=remembered ? story.Pursue.Passage : story.Goal,
                    KnownTo=[actor], ReaderVisible=remembered });
            }
            var active = new List<string> { dilemma,reckoning };
            book.Arcs.Add(new StoryArc
            {
                Id=id, Title=story.Goal, Kind="objective", ReaderVisible=true,
                Beats=[new() { Id=id+".begun", Title=story.Goal, Scenes=active, Requires=[changed] }]
            });

            // Preserve all source transitions. Planning is reversible, committing
            // changes the route before the causally dependent event can occur.
            var prevented = ExcludePreventedEvents(book,route,path,new(origin.Id,id+".commit"),changed,draft);
            var prepare = ResolveCommands(story.Prepare,origin.Actions);
            origin.Actions.Add(new StoryAction
            {
                Id=id+".prepare", Label=prepare.Label, Passage=prepare.Passage, Aliases=prepare.Aliases,
                Add=[prepared], Forbids=[prepared,dropped,changed,..prevented], Topic=id
            });
            var withdraw = ResolveCommands(story.Withdraw,origin.Actions);
            origin.Actions.Add(new StoryAction
            {
                Id=id+".withdraw", Label=withdraw.Label, Passage=withdraw.Passage, Aliases=withdraw.Aliases,
                Requires=[prepared], Remove=[prepared], Add=[dropped], Forbids=[changed]
            });
            var commit = ResolveCommands(story.Commit,origin.Actions);
            var intervention = new StoryAction
            {
                Id=id+".commit", Label=commit.Label, Passage=commit.Passage, Aliases=commit.Aliases,
                Topic=id, To=dilemma, Add=[changed], Forbids=[changed,dropped,..prevented],
                ArcChanges=[Progress("commit","progress",story.Goal)]
            };
            origin.Actions.Add(intervention);

            // No source entry or switch links are installed on replacement scenes.
            // Neither the avoided outcome nor its handoffs, facts and next-scene
            // triggers are applied. The existing reading keeps all unrelated state.
            var first = Chain(before,reckoning);
            var decisionScene = SceneAt(dilemma,path.Chapter,story.Goal,story.Dilemma,
                [Decision("pursue",story.Pursue,true,story.PursueStance),
                 Decision("relent",story.Relent,false,story.RelentStance)]);
            book.Scenes.Add(decisionScene);
            var final = SceneAt(reckoning,path.LaterChapter,story.Goal,story.Reckoning,
                [Finish("close",story.Close,[]),Finish("fulfil",story.Fulfil,[effort]),
                 Finish("combine",story.Combine,[prepared,effort])]);
            book.Scenes.Add(final);
            if (trail is { CarryOn:{} more, Settle:{} settle, Closing:{} question } && after.Length>0)
            {
                var continuing = Chain(after,closing);
                final.Actions.Add(new() { Id=id+".continue", Label=more.Label, Aliases=more.Aliases,
                    Passage=more.Passage, To=continuing, Topic=id });
                active.Add(closing);
                var lastChapter = after[^1].Chapter;
                var outcomes = new List<StoryAction> { Finish("settle",settle,[],lastChapter) };
                if (trail.Recall is {} recall) outcomes.Add(Finish("recall",recall,[learned],lastChapter));
                book.Scenes.Add(SceneAt(closing,lastChapter,story.Goal,question,outcomes,site:finalSite));
            }
            if (path.Future is {} future)
            {
                if (future.Reaction is {} reaction)
                    HistoryReactions.Bind(book,path,reaction,origin,intervention,decisionScene,final,changed);
                var byOrder = route.ToDictionary(r => r.Order);
                string StepId(int index) => id+".future."+index;
                StoryAction Follow(string key,PreparedTurn move,string destination) => new()
                {
                    Id=key,Label=move.Label,Aliases=move.Aliases,Passage=move.Passage,
                    To=destination,Topic=id,Requires=[changed]
                };
                final.Actions.Add(Follow(id+".future",future.Continue,StepId(0)));
                foreach (var (index,encounter) in future.Encounters.Index())
                {
                    var site = byOrder[encounter.Order];
                    var key = StepId(index);
                    var episode = SceneAt(key,encounter.Chapter,encounter.Title,encounter.Passage,[],site:site);
                    if (encounter.PursuedPassage is {} pursued)
                        episode.Arrivals.Add(new() { Requires=[effort], Passage=pursued });
                    if (encounter.Forward is {} forward)
                        episode.Actions.Add(Follow(key+".next",forward,StepId(index+1)));
                    else
                    {
                        var end = future.Ending;
                        var exit = key+".end";
                        book.Scenes.Add(SceneAt(exit,encounter.Chapter,end.Title,end.Passage,[],true,site));
                        episode.Actions.Add(new() { Id=key+".finish",Label=end.Label,Passage=end.Outcome,To=exit,
                            Topic=id,ArcChanges=[Progress("resolved","resolved",end.Title)] });
                        if (future.PursuitEnding is {} earned)
                        {
                            var goal=key+".goal";
                            book.Scenes.Add(SceneAt(goal,encounter.Chapter,earned.Title,earned.Passage,[],true,site));
                            episode.Actions.Add(new() { Id=key+".fulfil",Label=earned.Label,Passage=earned.Outcome,To=goal,
                                Requires=[changed,effort],Topic=id,ArcChanges=[Progress("resolved","resolved",earned.Title)] });
                        }
                        if (future.Return is {} resume)
                        {
                            var next = Array.FindIndex(route,r => r.Order==resume.Order);
                            episode.Actions.Add(new()
                            {
                                Id=key+".return",Label=resume.Action.Label,Aliases=resume.Action.Aliases,
                                Passage=resume.Action.Passage,Topic=id,Requires=[changed],To=RouteSceneId(actor,next),
                                HistoryReturn=new(new(origin.Id,intervention.Id),changed),
                                ArcChanges=[Progress("resolved","resolved",resume.Action.Label)]
                            });
                        }
                    }
                    active.Add(key);
                    book.Scenes.Add(episode);
                }
            }

            string Chain(HistoryEncounter[] encounters,string destination)
            {
                for (int i=encounters.Length-1;i>=0;i--)
                {
                    var encounter=encounters[i];
                    var key=id+".encounter."+encounter.Order;
                    var forward=encounter.Forward;
                    var actions=new List<StoryAction>
                    {
                        new() { Id=key+".advance", Label=forward.Label, Aliases=forward.Aliases, Passage=forward.Passage,
                            Minutes=encounter.Minutes, Topic=id, To=destination }
                    };
                    if (encounter.Investigate is {} investigate)
                        actions.Add(new() { Id=key+".investigate", Label=investigate.Label, Aliases=investigate.Aliases,
                            Passage=investigate.Passage, Topic=id, Add=[learned], Forbids=[learned] });
                    var scene=SceneAt(key,encounter.Chapter,encounter.Title,encounter.Passage,actions,
                        site:sites?.GetValueOrDefault(encounter.Order));
                    if (encounter.Choice is {} choice)
                    {
                        var receipt=Receipt(encounter);
                        var decision=choice.Decision;
                        book.Facts.Add(new() { Id=receipt,Kind="knowledge",Label=decision.Label,KnownTo=[actor],ReaderVisible=true });
                        actions.Add(new() { Id=key+".decide",Label=decision.Label,Aliases=decision.Aliases,
                            Passage=decision.Passage,Topic=id,Minutes=encounter.Minutes,To=destination,Add=[receipt] });
                    }
                    if (callbacks.TryGetValue(encounter.Chapter,out var earlier))
                    {
                        var receipt=Receipt(earlier);
                        var recalled=receipt+".recalled";
                        var result=earlier.Choice!;
                        var follow=result.Followup;
                        book.Facts.Add(new() { Id=recalled,Kind="knowledge",Label=follow.Label,KnownTo=[actor],ReaderVisible=false });
                        scene.Arrivals.Add(new() { Requires=[receipt],Passage=encounter.Passage+"\n\n"+result.Consequence });
                        actions.Add(new() { Id=key+".respond",Label=follow.Label,Aliases=follow.Aliases,Passage=follow.Passage,
                            Topic=id,Requires=[receipt],Forbids=[recalled],Add=[recalled] });
                    }
                    book.Scenes.Add(scene);
                    active.Add(key);
                    destination=key;
                }
                return destination;
            }

            string Receipt(HistoryEncounter e) => id+".decision."+e.Order;

            ArcChange Progress(string stage,string status,string label) =>
                new(id,stage,status) { KnownTo=[actor], ReaderLabel=label };

            Scene SceneAt(string key,int chapter,string title,string text,List<StoryAction> actions,bool ending=false,
                AdaptedScene? site=null)
            {
                // Only the reviewed site carries over. Its source route's
                // destinations and visibility grants belong to that route.
                if (site?.MapPlace?.Place is { } place) mapAnchors.Add(new(key,place.Id));
                return new()
                {
                    Id=key, ViewpointId=actor, ViewpointName=origin.ViewpointName, Chapter=chapter, HistoryScope=id,
                    ViewpointPortrait=origin.ViewpointPortrait,
                    Location=site?.Location ?? origin.Location, PlaceId=site==null ? origin.PlaceId :
                        compiledSites?[site.Order].PlaceId ?? site.PlaceId,
                    Title=title, Passage=text, Actions=actions,
                    Ending=ending, Capabilities=origin.Capabilities, Ambience=origin.Ambience,
                    Communication=origin.Communication?.GetValueOrDefault(actor) is { } speech ?
                        new() { [actor]=speech } : null
                };
            }

            StoryAction Decision(string suffix,PreparedTurn turn,bool pursue,string? stance)
            {
                var key = id+"."+suffix;
                var effects = new List<string>();
                if (pursue) effects.Add(effort);
                if (stance != null && path.Counterpart is { } other)
                {
                    var attitude = key+".stance";
                    book.Facts.Add(new() { Id=attitude, Kind="relationship", Label=stance, ReaderVisible=true,
                        Relationship=new(actor,other,"stance") });
                    effects.Add(attitude);
                }
                return new()
                {
                    Id=key, Label=turn.Label, Aliases=turn.Aliases, Passage=turn.Passage, Topic=id,
                    Minutes=(pursue ? story.PursueMinutes : story.RelentMinutes)-spent,
                    To=first, Add=effects, ArcChanges=[Progress(suffix,pursue ? "progress" : "setback",turn.Label)]
                };
            }

            StoryAction Finish(string suffix,CitedEnding ending,List<string> requires,int? chapter=null)
            {
                var key = id+"."+suffix;
                var destination = key+".ending";
                book.Scenes.Add(SceneAt(destination,chapter ?? path.LaterChapter,ending.Title,ending.Passage,[],true,
                    chapter!=null ? finalSite : null));
                return new()
                {
                    Id=key, Label=ending.Label, Passage=ending.Outcome, Topic=id, To=destination,
                    Requires=requires, Pursuit=requires.Count == 2 ? new(id,3,2) : null,
                    ArcChanges=[Progress(suffix,requires.Count == 0 && chapter==null ? "abandoned" : "resolved",ending.Title)]
                };
            }
        }
    }

    // A pending event can be a direct consequence or one of its verified effects.
    // One irreversible receipt closes the intervention once any of them occurs.
    private static IReadOnlyList<string> ExcludePreventedEvents(BookEdition book, AdaptedScene[] route,
        AlternativeHistory path, StoryTrigger commit, string changed, StudioDraft draft)
    {
        if (book.EventRules.Count == 0 || draft.Literary == null) return [];
        var people = ManuscriptCast.UniqueNames(draft.Cast.Where(c => c.Id != FullBookCompiler.BaselineId));
        var observations = CausalReading.Observations(draft).Where(o => o.Basis == "source" && o.Kind != "belief")
            .ToLookup(o => o.Evidence);
        var sites = route.Index().Where(s => s.Item.Order > path.OriginOrder)
            .SelectMany(s => s.Item.Evidence.Select(e => (s.Index,s.Item.Chapter,e)))
            .ToLookup(item => (item.Chapter,item.e.ParagraphId));
        var scheduled = book.EventRules.Index().Where(r => r.Item.ActorId == path.Viewpoint)
            .ToLookup(r => (r.Item.SiteSceneId,r.Item.Evidence));
        var matches = new HashSet<int>();
        foreach (var point in AlternativeHistories.CausalDescendants(draft,path,includeFuture:true).Prepend(path.Later))
        {
            var observed = observations[point].FirstOrDefault(o =>
                AlternativeHistories.TryActor(o,path.Viewpoint,people,out _));
            if (observed == null) continue;
            var locations = sites[(observed.Chapter,point.ParagraphId)]
                .Where(s => s.e.Quote.Contains(point.Quote,StringComparison.Ordinal))
                .Select(s => s.Index).Distinct().Take(2).ToArray();
            if (locations is not [var site]) continue;
            // Count all matching rules before checking which can safely be reset.
            // A second timer, even a recurring one, makes the identity ambiguous.
            var group = scheduled[(RouteSceneId(path.Viewpoint,site),point.Quote)];
            if (group.Take(2).ToArray() is not [var match] ||
                match.Item is not { PlanId:null, Recurrence:null, Initiative:null, Crossing:null, Repetitions:1,
                    LocationIndependent:false, ResetBy.Count:<16 }) continue;
            matches.Add(match.Index);
        }
        if (matches.Count == 0) return [];
        var happened = changed+".too-late";
        book.Facts.Add(new() { Id=happened, Kind="event", Label=path.Story.Goal,
            ReaderVisible=false, KnownTo=[path.Viewpoint] });
        foreach (var index in matches)
        {
            var rule = book.EventRules[index];
            book.EventRules[index] = rule with
            {
                ResetBy=[..rule.ResetBy,commit],
                Forbids=[..rule.Forbids,changed],
                Add=[..rule.Add,happened]
            };
        }
        return [happened];
    }
}
