namespace Numa.Core;

// Times and durations are in the edition's own day. Work and appointments
// can be interrupted only where the author permits it.
public sealed record DailyActivity(int Start, int Duration, string SceneId, string Kind, string Evidence)
{
    public string? To { get; init; }
    public bool Interruptible { get; init; }
}

public sealed record DailySchedule(string ActorId, IReadOnlyList<DailyActivity> Activities);

public sealed record Appointment(int Duration, string Conflict = "miss")
{
    public int GraceMinutes { get; init; }
    public string? DelegateId { get; init; }
    public bool Interruptible { get; init; }
}

// The sequence is private, including why a task was missed or who took it
// over. Only an ordinary discovery or report can bring this to an observer.
public sealed record AppointmentDecision(int Revision, string ActorId, int Requested, int Start, int Due, string Status);

public static partial class CharacterSchedules
{
    internal static void Validate(BookEdition book, IReadOnlyDictionary<string, Scene> scenes)
    {
        var schedules = book.Calendar?.Schedules;
        var appointments = book.EventRules.Where(r => r.Appointment != null).ToArray();
        var jobs = book.EventRules.Where(r => r.Forecast?.Schedule?.Execution != null).ToArray();
        if (book.Schedules != null)
        {
            foreach (var scene in scenes.Values) scene.Schedules = null;
            book.Schedules = null;
        }
        if (schedules == null && appointments.Length == 0 && jobs.Length == 0) return;
        var day = book.Calendar?.MinutesPerDay ?? 1440;
        if (book.FormatVersion < 17 || day is < 1 or > 100000 || schedules is { Count: 0 or > 512 })
            throw new BookValidationException("Daily schedules and appointments require format 17 and a valid day.");
        var actors = scenes.Values.Select(s => s.ViewpointId).Concat(book.Characters.Select(c => c.Id))
            .Concat(scenes.Values.SelectMany(s => s.People.Select(p => p.Id))).ToHashSet(StringComparer.Ordinal);
        actors.Remove("source-narrator");
        var calendars = new Dictionary<string, DailyActivity[]>(StringComparer.Ordinal);
        foreach (var schedule in schedules ?? [])
        {
            if (schedule == null || string.IsNullOrWhiteSpace(schedule.ActorId) ||
                !actors.Contains(schedule.ActorId) || calendars.ContainsKey(schedule.ActorId) ||
                schedule.Activities is not { Count: > 0 and <= 48 } || schedule.Activities.Any(a => a == null))
                throw new BookValidationException("Each scheduled character needs one daily itinerary of up to 48 activities.");
            var slots = schedule.Activities.OrderBy(a => a.Start).ToArray();
            calendars.Add(schedule.ActorId, slots);
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                var next = slots[(i + 1) % slots.Length];
                if (slot.Start < 0 || slot.Start >= day || slot.Duration < 1 ||
                    slot.Duration > next.Start + (i == slots.Length - 1 ? day : 0) - slot.Start ||
                    slot.Kind is not ("work" or "sleep" or "travel" or "free") ||
                    slot.Interruptible && slot.Kind != "work" || (slot.Kind == "travel") != (slot.To != null) ||
                    string.IsNullOrEmpty(slot.SceneId) || !scenes.TryGetValue(slot.SceneId, out var site) ||
                    site.Id == "choose-viewpoint" || site.ViewpointId == "source-narrator" || site.Interventions.Count > 0 ||
                    slot.Evidence is not { Length: >= 3 and <= 500 } || string.IsNullOrWhiteSpace(slot.Evidence) ||
                    !site.Passage.Contains(slot.Evidence, StringComparison.Ordinal) ||
                    !scenes.TryGetValue(slot.To ?? slot.SceneId, out var end) ||
                    string.IsNullOrEmpty(next.SceneId) || !scenes.TryGetValue(next.SceneId, out var following) ||
                    !ScheduleIndex.SamePlace(end, following) || slot.To != null && ScheduleIndex.SamePlace(site, end))
                    throw new BookValidationException($"'{schedule.ActorId}' needs non-overlapping activities, local evidence and travel between places.");
            }
        }

