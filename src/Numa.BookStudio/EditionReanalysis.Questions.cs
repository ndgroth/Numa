using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class EditionReanalysis
{
    private readonly Dictionary<string,string> sceneFiles=new(StringComparer.Ordinal);
    private object? reasoningReview;
    private sealed record PlayableQuestion(string Kind,string Question,string AnswerSha256,
        string? ActionId,string? OtherActionId,Citation Source);
    private sealed record ReviewRoute(int Chapter,string Scene,string Viewpoint,string? Scenario,
        string[] Actions,IReadOnlyList<PlayableQuestion> Questions);

    // Cover a first route to each scene before the separate review of
    // alternative histories. Every question has an executable path.
    internal void CheckQuestions(StoryPackage edition,CancellationToken token)
    {
        const int budget=4096, depth=512;
        var book=edition.Book;
        var queue=new Queue<Reading>();
        var reached=new HashSet<string>();
        var routes=new List<ReviewRoute>();
        int commands=0;
        void Enter(Reading run)
        {
            if (reached.Add(run.SceneId)) queue.Enqueue(run);
        }
        Enter(edition.StartReading());
        foreach (var scenario in book.Scenarios.Take(256))
        {
            token.ThrowIfCancellationRequested();
            if (!reached.Contains(scenario.Scene) && book.FindScene(scenario.Scene) is { } start && Playable(start))
                Enter(edition.StartReading(scenario.Id));
        }
        while (commands<budget && queue.TryDequeue(out var state))
        {
            token.ThrowIfCancellationRequested();
            var scene=book.FindScene(state.SceneId)!;
            if (!Playable(scene)) continue;
            var options=StoryEngine.Available(book,state);
            var proposed=new List<PlayableQuestion>();
            foreach (var prompt in ReasoningQuestions.Suggestions(book,state))
            {
                if (commands>=budget) break;
                if (StoryEngine.MatchAction(options,prompt.Question)!=null ||
                    StoryEngine.NamesPreparedAction(book,state,prompt.Question)) continue;
                commands++;
                if (ReasoningQuestions.Ask(book,state,prompt.Question,options) is not { } read ||
                    read.Action.Passage!=prompt.Answer || read.State.SceneId!=scene.Id ||
                    read.State.Minute!=state.Minute) continue;
                var citation=new Citation(sceneFiles[scene.Id],scene.Id,"passage",null,prompt.Offset,
                    prompt.Excerpt.Length,Digest(prompt.Excerpt),prompt.Kind,"proposal",prompt.Question);
                proposed.Add(new(prompt.Kind,prompt.Question,Digest(prompt.Answer),prompt.ActionId,prompt.OtherActionId,citation));
            }
            if (proposed.Count!=0)
                routes.Add(new(scene.Chapter,scene.Id,scene.ViewpointId,state.ScenarioId,
                    state.Turns.Select(t=>t.ActionId).ToArray(),proposed));
            if (state.Revision>=depth) continue;
            var forward=options.Where(a=>a.To!=null && a.To!=scene.Id &&
                scene.Actions.Any(x=>x.Id==a.Id) && !reached.Contains(a.To)).DistinctBy(a=>a.To).ToArray();
            foreach (var choice in forward)
            {
                if (commands>=budget) break;
                token.ThrowIfCancellationRequested();
                commands++;
                Enter(StoryEngine.Apply(book,state,choice.Id));
            }
            if (forward.Length!=0 || !scene.Actions.Any(a=>a.To!=null && !reached.Contains(a.To))) continue;
            foreach (var choice in options.Where(a=>a.To==null && a.Add.Count>0 && !a.IsReaderControl).Take(4))
            {
                if (commands+2>budget) break;
                commands++;
                var after=StoryEngine.Apply(book,state,choice.Id);
                var onward=StoryEngine.Available(book,after).FirstOrDefault(a=>a.To!=null && !reached.Contains(a.To));
                if (onward==null) continue;
                commands++;
                Enter(StoryEngine.Apply(book,after,onward.Id));
            }
        }
        var questions=routes.SelectMany(r=>r.Questions).ToArray();
        reasoningReview=new
        {
            commands, budget, depth, scannedScenes=sceneFiles.Count, reachedScenes=reached.Count,
            scannedChapters=book.Scenes.Select(s=>s.Chapter).Distinct().Count(),
            proposedChapters=routes.Select(r=>r.Chapter).Distinct().Count(),
            chaptersWithoutProposals=book.Scenes.Select(s=>s.Chapter).Distinct().Except(routes.Select(r=>r.Chapter)).Order().ToArray(),
            kinds=questions.CountBy(p=>p.Kind).ToDictionary(),questions=questions.Length,
            routes=routes.OrderBy(r=>r.Chapter).ThenBy(r=>r.Scene,StringComparer.Ordinal).ToArray()
        };
    }
}
