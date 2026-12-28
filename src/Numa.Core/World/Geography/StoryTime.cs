namespace Numa.Core;

// The underlying clock is monotonic. A recollection has a narrative date and
// no elapsed time. The length of a day and year belongs to the edition.
public sealed record StoryCalendar
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<DailySchedule>? Schedules { get; init; }
    public int FirstYear { get; init; } = 1;
    public int DaysPerYear { get; init; } = 365;
    public int MinutesPerDay { get; init; } = 1440;
    public IReadOnlyList<StorySeason> Seasons { get; init; } = [];
    public IReadOnlyList<StoryAge> Ages { get; init; } = [];
    public IReadOnlyList<ClockRoutine> Routines { get; init; } = [];
    public IReadOnlyList<TimePassage> Passages { get; init; } = [];
    public IReadOnlyList<SharedMoment> Moments { get; init; } = [];
    public IReadOnlyList<DirectorCue> Cues { get; init; } = [];
}

public sealed record StorySeason(int FirstDay,string Name);
public sealed record StoryAge(string ActorId,int BirthYear,int BirthDay,string SceneId,string Evidence);
public sealed record ClockRoutine(string Id,string SceneId,int FirstMinute,int Interval,string Text,string Evidence,
    string? Sense = null,bool Interrupt = false);
public sealed record TimePassage(string SceneId,string Label,string Passage,int Minutes,string Evidence,string? RecallSceneId = null);
public sealed record SharedMoment(IReadOnlyList<string> Scenes);
public sealed record DirectorCue(string SceneId,string Label,string Passage,string Evidence,string Response,string Outcome);
public sealed record ClockEntry(int Revision,string ActorId,string SceneId,string Key,int Minute,int Count,string Text,bool Interrupted)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public OpportunityChange? Opportunity { get; init; }
}

public static class StoryTime
{
    internal static void Validate(BookEdition book)
    {
        if (book.Calendar is not { } calendar) return;
        if (book.FormatVersion < 12 || calendar.FirstYear is < -1000000 or > 1000000 ||
            calendar.DaysPerYear is < 1 or > 10000 || calendar.MinutesPerDay is < 1 or > 100000 ||
            calendar.Seasons is not { Count: <= 48 } || calendar.Ages is not { Count: <= 500 } ||
            calendar.Routines is not { Count: <= 512 } || calendar.Passages is not { Count: <= 500 } ||
            calendar.Moments is not { Count: <= 500 } || calendar.Cues is not { Count: <= 256 })
            throw Invalid();
        bool Day(int day) => day >= 1 && day <= calendar.DaysPerYear;
        static bool Text(string? text,int max) => !string.IsNullOrWhiteSpace(text) && text.Length <= max &&
            text == text.Trim() && !text.Any(char.IsControl) && text.Any(char.IsLetterOrDigit);
        Scene At(string id) => id != null && book.FindScene(id) is { Ending:false, Interventions.Count:0 } scene &&
            scene.Id != "choose-viewpoint" && scene.ViewpointId != "source-narrator" ? scene : throw Invalid();
        void Cite(string id,string quote)
        {
            if (!Text(quote,300) || !At(id).Passage.Contains(quote,StringComparison.Ordinal)) throw Invalid();
        }
        var commands = new HashSet<(string,string)>();
        void Command(string id,string label)
        {
            if (!Text(label,120) || !commands.Add((id,StoryEngine.MatchText(label))) ||
                At(id).Actions.Any(a => a.Aliases.Append(a.Label).Append(a.Id)
                    .Any(alias => StoryEngine.MatchText(alias) == StoryEngine.MatchText(label)))) throw Invalid();
        }
        int previous = 0;
        foreach (var season in calendar.Seasons)
        {
            if (season == null || !Day(season.FirstDay) || season.FirstDay <= previous || !Text(season.Name,60)) throw Invalid();
            previous = season.FirstDay;
        }
        var ages = new HashSet<string>();
        foreach (var age in calendar.Ages)
        {
            if (age == null || !ages.Add(age.ActorId) || age.ActorId != At(age.SceneId).ViewpointId ||
                age.BirthYear < -2000000 || age.BirthYear > calendar.FirstYear || !Day(age.BirthDay)) throw Invalid();
            Cite(age.SceneId,age.Evidence);
        }
        var routines = new HashSet<(string,string)>();
        foreach (var routine in calendar.Routines)
        {
            if (routine == null || !routines.Add((routine.SceneId,routine.Id)) || routine.FirstMinute < 0 ||
                routine.Interval < 0 || !Text(routine.Text,360) || !Text(routine.Id,80) ||
                routine.Sense != null && !Text(routine.Sense,40)) throw Invalid();
            Cite(routine.SceneId,routine.Evidence);
        }
        foreach (var passage in calendar.Passages)
        {
            if (passage == null || !Text(passage.Passage,600) || passage.Minutes is < 0 or > 500000000 ||
                (passage.Minutes == 0) != (passage.RecallSceneId != null) ||
                passage.RecallSceneId != null && At(passage.RecallSceneId).ViewpointId != At(passage.SceneId).ViewpointId)
                throw Invalid();
            Cite(passage.RecallSceneId ?? passage.SceneId,passage.Evidence);
            Command(passage.SceneId,passage.Label);
        }
        var grouped = new HashSet<string>();
        foreach (var group in calendar.Moments)
        {
            if (group?.Scenes is not { Count: >= 2 and <= 12 } || !group.Scenes.All(grouped.Add)) throw Invalid();
            var scenes = group.Scenes.Select(At).ToArray();
            if (scenes[0].PlaceId == null || scenes.Any(s => s.PlaceId != scenes[0].PlaceId ||
                s.HistoryScope != scenes[0].HistoryScope ||
                s.Chapter != scenes[0].Chapter || !Text(s.ViewpointName,100)) ||
                scenes.DistinctBy(s => s.ViewpointId).Count() != scenes.Length) throw Invalid();
        }
        foreach (var cue in calendar.Cues)
        {
            if (cue == null || !Text(cue.Passage,600) || !Text(cue.Outcome,600)) throw Invalid();
            Cite(cue.SceneId,cue.Evidence);
            Command(cue.SceneId,cue.Label);
            Command(cue.SceneId,cue.Response);
        }
        static BookValidationException Invalid() =>
            new("A format 12 calendar needs bounded times, distinct actions, shared locations and exact local evidence.");
    }

