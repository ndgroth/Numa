using Numa.Core;

namespace Numa.BookStudio;

public static partial class EditionCompiler
{
    private sealed record ThreadScene(AdaptedScene Episode, Scene Scene, bool CompleteChapter);

    private static void BindThreads(BookEdition book, StudioDraft draft)
    {
        if (draft.Threads.Count == 0) return;
        var playable = book.Scenes.ToDictionary(s=>s.Id);
        var routes = draft.Scenes.GroupBy(s=>s.Viewpoint).ToDictionary(group=>group.Key,group=>
            group.OrderBy(s=>s.Order).Select((s,index)=>(s,scene:playable.GetValueOrDefault($"role.{s.Viewpoint}.{index+1}")))
                .Where(x=>x.scene is not null).Select(x=>new ThreadScene(x.s,x.scene!,
                    draft.IncludesCompleteSource && x.s.Viewpoint==FullBookCompiler.BaselineId)).ToArray());
        var byChapter = routes.Values.SelectMany(route=>route).ToLookup(s=>s.Episode.Chapter);
        foreach (var thread in draft.Threads)
        {
            var arc = new StoryArc { Id="thread-"+thread.Id, Title=thread.Title, Kind=thread.Kind };
            foreach (var stage in thread.Beats)
            {
                var scenes=byChapter[stage.Chapter].Where(s=>AtStage(s,stage)).Select(s=>s.Scene.Id).ToList();
                if (scenes.Count>0) arc.Beats.Add(new StoryBeat { Id=$"{arc.Id}.{arc.Beats.Count+1}",Title=stage.Description,Scenes=scenes,
                    Evidence=stage.Evidence.ParagraphId });
            }
            if (arc.Beats.Count == 0) continue;
            // A whole-thread title can reveal the ending. It stays in the editorial
            // arc; only choices grounded at the current stage enter the reader's menu.
            book.Arcs.Add(arc);
            if (thread.Connection is not { } link || StudioStoryThreads.ConnectionBounds(thread) is not { } endpoints) continue;
            var start=thread.Beats[endpoints.From];
            var end=thread.Beats[endpoints.To];
            var actor=string.IsNullOrWhiteSpace(link.Participant) ? null : StudioSource.Key(link.Participant);
            var matches=draft.Cast.Where(c=>actor!=null && c.Aliases.Append(c.Name).Select(StudioSource.Key).Contains(actor)).Take(2).ToArray();
            foreach (var (role,route) in routes)
            {
                if(role!=FullBookCompiler.BaselineId && (matches.Length!=1 || role!=matches[0].Id)) continue;
                var open=route.FirstOrDefault(s=>s.Episode.Chapter==start.Chapter && AtStage(s,start));
                if (open is null) continue;
                var later=route.FirstOrDefault(s=>s.Episode.Order>=open.Episode.Order && s.Episode.Chapter==end.Chapter && AtStage(s,end));
                if (later is null) continue;
                if (!AvailableHere(open,link.OpeningHandoff) || !AvailableHere(later,link.FollowupHandoff)) continue;
                var id=$"{arc.Id}.{role}";
                var observed=id+".observed";
                var used=id+".recalled";
                var other=link.Alternative;
                var alternative=id+".alternative";
                var resolved=id+".resolved";
                book.Facts.Add(PrivateFact(observed,"knowledge",link.Opening.Passage,role));
                book.Facts.Add(PrivateFact(used,"knowledge",link.Followup.Passage,role));
                open.Scene.Actions.Add(new StoryAction { Id=id+".notice",Label=link.Opening.Label,Aliases=link.Opening.Aliases,
                    Passage=link.Opening.Passage,Forbids=other is null ? [observed] : [observed,alternative],
                    Add=[observed], Handoff=link.OpeningHandoff?.ForAction(), Topic=arc.Id });
                later.Scene.Actions.Add(new StoryAction { Id=id+".recall",Label=link.Followup.Label,Aliases=link.Followup.Aliases,
                    Passage=link.Followup.Passage,Requires=[observed],Forbids=[used],Add=[used], Handoff=link.FollowupHandoff?.ForAction(), Topic=arc.Id });
                if (other is null) continue;
                book.Facts.Add(PrivateFact(alternative,"knowledge",other.Opening.Passage,role));
                book.Facts.Add(PrivateFact(resolved,"knowledge",other.Followup.Passage,role));
                open.Scene.Actions.Add(new StoryAction { Id=id+".choose",Label=other.Opening.Label,Aliases=other.Opening.Aliases,
                    Passage=other.Opening.Passage,Forbids=[observed,alternative],Add=[alternative],Topic=arc.Id });
                later.Scene.Actions.Add(new StoryAction { Id=id+".respond",Label=other.Followup.Label,Aliases=other.Followup.Aliases,
                    Passage=other.Followup.Passage,Requires=[alternative],Forbids=[resolved],Add=[resolved],Topic=arc.Id });
            }
        }
    }

    private static bool AvailableHere(ThreadScene point,CitedHandoff? handoff) => handoff is null ||
        point.CompleteChapter || new[]{handoff.Transfer.FromId,handoff.Transfer.ToId}.All(id =>
            id == point.Episode.Viewpoint || point.Episode.Present.Contains(id));

    private static bool AtStage(ThreadScene scene, ThreadBeat beat) =>
        scene.CompleteChapter ||
        scene.Episode.Evidence.Any(e=>e.ParagraphId==beat.Evidence.ParagraphId &&
            e.Quote.Contains(beat.Evidence.Quote,StringComparison.Ordinal));
}
