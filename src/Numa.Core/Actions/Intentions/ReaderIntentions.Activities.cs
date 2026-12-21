namespace Numa.Core;

public static partial class ReaderIntentions
{
    internal static bool FitsActivity(StoryAction action,string text)
    {
        if (action.Timing?.Activity is not { } activity) return false;
        string name = StoryEngine.MatchText(activity);
        if (text == name || text == StoryEngine.MatchText(action.Label) ||
            text == name + " on " + StoryEngine.MatchText(action.Label)) return true;
        if (text == "work" && name == "working") return true;
        if (text == "cleaning" && StoryEngine.MatchText(action.Label).Split(' ')[0] is "clean" or "scrub" or "wipe" or "wash")
            return true;
        if (action.Timing.Work?.Resume.Select(StoryEngine.MatchText).Any(phrase =>
            phrase == text || phrase == "resume " + text || phrase == "finish " + text || phrase == "continue " + text) == true)
            return true;
        var words = text.Split(' ',2);
        if (words is not [var verb,var rest] || !verb.EndsWith("ing",StringComparison.Ordinal) || verb.Length <= 4) return false;
        var stem = verb[..^3];
        return action.Aliases.Append(action.Label).Any(a =>
        {
            var label = StoryEngine.MatchText(a).Split(' ',2);
            if (label.Length != 2 || (label[0] != stem && label[0] + label[0][^1] != stem && label[0] != stem + "e")) return false;
            return label[1] == rest || label[1].EndsWith(" " + rest,StringComparison.Ordinal) ||
                rest.StartsWith("the ",StringComparison.Ordinal) && label[1].EndsWith(" " + rest[4..],StringComparison.Ordinal);
        });
    }

    private static (StoryAction Action,Reading State)? ActivityControl(BookEdition book,Scene scene,Reading state,
        string request,IReadOnlyList<StoryAction> pool)
    {
        if (book.FormatVersion >= 21 && request.Contains(" for ",StringComparison.OrdinalIgnoreCase) &&
            !request.EndsWith('?') && RequestedWork(request) is { } span)
        {
            if (span.Minutes > int.MaxValue-state.Minute)
                throw new InvalidOperationException("The duration exceeds the story clock.");
            var matches=pool.Where(a => FitsActivity(a,span.Activity)).Take(2).ToArray();
            if (matches is [var activity])
            {
                var until=new WatchCondition("deadline",Deadline:state.Minute+span.Minutes);
                return (activity,StoryEngine.ApplyResolved(book,state,activity,until:until));
            }
            if (matches.Length > 1)
                throw new ClarificationNeeded(matches.Select(a => $"{a.Label} for {span.Minutes} minutes").ToArray(),
                    "Which activity?");
        }
        if (book.FormatVersion < 20 || state.Directives.Count == 0 || request.EndsWith('?')) return null;
        var words = StoryEngine.MatchText(request);
        bool abandon = words.StartsWith("abandon ",StringComparison.Ordinal) || words.StartsWith("cancel work",StringComparison.Ordinal);
        if (!abandon && words != "resume" && !words.StartsWith("resume ",StringComparison.Ordinal) &&
            !words.StartsWith("continue ",StringComparison.Ordinal) && !words.StartsWith("finish ",StringComparison.Ordinal))
            return null;
        var target = words == "resume" ? "" : words[(words.IndexOf(' ') + 1)..];
        if (target.Contains(" until ",StringComparison.Ordinal) || target.Contains(" before ",StringComparison.Ordinal)) return null;
        var open = ActivityProgress.Current(scene,state).Where(d => d.Job?.Completed == false).ToArray();
        bool any = target is "" or "what i was doing" or "where i left off" or "the job" or "the work";
        var choices = open.Where(d => any ||
            scene.Actions.Find(a => a.Id == d.Job!.ActionId) is { } action && FitsActivity(action,target)).Take(4).ToArray();
        if (choices.Length == 0) return null;
        if (choices.Length > 1)
            throw new ClarificationNeeded(choices.Select(d => (abandon ? "Abandon " : "Resume ") + d.Text).ToArray(),
                "Which unfinished activity?");
        var prior = choices[0];
        var job = prior.Job!;
        if (abandon)
        {
            var stop = new StoryAction
            {
                Id="reader:instruction", Label="Abandon the unfinished activity", Passage="The unfinished activity was set aside.",
                IsReaderControl=true, Directive=prior with { Kind="abandon", Job=job with { Abandoned=true }, Revision=state.Revision+1 }
            };
            return (stop,StoryEngine.ApplyResolved(book,state,stop));
        }
        if (pool.FirstOrDefault(a => a.Id == job.ActionId) is not { } next)
            throw new InvalidOperationException("The remaining work requires the original conditions and resources.");
        return (next,StoryEngine.Apply(book,state,next.Id));
    }

    internal static (string Activity,int Minutes)? RequestedWork(string request)
    {
        var text=StoryEngine.MatchText(request);
        int split=text.LastIndexOf(" for ",StringComparison.Ordinal);
        if (split<=0 || text[(split+5)..].Split(' ') is not [var amount,"minute" or "minutes"] ||
            !int.TryParse(amount,out int minutes) || minutes is <1 or >1440) return null;
        var task=text[..split];
        return (task.StartsWith("work on ",StringComparison.Ordinal) ? task[8..] : task,minutes);
    }
}
