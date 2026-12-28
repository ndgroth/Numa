using Numa.Core;

namespace Numa.BookStudio;

// A private editorial index. The test visits below always start with real
// opening states. An opportunity in this index is only an authored possibility.
internal sealed record ThematicSite(Scene Scene,int Decisions,int Boundaries,int Reactions,int Dependencies)
{
    internal int ViewpointSpeech { get; init; }
    internal int UnassignedSpeech { get; init; }
    internal int VisibleSummaries { get; init; }
    internal int DeliberateObservers { get; init; }
    internal bool VisualRole { get; init; }
    internal bool HearingRole { get; init; }

    internal static bool Speaks(Scene scene,StoryAction action) =>
        action.Speech.Any(s=>s.CharacterId==scene.ViewpointId);

    internal static ThematicSite[] Index(BookEdition book,CancellationToken token)
    {
        var requirements=book.Scenes.SelectMany(s=>s.Actions).Concat(book.Rules.Select(r=>r.Action))
            .SelectMany(a=>a.Requires).ToHashSet(StringComparer.Ordinal);
        var sites=new List<ThematicSite>();
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene.Ending || scene.ViewpointId==FullBookCompiler.BaselineId || PovChoices.IsPicker(book,scene)) continue;
            var choices=scene.Actions.Where(a=>RouteReview.IsSceneChoice(a) && !a.IsIncidental).ToArray();
            var spoken=choices.Where(a=>Speaks(scene,a)).ToArray();
            sites.Add(new(scene,choices.Length,choices.Count(a=>a.Participation!=null || a.ParticipationRequires!=null),
                choices.Count(a=>a.EmotionalEffect!=null),choices.Count(a=>a.Add.Any(requirements.Contains)))
            {
                ViewpointSpeech=spoken.Length,
                UnassignedSpeech=spoken.Count(a=>a.Hearing?.Lines.Any(l=>l.SpeakerId==scene.ViewpointId)!=true),
                VisibleSummaries=choices.Count(a=>a.WitnessSummary!=null),
                VisualRole=scene.People.Any(p=>p.ObservesActions),
                HearingRole=scene.People.Any(p=>p.HearsSpeech),
                DeliberateObservers=scene.World?.Social?.Attention?.Count(a=>a.Focus!=null) ?? 0
            });
        }
        return sites.OrderBy(s=>s.Scene.Chapter).ToArray();
    }
}

internal sealed record ThematicComparison(Scene Scene,string Choice,string Control,bool Skipped,AgencyTrial Outcome,
    string? Earned,AgencyPlaytest.Effects AfterReload)
{
    internal string? After { get; init; }
}

internal sealed record PlayedViewpoint(int Chapter,string Role,string? Actor,string Name,string Choice,string Passage);
internal sealed record ThematicWalk(int Visits,int Eligible,int Rejected,IReadOnlyList<ThematicComparison> Pairs)
{
    internal int Contexts { get; init; }
    internal IReadOnlyList<PlayedViewpoint> Viewpoints { get; init; }=[];

    // Two independently verified readings of a chapter. They are never
    // treated as two witnesses to an event or as two alternate histories.
    internal IEnumerable<(PlayedViewpoint First,PlayedViewpoint Second)> ParallelReadings()
    {
        foreach (var group in Viewpoints.Where(v=>v.Actor!=null).GroupBy(v=>v.Chapter))
        {
            var choices=group.DistinctBy(v=>v.Actor).Take(12).ToArray();
            for (var i=0;i<choices.Length-1;i++)
            for (var j=i+1;j<choices.Length;j++)
                if (choices[i].Passage!=choices[j].Passage && choices[i].Choice!=choices[j].Choice)
                    yield return (choices[i],choices[j]);
        }
    }
}

