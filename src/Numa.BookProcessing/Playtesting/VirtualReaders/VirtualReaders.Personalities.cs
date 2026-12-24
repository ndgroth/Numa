using Numa.Core;

namespace Numa.BookStudio;

public sealed record ReaderTrial(string Style, int Turns, int Decisions, int Preferred, int Rejections,
    string Result, string? Failure);

public static partial class VirtualReaders
{
    private enum Approach { Curious, Cautious, Rebellious, Manipulative, Cooperative, Impatient, Unpredictable }
    private const int TrialBudget = 12;

    // These trials use the same commands and rejection checks as the offline
    // player. Replaying a path verifies the receipts before retaining only totals.
    internal static async Task<IReadOnlyList<ReaderTrial>> TryApproachesAsync(StoryPackage package, CancellationToken token,
        Action<VirtualPath>? inspect = null)
    {
        var edition = Edition(package);
        var plan = new Planner(edition);
        var trials = new List<ReaderTrial>();
        var scenes = package.Book.Scenes.Where(s => !s.Ending && !PovChoices.IsPicker(package.Book,s))
            .GroupBy(s => s.ViewpointId).ToDictionary(g => g.Key,
                g => g.SelectMany(s => s.Actions).Where(RouteReview.IsSceneChoice).Take(256).ToArray());
        var entries = package.Book.Scenarios.Take(256).ToArray();
        foreach (var style in Enum.GetValues<Approach>())
        {
            token.ThrowIfCancellationRequested();
            var scenario = entries.OrderByDescending(s =>
            {
                var scene = plan.Scenes[s.Scene];
                if (!scenes.TryGetValue(scene.ViewpointId,out var options)) return -1;
                return options.Index().Count(x => Preference(style,x.Item,x.Index)>0);
            }).FirstOrDefault();
            var run = new Run(edition,plan,scenario?.Id,style.ToString()) { Probed=true };
            run.Open(package);
            var visits = new HashSet<(string Scene,string Action)>();
            int decisions=0, preferred=0, rejections=0;
            var random = new Random(701);
            while (!run.Finished && run.Steps.Count<TrialBudget)
            {
                token.ThrowIfCancellationRequested();
                var scene = run.Scene;
                var options = run.Options.Where(a => !ReadingControls.Utility(a) &&
                    !visits.Contains((scene.Id,a.Id))).Take(32).Select((a,i) =>
                    (Action:a,Command:plan.Command(run,a),Score:Preference(style,a,i))).Where(x => x.Command!=null).ToArray();
                if (options.Length == 0)
                {
                    if (plan.Onward(run) is not {} step ||
                        run.Steps.Any(s=>s.SceneId==step.SceneId && s.Input==step.Input)) break;
                    await run.ExecuteAsync(step,token);
                    continue;
                }
                if (options.Length > 1) decisions++;
                var choice = style==Approach.Unpredictable ? options[random.Next(options.Length)]
                    : options.OrderByDescending(x => x.Score).First();
                if (choice.Score > 0) preferred++;
                visits.Add((scene.Id,choice.Action.Id));
                await run.ExecuteAsync(choice.Command!,token);
                if (run.Finished || run.Steps.Count >= TrialBudget || scene.Id != run.Scene.Id ||
                    run.Options.Any(a => a.Id == choice.Action.Id) || !scene.Actions.Any(a => a.Id == choice.Action.Id))
                    continue;
                // Try an ordinary repeated submission after a one-use action
                // closes. An accepted mutation or any side effect is a failure.
                await run.ExecuteAsync(new(scene.Id,"reject-choice",choice.Action.Id),token);
                rejections++;
            }
            var trace = run.Report(TrialBudget);
            inspect?.Invoke(trace);
            string? failure = trace.Failure?.Code;
            if (trace.Steps.Count > 0 && failure == null)
            {
                var replay = await ReplayStepsAsync(package,edition,plan,trace,token);
                if (FirstReplayDifference(trace,replay) != null) failure = "replay";
            }
            trials.Add(new(style.ToString(),run.Steps.Count-rejections,decisions,preferred,rejections,
                failure!=null ? "failed" : run.Steps.Count==0 ? "unreached" : run.Scene.Ending ? "ending" :
                run.Steps.Count >= TrialBudget ? "budget" : "stopped",failure));
        }
        return trials;
    }

    private static int Preference(Approach style, StoryAction action, int index) => style switch
    {
        Approach.Curious => (action.Inspection!=null ? 6 : 0) + (action.To==null ? 2 : 0) + (action.Add.Count>0 ? 1 : 0),
        Approach.Cautious => (action.Quiet ? 3 : 0) + (action.Remove.Count==0 && action.Exchange==null &&
            action.Handoff==null && action.SituationChanges.Count==0 && action.Account==null ? 2 : 0),
        Approach.Rebellious => (index>0 ? 2 : 0) + (action.Forbids.Count>0 || action.Remove.Count>0 ? 3 : 0),
        Approach.Manipulative => (action.Account?.Basis=="cover" ? 6 : 0) +
            (action.Discretion!=null || action.DisclosureRequires!=null ? 4 : 0) + (action.Message!=null ? 2 : 0),
        Approach.Cooperative => (action.Team!=null || action.Handoff!=null ? 5 : 0) +
            (action.EmotionalEffect!=null || action.IsEmotionalFollowup || action.Exchange!=null ? 2 : 0),
        Approach.Impatient => (action.To!=null ? 100 : 0) - Math.Min(99,action.Minutes),
        _ => 0
    };
}