    public static IEnumerable<string> Visible(BookEdition book,Scene scene,Reading state)
    {
        if (book.FormatVersion >= 20 && scene.Id == state.SceneId)
            foreach (var progress in ActivityProgress.Current(scene,state).Where(d => d.Job?.Completed == false).Take(4))
                yield return ActivityProgress.Describe(book,scene,state,progress);
        foreach (var status in OpportunityWindows.Visible(book, scene, state)) yield return status;
        if (NextDecision(book,scene,state,out var task) is int pending)
        {
            var detail = task != null && PassageSafety.Allows(book,scene,state,task) ? $" · {task}" : "";
            yield return StoryEnvironment.French(book) ? $"Prochaine décision · minute {pending}" :
                $"Next decision · minute {pending}{detail}";
        }
        if (book.Calendar is not { } calendar || scene.Id != state.SceneId) yield break;
        int day = state.Minute / calendar.MinutesPerDay;
        int yearDay = day % calendar.DaysPerYear + 1;
        long year = calendar.FirstYear + (long)day / calendar.DaysPerYear;
        yield return CalendarTime(calendar,state.Minute);
        if (calendar.Ages.FirstOrDefault(a => a.ActorId == scene.ViewpointId) is { } age &&
            (age.SceneId == scene.Id || state.Turns.Any(t => t.FromSceneId == age.SceneId)))
        {
            long years = year - age.BirthYear - (yearDay < age.BirthDay ? 1 : 0);
            if (years >= 0) yield return $"Age · {years}";
        }
        foreach (var text in Changes(scene,state,includeOpportunities:false)) yield return text;
    }

    public static IEnumerable<string> Changes(Scene scene,Reading state, bool includeOpportunities = true) =>
        state.ClockHistory.AsEnumerable().Reverse().TakeWhile(e => e.Revision == state.Revision)
            .Where(e => e.ActorId == scene.ViewpointId && e.SceneId == scene.Id &&
                (includeOpportunities || e.Opportunity == null)).Reverse().Select(e => e.Text);