internal sealed partial class AgencyPlaytest
{
    // Test a named route from its own opening. The caller never supplies
    // either character's memories, relationship ratings or permissions.
    internal PlayedViewpoint? PlayViewpoint(IEnumerable<ThematicSite> sites,CastIdentityReview identities,
        string actor,int chapter,CancellationToken token)
    {
        foreach (var site in sites.Where(s=>s.Scene.Chapter==chapter && s.Decisions>0 &&
            identities.ActorFor(s.Scene.ViewpointId,chapter)==actor).Take(3))
        {
            token.ThrowIfCancellationRequested();
            var scene=site.Scene;
            foreach (var state in Visits(scene,token).Take(2))
            {
                var choices=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,state))
                    .Where(a=>Decision(a) && scene.Actions.Any(b=>a.Id==b.Id && a.Label==b.Label));
                if (Witness(scene,actor,state,choices) is {} verified) return verified;
            }
        }
        return null;
    }

    private PlayedViewpoint? Witness(Scene scene,string? actor,Reading state,IEnumerable<StoryAction> choices)
    {
        var opening=EditionPlaytest.Restore(state);
        foreach (var choice in choices.Take(3))
            if (ConfirmAction(book,scene,opening,choice,[],includeMenu:true) is {} saved)
                return new(scene.Chapter,scene.ViewpointId,actor,scene.ViewpointName ?? "Viewpoint",
                    choice.Label,saved.Turns[^1].Passage);
        return null;
    }

    // The usual walk uses one onward path per viewpoint. Extended analysis
    // also visits the alternatives after one local decision, or after a
    // verified prerequisite on the same route. No state is supplied by the editor.
    internal ThematicWalk WalkThemes(IReadOnlyCollection<ThematicSite> sites,int? chapter,CancellationToken token,
        bool expanded=false,CastIdentityReview? identities=null)
    {
        int visits=0,eligible=0,rejected=0,contexts=0,searches=0;
        var pairs=new List<ThematicComparison>();
        var parallels=new List<PlayedViewpoint>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var candidates=sites.Where(s=>!chapter.HasValue || s.Scene.Chapter==chapter).ToDictionary(s=>s.Scene.Id);
        var byRoute=candidates.Values.GroupBy(s=>(s.Scene.ViewpointId,s.Scene.HistoryScope));
        int limit=chapter.HasValue ? 8 : expanded ? 4096 : 1024;
        foreach (var route in byRoute.Take(chapter.HasValue ? 8 : 256))
        {
            token.ThrowIfCancellationRequested();
            var target=route.First().Scene;
            var state=Openings(target,token).FirstOrDefault();
            for (int step=0;state!=null && step<=ApproachLimit(book) && visits<4096 && pairs.Count<limit;step++)
            {
                token.ThrowIfCancellationRequested();
                var scene=book.FindScene(state.SceneId)!;
                if (scene.Ending || !SameRoute(scene,target) || !seen.Add(scene.Id) || scene.Chapter>chapter) break;
                var menu=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,state));
                if (candidates.ContainsKey(scene.Id)) Visit(scene,state,menu);
                var onward=Forward(book,scene,menu,null,chapter.HasValue ? target.Id : null);
                state=onward==null ? null : Play(book,state,onward);
            }
        }
        return new(visits,eligible,rejected,pairs) { Contexts=contexts,Viewpoints=parallels };

        void Visit(Scene scene,Reading state,IReadOnlyList<StoryAction> menu)
        {
            visits++;
            bool Authored(StoryAction action)=>Decision(action) &&
                scene.Actions.Any(b=>action.Id==b.Id && action.Label==b.Label);
            eligible+=menu.Count(Authored);
            var results=new HashSet<(string,string)>();
            var used=new HashSet<string>();
            var primary=Test(state,menu,null);
            if (!expanded || pairs.Count>=limit) return;
            if (primary.Length>0 && parallels.Count<2048)
            {
                var actor=identities?.ActorFor(scene.ViewpointId,scene.Chapter);
                if (Witness(scene,actor,state,primary) is {} view) parallels.Add(view);
            }
            foreach (var local in primary.Where(a=>a.To==null || a.To==scene.Id).Take(4))
            {
                token.ThrowIfCancellationRequested();
                if (pairs.Count>=limit || contexts>=2048) return;
                if (Play(book,state,local) is not {} next || next.SceneId!=scene.Id) continue;
                var current=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,next));
                if (!current.Any(a=>Authored(a) && !used.Contains(a.Id))) continue;
                contexts++;
                Test(next,current,local.Label);
            }
            foreach(var blocked in scene.Actions.Where(a=>Decision(a) && a.Requires.Count>0 && !used.Contains(a.Id)).Take(3))
            {
                if (searches++>=(chapter.HasValue ? 4 : 256) || contexts>=2048 || pairs.Count>=limit) break;
                foreach(var alternative in DecisionVisits(scene,blocked,token))
                {
                    var current=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,alternative));
                    if (!Offered(current,blocked)) continue;
                    contexts++;
                    var cause=alternative.Turns.LastOrDefault(t=>book.FindScene(t.FromSceneId)?.Actions
                        .Any(a=>a.Id==t.ActionId && a.Add.Any(blocked.Requires.Contains))==true);
                    Test(alternative,current,cause?.Label ?? "an earlier decision");
                    break;
                }
            }

            StoryAction[] Test(Reading before,IReadOnlyList<StoryAction> allowed,string? prior)
            {
                var choices=allowed.Where(a=>Authored(a) && VisibleLabel(book,scene,before,a,true) &&
                    StoryEngine.MatchAction(allowed,a.Label)==a.Id)
                    .DistinctBy(a=>a.Label,StringComparer.OrdinalIgnoreCase).Take(12).ToArray();
                foreach(var a in choices) used.Add(a.Id);
                var skip=allowed.FirstOrDefault(ReadingControls.Continue);
                if (choices.Length==0) return choices;
                var controls=skip!=null ? choices.Prepend(skip) : choices.AsEnumerable();
                int remaining=expanded ? 24 : 4;
                foreach (var control in controls)
                {
                    foreach (var action in choices)
                    {
                        if (remaining==0 || pairs.Count>=limit) return choices;
                        if (action.Id==control.Id || results.Contains((control.Id,action.Id)) ||
                            !results.Add((action.Id,control.Id))) continue;
                        token.ThrowIfCancellationRequested();
                        remaining--;
                        Effects observed=default;
                        var trial=Compare(book,before,action.Id,control.Id,token,observe:(left,right)=>
                        {
                            var impact=ObserveEffects(book,scene,left,right);
                            if (impact!=default && impact==ObserveEffects(book,scene,EditionPlaytest.Restore(left),EditionPlaytest.Restore(right)))
                                observed=impact;
                        },includeMenu:true);
                        if (trial.Status is "rejected" or "unavailable") { rejected++; continue; }
                        var later=trial.LaterSceneId is {} id ? book.FindScene(id)?.Actions
                            .FirstOrDefault(a=>a.Id==trial.LaterActionId)?.Label : null;
                        pairs.Add(new(scene,action.Label,control.Label,control==skip,trial,later,observed) {After=prior});
                    }
                    if (!expanded) break;
                }
                return choices;
            }
        }
    }
}