        var reservations = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in jobs)
        {
            var execution = rule.Forecast!.Schedule!.Execution!;
            execution.Validate(book,rule,scenes[rule.SiteSceneId]);
            reservations.Add(rule.ActorId);
            if (execution.DelegateId is { } helper) reservations.Add(helper);
        }
        foreach (var rule in appointments)
        {
            var appointment = rule.Appointment!;
            var site = scenes[rule.SiteSceneId];
            if (rule.LocationIndependent || rule.Forecast != null ||
                rule.PlanId != null || rule.Recurrence != null || rule.Expectation != null || rule.Contest != null ||
                rule.Practice != null || rule.Strategy != null || rule.Fulfils != null || rule.Exchange != null ||
                rule.Reactions != null || rule.Hint != null ||
                rule.Evidence is not { Length: >= 3 and <= 500 } || string.IsNullOrWhiteSpace(rule.Evidence) ||
                !site.Passage.Contains(rule.Evidence, StringComparison.Ordinal) ||
                appointment.Duration < 0 || appointment.Duration > day ||
                appointment.Conflict is not ("miss" or "postpone" or "interrupt" or "delegate") ||
                appointment.GraceMinutes < 0 || appointment.GraceMinutes > day ||
                (appointment.Conflict == "postpone") != (appointment.GraceMinutes > 0) ||
                (appointment.Conflict == "delegate") != (appointment.DelegateId != null) ||
                appointment.DelegateId is { } helper && (helper == rule.ActorId || helper == site.ViewpointId ||
                    site.People.All(p => p.Id != helper) || rule.ActorKnows.Count != 0 ||
                    rule.SituationChanges.Count != 0 || rule.SituationRequires.Count != 0))
                throw new BookValidationException($"'{rule.Id}' needs a cited local appointment, a bounded duration and one supported conflict response.");
            reservations.Add(rule.ActorId);
            if (appointment.DelegateId != null) reservations.Add(appointment.DelegateId);
        }

        var index = new ScheduleIndex(day, calendars, reservations, scenes);
        foreach (var job in jobs)
        foreach (var update in job.Forecast!.Schedule!.Execution!.Rework ?? [])
        {
            index.Changes.Add((job.SiteSceneId,update.ActionId,update.EventId));
            if (update.InspectActionId!=null) index.Changes.Add((job.SiteSceneId,update.InspectActionId,null));
        }
        book.Schedules = index;
        foreach (var scene in scenes.Values)
            if (scene.People.Any(p => calendars.ContainsKey(p.Id) || reservations.Contains(p.Id)))
                scene.Schedules = index;
    }

    // Private, server-side decisions only. A failed call does not disclose
    // whether the person was travelling, occupied, asleep or chose silence.
    public static bool CanRespond(BookEdition book, Reading state, string actorId, int minute) =>
        minute >= 0 && (book.Schedules?.Available(state, actorId, null, minute) ?? true);

    public static int? NextResponsive(BookEdition book, Reading state, string actorId, int minute)
    {
        if (minute < 0) return null;
        return book.Schedules is { } index ? index.NextFree(state, actorId, null, minute, 0, int.MaxValue) : minute;
    }
}