    public static IEnumerable<(StoryCharacter Person,StoryAction Action)> Perspectives(BookEdition book,Scene scene)
    {
        if (book.Calendar?.Moments.FirstOrDefault(m => m.Scenes.Contains(scene.Id)) is not { } group) yield break;
        foreach (var other in group.Scenes.Where(s => s != scene.Id).Select(id => book.FindScene(id)!))
        {
            if (scene.Canonical.People.Any(p => p.Id == other.ViewpointId) &&
                !scene.People.Any(p => p.Id == other.ViewpointId && !p.Masked)) continue;
            var person = book.CastById?.GetValueOrDefault(other.ViewpointId) ??
                new StoryCharacter { Id=other.ViewpointId,Name=other.ViewpointName! };
            yield return (person,new StoryAction { Id="at-role.now."+other.Id, Label=$"Follow {other.ViewpointName} now",
                Passage="At the same moment.", To=other.Id, IsReaderControl=true });
        }
    }

    internal static IEnumerable<StoryAction> Actions(BookEdition book,Scene scene,Reading state)
    {
        var decision = DecisionMinute(book,scene,state);
        if(decision is int target && ReaderIntentions.Freedom(state)!=NarrativeFreedom.Faithful)
        {
            // The player controls time compression. A new decision, a witnessed
            // interrupt or a previously requested stop always has priority.
            var duration=WaitDuration(book,scene,state,target-state.Minute);
            const string id="clock:decision";
            bool french=StoryEnvironment.French(book);
            string label=french?"Attendre la prochaine décision":"Wait until the next decision";
            if(!scene.Actions.Any(a=>a.Id==id) && book.Rules.All(r=>r.Action.Id!=id) &&
                !StoryEngine.NamesPreparedAction(book,state,label) &&
                book.Calendar?.Passages.Any(p=>p.SceneId==scene.Id && StoryEngine.MatchText(p.Label)==StoryEngine.MatchText(label))!=true)
                yield return new StoryAction{Id=id,Label=label,Minutes=duration,IsReaderControl=true,
                    Passage=french ? duration==1?"Une minute passe.":$"{duration} minutes passent." :
                        duration==1?"One minute passes.":$"{duration} minutes pass."};
        }
        if (book.Calendar is not { } calendar) yield break;
        foreach (var (_,action) in Perspectives(book,scene.At(state))) yield return action;
        for (int i=0;i<calendar.Passages.Count;i++)
        {
            var passage = calendar.Passages[i];
            if (passage.SceneId != scene.Id || passage.Minutes > int.MaxValue-state.Minute ||
                passage.RecallSceneId is { } former && !state.Turns.Any(t => t.FromSceneId == former) ||
                passage.Minutes>0 && decision is int due && (long)state.Minute+passage.Minutes>due ||
                !PassageSafety.Allows(book,scene,state,passage.Label) || !PassageSafety.Allows(book,scene,state,passage.Passage))
                continue;
            yield return new StoryAction { Id=$"clock:{i}", Label=passage.Label, Passage=passage.Passage,
                Minutes=passage.Minutes, IsReaderControl=true };
        }
    }

    private static long Next(ClockRoutine routine,int minute) => minute < routine.FirstMinute ? routine.FirstMinute :
        routine.Interval == 0 ? long.MaxValue :
        routine.FirstMinute + ((minute - (long)routine.FirstMinute) / routine.Interval + 1) * routine.Interval;

    private static IEnumerable<ClockRoutine> AudibleOrVisible(BookEdition book,Scene scene,Reading state) =>
        book.Calendar?.Routines.Where(r => r.SceneId == scene.Id &&
            (r.Sense == null || WorldRules.CanSense(scene,scene.ViewpointId,r.Sense)) &&
            PassageSafety.Allows(book,scene,state,r.Text)) ?? [];

    internal static long NextWeatherChange(BookEdition book, Scene scene, Reading state) =>
        AudibleOrVisible(book,scene,state).Where(r => ReaderIntentions.WeatherChange(r.Text))
            .Select(r => Next(r,state.Minute)).DefaultIfEmpty(long.MaxValue).Min();

    internal static string CalendarTime(StoryCalendar calendar, int minute)
    {
        int day = minute / calendar.MinutesPerDay;
        int yearDay = day % calendar.DaysPerYear + 1;
        long year = calendar.FirstYear + (long)day / calendar.DaysPerYear;
        int time = minute % calendar.MinutesPerDay;
        var season = calendar.Seasons.LastOrDefault(s => s.FirstDay <= yearDay) ?? calendar.Seasons.LastOrDefault();
        return $"Year {year}, day {yearDay} · {time/60:D2}:{time%60:D2}" + (season == null ? "" : $" · {season.Name}");
    }

