namespace Numa.Core;

// Project the eligible action. Running a candidate turn here would expose
// unwitnessed events and unchosen outcomes.
internal sealed record ChoiceTiming(StoryAction Action, int Minutes, int Finish, string? Calendar,
    bool Resuming, bool Travelling, int? Stop)
{
    internal IReadOnlyList<string> Notices { get; init; } = [];
    internal string? Caution { get; init; }

    internal string Estimate => Minutes == 0 ? "No story time passes" :
        (Resuming ? $"{Minutes} min remaining" : Travelling ? $"{Minutes} min of travel" : $"{Minutes} min") +
        (Calendar == null ? "" : $" · estimated finish {Calendar}") +
        (Stop is int at ? $" · next scheduled pause in {at} min" :
            Action.Timing == null ? "" : " · may be interrupted");

    internal static ChoiceTiming? For(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        int minutes = WorldRules.Duration(scene,action);
        if (state.BookId != book.Id || state.Edition != book.Edition || state.SceneId != scene.Id ||
            minutes < 0 || minutes > int.MaxValue - state.Minute || ReadingControls.Utility(action) ||
            !PassageSafety.Allows(book,scene,state,action.Label)) return null;
        int finish = state.Minute + minutes;
        bool resuming = action.Timing?.Activity != null &&
            ActivityProgress.Latest(state,scene.ViewpointId,scene.Id,action.Id) is
                { Abandoned:false, Completed:false, MinutesWorked:>0 };
        bool travel = action.To != null && scene.World?.Routes.Any(r => r.ActionId == action.Id) == true;
        int? stop = null;
        if (minutes > 0 && action.Timing != null && ReaderIntentions.Available(scene,state))
        {
            int interval = StoryTime.WaitDuration(book,scene,state,minutes,StoryEvents.InTransit(book,scene,action.To));
            if (interval < minutes) stop = interval;
        }
        string? calendar = minutes > 0 && book.Calendar != null ? StoryTime.CalendarTime(book.Calendar,finish) : null;
        if (calendar != null && !PassageSafety.Allows(book,scene,state,calendar)) calendar = null;
        return new(action,minutes,finish,calendar,resuming,travel,stop);
    }
}

// Reuse the same observed schedule for every decision in a menu or question.
// Describe the full duration separately from the next interruption.
internal sealed class ChoiceSchedule(BookEdition book, Scene scene, Reading state)
{
    private readonly (int? Deadline,string Task,int? Opens)[] duties = state.SocialHistory.Count == 0 ? [] :
        ReadingReview.Duties(book,scene,state).ToArray();

    internal int? NextDeadline => duties.Where(d => d.Deadline >= state.Minute).Min(d => d.Deadline);

    internal ChoiceTiming? Inspect(StoryAction action)
    {
        var timing = ChoiceTiming.For(book,scene,state,action);
        if (timing == null || !ReaderIntentions.Available(scene,state)) return timing;
        var notes = new List<string>();
        string? caution = null;
        if (NextDeadline is int due)
        {
            int margin = due - timing.Finish;
            if (margin <= 0) caution = margin < 0 ? "Past deadline" : "Due at finish";
            notes.Add(margin < 0 ? $"Full duration ends {-margin} min past your next deadline." :
                margin == 0 ? "Your next deadline falls at the estimated finish." :
                $"Afterward you would have {margin} min before your next deadline.");
        }
        var opens = duties.Where(d => d.Opens > state.Minute && d.Opens <= timing.Finish &&
            !(d.Opens > d.Deadline)).Min(d => d.Opens);
        if (opens != null)
            notes.Add($"An assigned task opens in {opens - state.Minute} min.");
        foreach (var (note,warning) in OpportunityWindows.Consequences(book,scene,state,timing).Take(3))
        {
            notes.Add(note);
            caution ??= warning;
        }
        return timing with { Notices = notes, Caution = caution };
    }
}
