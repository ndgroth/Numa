using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class ReaderIntentions
{
    private static int ClockMinute(BookEdition book,string time)
    {
        int day = book.Calendar?.MinutesPerDay ?? 1440;
        var parts = time.Split(':');
        return time.ToLowerInvariant() switch
        {
            "noon" or "midi" => day / 2, "midnight" or "minuit" => 0,
            _ when parts.Length == 2 && int.TryParse(parts[0],out int hours) &&
                int.TryParse(parts[1],out int minutes) && minutes is >=0 and <60 => hours * 60 + minutes,
            _ => -1
        };
    }

    internal static int Deadline(BookEdition book,Reading state,string time) =>
        Deadline(book,state,ClockMinute(book,time));

    private static int Deadline(BookEdition book,Reading state,int when,int offset = 0)
    {
        int day = book.Calendar?.MinutesPerDay ?? 1440;
        // Validate the named hour before applying "quarter to". Midnight
        // points back to the end of the story day, including on custom clocks.
        if (when < 0 || when >= day || Math.Abs(offset) >= day)
            throw new InvalidOperationException("Choose a time within the story day.");
        when = (int)(((long)when + day + offset) % day);
        long deadline = state.Minute - state.Minute % day + (long)when;
        if (deadline <= state.Minute) deadline += day;
        if (deadline > int.MaxValue) throw new InvalidOperationException("That deadline exceeds the story clock.");
        return (int)deadline;
    }

    private static IEnumerable<WatchCondition> Signals(WatchCondition watch)
    {
        yield return watch;
        foreach (var other in watch.Alternatives ?? [])
            yield return other with { SinceRevision=watch.SinceRevision, Deadline=watch.Deadline };
    }

    private static WatchCondition? ParseConditions(BookEdition book,Scene scene,Reading state,string target)
    {
        if (book.FormatVersion < 20) return ParseCondition(book,scene,state,target);
        foreach (var suffix in new[] { " whichever happens first", " whichever comes first", " whichever is first" })
            if (target.EndsWith(suffix,StringComparison.Ordinal)) target=target[..^suffix.Length];
        var clauses = target.Split(" or ",StringSplitOptions.TrimEntries);
        if (clauses is [var one]) return ParseCondition(book,scene,state,one);
        if (clauses.Length > 4) throw new InvalidOperationException("Choose up to four stopping conditions.");
        var conditions = clauses.Select(c => ParseCondition(book,scene,state,c) ??
            throw new InvalidOperationException("Each alternative must identify an observable condition.")).Distinct().ToArray();
        return conditions[0] with { Alternatives=conditions.Skip(1).ToArray() };
    }

    private static void CheckUnread(Scene scene,Reading state,IReadOnlyList<StoryAction> pool,WatchCondition watch)
    {
        foreach (var condition in Signals(watch).Where(c => c.Kind == "reply"))
        {
            var waiting = state.SocialHistory.AsEnumerable().Reverse().Where(c => c.Message != null)
                .Select(c => c.Message!).DistinctBy(m => m.Id).FirstOrDefault(m => m.IsReply &&
                    m.Recipient == scene.ViewpointId && m.RecipientStatus == "delivered" &&
                    (condition.Subject == null || m.Sender == condition.Subject));
            if (waiting == null) continue;
            if (pool.FirstOrDefault(a => a.Message?.Id == waiting.Id && a.Message.Kind == "read") is { } read)
                throw new ClarificationNeeded([read.Label],"A reply has already arrived. Open it?");
            throw new InvalidOperationException("A reply has already arrived.");
        }
    }

    private static (StoryAction Action,Reading State) WorkUntil(BookEdition book,Scene scene,Reading state,
        IReadOnlyList<StoryAction> pool,string activity,WatchCondition condition,string input,bool mustFinish=false)
    {
        var candidates = pool.Where(a => a.Timing?.Activity != null &&
            (book.FormatVersion >= 20 ? FitsActivity(a,activity) : StoryEngine.MatchText(a.Timing.Activity) == activity))
            .Take(4).ToArray();
        if (candidates.Length == 0)
            throw new InvalidOperationException("There is no matching interruptible activity here.");
        if (candidates.Length > 1)
        {
            int join = input.IndexOf(mustFinish ? " before " : " until ",StringComparison.OrdinalIgnoreCase);
            var alternatives = candidates.Select(a => (mustFinish ? "Finish " : "Keep ") + a.Label + input[join..])
                .Where(line => line.Length <= 400).ToArray();
            if (alternatives.Length != candidates.Length)
                throw new InvalidOperationException("Name one activity and its stop condition.");
            throw new ClarificationNeeded(alternatives,"Which activity?");
        }
        var job = candidates[0];
        if (mustFinish && state.Minute + (long)job.Minutes >= condition.Deadline)
            throw new InvalidOperationException("There is too little time left to finish before that deadline.");
        var worked = StoryEngine.ApplyResolved(book,state,job,until:condition);
        return (job,FinishWatch(book,scene,state,worked,condition));
    }

    [GeneratedRegex(@"^wait (?:for )?(?<span>[\w -]+ (?:minutes?|hours?|min)),? (?:unless|but stop if) (?<condition>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex WaitUnless();

    [GeneratedRegex(@"^finish (?<activity>.+?) before (?<time>noon|midnight|\d{1,2}:\d\d)(?:,? (?:unless|but stop if) (?<condition>.+))?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex FinishBefore();

    private static (StoryAction Action,Reading State)? AdditionalWatch(BookEdition book,Scene scene,Reading state,
        string input,IReadOnlyList<StoryAction> pool)
    {
        if (WaitUnless().Match(input) is { Success:true } unless)
            return WatchRequest(book,scene,state,$"Wait until {unless.Groups["condition"].Value}, up to {unless.Groups["span"].Value}",pool);
        if (FinishBefore().Match(input) is { Success:true } finish)
        {
            var target = finish.Groups["condition"].Value;
            var condition = (target.Length == 0 ? new WatchCondition("deadline") :
                ParseConditions(book,scene,state,StoryEngine.MatchText(target)) ??
                throw new InvalidOperationException("Choose an observable stopping condition."))
                with { Deadline=Deadline(book,state,finish.Groups["time"].Value) };
            CheckUnread(scene,state,pool,condition);
            return WorkUntil(book,scene,state,pool,StoryEngine.MatchText(finish.Groups["activity"].Value),condition,input,true);
        }
        return ConditionalPlan(book,scene,state,input,pool);
    }

    // Only weather the observer actually perceives can stop time. A forecast,
    // someone else's memory or discussion of a storm cannot trigger this.
    internal static bool WeatherChange(string text) => StoryEngine.MatchText(text) is
        "the weather gets worse" or "the weather worsens" or "the storm breaks" or "a storm breaks" or
        "a storm starts" or "the rain starts" or "it starts raining" or "it begins to rain" or
        "rain begins" or "rain starts" or "the rain gets heavier" or "the wind rises" or "the wind picks up" or
        "thunder rolls" or "thunder sounds" or "snow begins to fall";

    private static bool Worse(BookEdition book,Scene scene,Reading before,Reading after)
    {
        static int Severity(EnvironmentCondition? condition) => condition?.Kind switch
        {
            "storm" => 2, "rain" or "wind" or "snow" or "fog" => 1, _ => 0
        };
        if (after.SceneId != scene.Id || before.SceneId != scene.Id) return false;
        if (after.Turns[^1].ActionId == StoryEnvironment.ActionId &&
            Severity(after.Environment) > Severity(StoryEnvironment.At(after,before.Revision))) return true;
        return StoryTime.NextWeatherChange(book,scene,before) <= after.Minute ||
            after.CharacterMemories.Skip(before.CharacterMemories.Count).Any(m => m.CharacterId == scene.ViewpointId &&
                m.SceneId == scene.Id && m.Kind == "event-observation" && WeatherChange(m.Item));
    }
}