    public static int? DecisionMinute(Scene scene,Reading state) => NextDecision(null,scene,state,out _);

    public static int? DecisionMinute(BookEdition book,Scene scene,Reading state) => NextDecision(book,scene,state,out _);

    private static int? NextDecision(BookEdition? book,Scene scene,Reading state,out string? task)
    {
        task = null;
        if(!ReaderIntentions.Available(scene,state) || scene.Id!=state.SceneId)return null;
        int? agreement=Negotiations.NextDeadline(book,scene,state);
        int? next=NarrativeDepth.Current(state,scene.ViewpointId)
            .Where(e=>e.State=="open" && e.Narrative!.Due>state.Minute)
            .Select(e=>e.Narrative!.Due).Min();
        if (agreement != null && (next == null || agreement < next)) next = agreement;
        if (book?.Ambitions?.NextVisible(book,scene,state) is int eventMinute && (next==null || eventMinute<next))
            next=eventMinute;
        if (book?.ResponseIndex?.NextEncounter(book,scene,state) is int encounter && (next==null || encounter<next))
            next=encounter;
        if (scene.World?.Opportunities != null && OpportunityWindows.NextDecision(scene,state) is int opportunity &&
            (next == null || opportunity < next)) next = opportunity;
        // The worker can act when a contribution opens and up to its deadline.
        // Use the worker's own latest receipt, including any extension.
        foreach (var role in GoalPlanning.Assignments(state,scene.ViewpointId))
        {
            if (CharacterReality.Masked(scene,state,role.Partner) ||
                book != null && !PassageSafety.Allows(book,scene,state,role.Task)) continue;
            bool starts = role.AvailableFrom > state.Minute && !(role.AvailableFrom > role.Deadline);
            var checkpoint = starts ? role.AvailableFrom : role.Deadline;
            if (checkpoint is not int at || at <= state.Minute || at > next || at == next && task != null) continue;
            next = at;
            task = starts ? $"Task opens · {role.Task}" : $"Task due · {role.Task}";
        }
        return next;
    }

    internal static int WaitDuration(BookEdition book, Scene scene, Reading state, int requested, bool travelling = false)
    {
        long end = Math.Min(int.MaxValue,state.Minute + (long)requested);
        if (ReaderIntentions.DueMinute(scene,state) is int due) end=Math.Min(end,due);
        if (DecisionMinute(book,scene,state) is int decision) end=Math.Min(end,decision);
        if (!travelling)
            foreach (var routine in AudibleOrVisible(book,scene,state).Where(r => r.Interrupt))
                end = Math.Min(end,Next(routine,state.Minute));
        if (end <= state.Minute) throw new InvalidOperationException("The story clock cannot advance any further.");
        return (int)(end-state.Minute);
    }

    internal static Reading Advance(BookEdition book,Scene scene,Reading before,Reading after,StoryAction action)
    {
        if (book.Calendar == null || after.Branch != null || ReadingWorld.Position(before) >= 0 ||
            ReadingWorld.Position(after) >= 0) return after;
        bool switched = action.Id.StartsWith("at-role.now.",StringComparison.Ordinal);
        if (!switched && (before.SceneId != after.SceneId || before.Minute == after.Minute)) return after;
        var changes = new List<ClockEntry>();
        foreach (var routine in AudibleOrVisible(book,scene,after))
        {
            long first = Next(routine,switched ? before.Minute-1 : before.Minute);
            if (first > after.Minute || switched && before.ClockHistory.Any(e => e.Opportunity == null && e.Key == routine.Id &&
                e.SceneId == scene.Id && e.Minute == after.Minute)) continue;
            int count = routine.Interval == 0 ? 1 : 1 + (int)((after.Minute-first)/routine.Interval);
            int last = (int)(first+(count-1L)*routine.Interval);
            changes.Add(new(after.Revision,scene.ViewpointId,scene.Id,routine.Id,last,count,routine.Text,routine.Interrupt));
        }
        return changes.Count == 0 ? after : after with { ClockHistory=[..after.ClockHistory,..changes.OrderBy(e=>e.Minute)] };
    }
}