internal sealed class ScheduleIndex(int day, IReadOnlyDictionary<string, DailyActivity[]> schedules,
    IReadOnlySet<string> reservations, IReadOnlyDictionary<string, Scene> scenes)
{
    internal HashSet<(string Site,string? Action,string? Event)> Changes { get; }=[];
    internal static bool SamePlace(Scene a, Scene b) => a.Id == b.Id || a.PlaceId != null && a.PlaceId == b.PlaceId;

    internal bool Scheduled(string actor) => schedules.ContainsKey(actor) || reservations.Contains(actor);

    private readonly record struct Interval(Scene? Site, bool Free, long Until, bool Interruptible);

    // Gaps in an itinerary are free time at the place the last activity
    // ended. Looking up an interval never simulates years of idle days.
    private Interval At(string actor, int minute)
    {
        if (!schedules.TryGetValue(actor, out var slots)) return new(null, true, long.MaxValue, false);
        var time = minute % day;
        var startOfDay = minute - (long)time;
        int i = Array.FindLastIndex(slots, s => s.Start <= time);
        if (i < 0)
        {
            i = slots.Length - 1;
            startOfDay -= day;
        }
        var active = slots[i];
        var end = startOfDay + active.Start + active.Duration;
        if (minute < end)
            return new(scenes[active.SceneId], active.Kind == "free", end, active.Interruptible);
        var next = i + 1 < slots.Length ? slots[i + 1].Start : slots[0].Start + day;
        return new(scenes[active.To ?? active.SceneId], true, startOfDay + next, false);
    }

    private StoryOccurrence? Current(Reading state, string actor, int minute)
    {
        if (!reservations.Contains(actor)) return null;
        return state.Events.FindLast(e => e.Bookings?.LastOrDefault() is { Status: "working" or "interrupted" or "delegated" or "resumed" } booking &&
            booking.ActorId == actor && booking.Start <= minute && minute < booking.Due &&
            (e.Outcome != EventOutcome.Cancelled || e.ResolvedMinute > minute));
    }

    internal bool Available(Reading state, string actor, Scene? site, int minute)
    {
        var interval = At(actor, minute);
        return interval.Free && (site == null || interval.Site == null || SamePlace(site, interval.Site)) &&
            Current(state, actor, minute) == null;
    }

    // Both sides must be free at the same place. Jump to the end of a
    // conflict, then recheck the first participant. Once active bookings
    // finish, the daily pattern repeats after one complete cycle.
    internal int? NextMeeting(Reading state, Scene site, string actor, string other, int now, int deadline)
    {
        long limit = Math.Min((long)deadline, now + (long)day);
        int at = now;
        while (at <= limit)
        {
            int before = at;
            foreach (var person in new[] { actor, other })
            {
                if (Current(state,person,at) is { } busy)
                {
                    at = busy.DueMinute;
                    limit = Math.Min((long)deadline, at + (long)day);
                    break;
                }
                var interval = At(person,at);
                if (interval.Free && (interval.Site == null || SamePlace(interval.Site,site))) continue;
                if (interval.Until > limit) return null;
                at = (int)interval.Until;
                break;
            }
            if (at == before) return at;
        }
        return null;
    }

    // A gap in a timetable is not a promise to turn up. Use the same
    // encounter and whole-slot checks when planning and when handing over.
    private bool CanCover(Reading state, string helper, Scene site, int start, int duration) =>
        CharacterReality.InEncounter(site, state, helper) &&
        NextFree(state, helper, site, start, duration, start) != null;

    // Reserve room for accepted appointments and higher-priority plans the
    // worker has already chosen. A tentative, untriggered story rule does
    // not constrain the day. An interruption remains a live decision.
    internal int? ForecastStart(BookEdition book,Reading state,string actor,Scene site,StoryOccurrence occurrence,
        PlanSchedule schedule,int latest)
    {
        int now=occurrence.DueMinute;
        int? start=NextFree(state,actor,site,now,schedule.Total,latest);
        if (book.FormatVersion<23 || start==null) return start;
        var upcoming=state.Events.Where(e=>!ReferenceEquals(e,occurrence) && e.Outcome==EventOutcome.Pending && e.DueMinute>=now &&
            e.DueMinute<(long)latest+schedule.Total && book.EventsById[e.RuleId].ActorId==actor &&
            e.Bookings?.LastOrDefault()?.Status is null or "postponed").OrderBy(e=>e.DueMinute);
        foreach (var other in upcoming)
        {
            if (other.DueMinute>=start+(long)schedule.Total) break;
            var rule=book.EventsById[other.RuleId];
            int duration;
            if (rule.Appointment is { } appointment)
            {
                if (appointment.Conflict=="interrupt" && schedule.Execution?.Interruptible==true ||
                    appointment.Conflict=="postpone" && start+(long)schedule.Total<=
                        (other.Bookings?.FirstOrDefault()?.Requested ?? other.DueMinute)+(long)appointment.GraceMinutes ||
                    appointment.DelegateId is { } delegateId &&
                        CanCover(state, delegateId, scenes[rule.SiteSceneId], other.DueMinute, appointment.Duration))
                    continue;
                duration=appointment.Duration;
            }
            else if (rule.Forecast?.Schedule is { Execution:not null } next && next.Priority>schedule.Priority &&
                other.Decisions?.LastOrDefault()?.Feasible==true) duration=next.Total;
            else continue;
            long end=other.DueMinute+(long)duration;
            if (end<=start || duration==0) continue;
            if (end>latest) return null;
            start=NextFree(state,actor,site,(int)end,schedule.Total,latest);
            if (start==null) return null;
        }
        return start;
    }

    // Look for a contiguous gap, skipping directly to schedule boundaries.
    // One full day suffices after the last in-progress appointment.
    internal int? NextFree(Reading state, string actor, Scene? site, int minute, int duration, int deadline)
    {
        long end = Math.Min((long)deadline, minute + 2L * day);
        long start = minute;
        while (start <= end && start + duration <= int.MaxValue)
        {
            if (Current(state, actor, (int)start) is { } booking)
            {
                start = booking.DueMinute;
                end = Math.Min((long)deadline, start + 2L * day);
                continue;
            }
            long cursor = start;
            while (true)
            {
                var slot = At(actor,(int)cursor);
                if (!slot.Free || site != null && slot.Site != null && !SamePlace(slot.Site, site))
                {
                    start = slot.Until;
                    break;
                }
                if (slot.Until >= start + duration) return (int)start;
                cursor = slot.Until;
            }
        }
        return null;
    }

    internal AppointmentDecision Decide(BookEdition book, Reading state, StoryEventRule rule, StoryOccurrence occurrence,
        List<StoryOccurrence> history)
    {
        var appointment = rule.Appointment!;
        var site = scenes[rule.SiteSceneId];
        var now = occurrence.DueMinute;
        var requested = occurrence.Bookings?.FirstOrDefault()?.Requested ?? now;
        var actor = rule.ActorId;
        bool Fits(string id) => NextFree(state,id,site,now,appointment.Duration,now) != null;
        AppointmentDecision Decision(string status, string id, int due) =>
            new(state.Revision,id,requested,now,due,status);
        if (Fits(actor)) return Decision("working",actor,now + appointment.Duration);
        if (appointment.Conflict == "postpone")
        {
            int deadline = (int)Math.Min(int.MaxValue, requested + (long)appointment.GraceMinutes);
            if (NextFree(state,actor,site,now,appointment.Duration,deadline) is int next && next > now)
                return Decision("postponed",actor,next);
        }
        if (appointment.DelegateId is { } helper && CanCover(state, helper, site, now, appointment.Duration))
            return Decision("delegated",helper,now + appointment.Duration);
        if (appointment.Conflict == "interrupt" && (long)now + appointment.Duration <= int.MaxValue)
        {
            var prior = Current(state,actor,now);
            var slot = At(actor,now);
            if (prior != null && book.EventsById[prior.RuleId] is { Forecast.Schedule.Execution.Interruptible:true } job &&
                prior.Bookings is { Count: < 24 } bookings && appointment.Duration > 0 &&
                SamePlace(scenes[job.SiteSceneId],site) && prior.DueMinute <= int.MaxValue-appointment.Duration &&
                job.Forecast.Schedule.CanFinish(state,job,actor,bookings[0].Requested,
                    prior.DueMinute-job.Forecast.Schedule.Total+appointment.Duration) &&
                NextFree(state,actor,site,prior.DueMinute,appointment.Duration,prior.DueMinute) != null)
            {
                var due = prior.DueMinute+appointment.Duration;
                var resumed = new AppointmentDecision(state.Revision,actor,bookings[0].Requested,
                    now+appointment.Duration,due,"resumed");
                history[history.FindLastIndex(e => ReferenceEquals(e,prior))] = prior with
                    { DueMinute=due, Bookings=[..bookings,resumed] };
                return Decision("interrupted",actor,now+appointment.Duration);
            }
            if ((slot.Site == null || SamePlace(slot.Site,site)) && slot.Until >= (long)now + appointment.Duration &&
                (slot.Free || slot.Interruptible) && (prior == null ||
                    book.EventsById[prior.RuleId].Appointment?.Interruptible == true &&
                    SamePlace(scenes[book.EventsById[prior.RuleId].SiteSceneId],site)))
            {
                if (prior != null)
                {
                    var position = history.FindLastIndex(e => ReferenceEquals(e,prior));
                    history[position] = prior with { Outcome = EventOutcome.Cancelled,
                        ResolvedRevision = state.Revision, ResolvedMinute = now };
                }
                return Decision("interrupted",actor,now + appointment.Duration);
            }
        }
        return Decision("missed",actor,now);
    }
}
