namespace Numa.Core;

public sealed record JourneyTiming(string Evidence, int TravelMinutes, int WorkMinutes, bool RoundTrip, long Margin);

public sealed partial class StoryGeography
{
    private sealed record TimetableEntry(StoryTrigger Start, string AnnouncementScene, MapDeadline Deadline,
        int Delay, int Travel, int Work, IReadOnlyList<SituationRequirement> Conditions);

    private IReadOnlyDictionary<(string Scene, string Action), TimetableEntry[]> timetable =
        new Dictionary<(string, string), TimetableEntry[]>();

    private void ValidateDeadlines(BookEdition book)
    {
        var index = new Dictionary<(string, string), TimetableEntry[]>();
        foreach (var route in Journeys)
        {
            if (route.Deadlines is not { } deadlines) continue;
            if (Version != 2 || deadlines.Count is < 1 or > 3 || deadlines.Any(d => d is null) ||
                deadlines.DistinctBy(d => d.EventId).Count() != deadlines.Count)
                throw new BookValidationException("A version 2 journey can cite up to three distinct public deadlines.");
            index.Add((route.SceneId, route.ActionId), deadlines.Select(d => Compile(route, d)).ToArray());
        }
        timetable = index;

        StoryAction Action(Scene from, string id) => from.Actions.Find(a => a.Id == id) ??
            book.Rules.FirstOrDefault(r => r.Action.Id == id && r.AppliesTo(from))?.Action ??
            throw new BookValidationException($"Unknown timetable action '{id}' at '{from.Id}'.");

        TimetableEntry Compile(MapJourney route, MapDeadline deadline)
        {
            var origin = book.FindScene(route.SceneId)!;
            var outward = Action(origin, route.ActionId);
            var arrival = book.FindScene(outward.To!)!;
            var travel = WorldRules.Duration(origin, outward);
            if (deadline.ReturnActionId is { } back)
            {
                var reverse = Action(arrival, back);
                if (reverse.To != origin.Id || Destination(arrival.Id, back) != At(origin.Id)!.PlaceId)
                    throw new BookValidationException("A timed return must follow a mapped route back to its origin.");
                travel = checked(travel + WorldRules.Duration(arrival, reverse));
                arrival = origin;
            }
            if (!Short(deadline.EventId, 200) || !Short(deadline.Evidence, 200) ||
                !book.EventsById.TryGetValue(deadline.EventId, out var clock) || clock.Trigger is not { } start ||
                clock.SiteSceneId != arrival.Id || clock.ActorId != origin.ViewpointId || clock.Delay <= 0 ||
                clock.AtMinute != null || clock.Appointment != null || clock.Recurrence != null ||
                clock.Initiative != null || clock.AlsoTriggeredBy.Count != 0 || clock.Repetitions != 1 ||
                book.FindScene(start.SceneId) is not { } source || source.ViewpointId != origin.ViewpointId ||
                Action(source, start.ActionId).To is not { } noticeId || book.FindScene(noticeId) is not { } notice ||
                notice.ViewpointId != origin.ViewpointId || !notice.Passage.Contains(deadline.Evidence, StringComparison.Ordinal))
                throw new BookValidationException($"The timetable for '{route.ActionId}' needs an announced, fixed deadline.");

            var task = deadline.TaskActionId is { } id ? Action(arrival, id) : null;
            if (task?.To is { } target && target != arrival.Id)
                throw new BookValidationException("Work at a deadline must take place at the destination.");
            return new(start, notice.Id, deadline, clock.Delay, travel, task == null ? 0 : WorldRules.Duration(arrival, task),
                task?.SituationRequires ?? []);
        }
    }

    // Project the public schedule only. A change at an unseen site must never
    // disclose that a helper succeeded, failed or accepted a request.
    public IEnumerable<JourneyTiming> Timings(BookEdition book, Reading state, string actionId,
        Func<string, int, string, bool> sawAnnouncement)
    {
        if (!timetable.TryGetValue((state.SceneId, actionId), out var entries)) yield break;
        var here = book.FindScene(state.SceneId)!;
        foreach (var item in entries)
        {
            var quote = item.Deadline.Evidence;
            var start = state.Turns.FindLast(t => item.Start.Matches(t) && t.SceneId == item.AnnouncementScene);
            if (start == null || !sawAnnouncement(item.AnnouncementScene, start.Minute, quote) ||
                !PassageSafety.Allows(book, here, state, quote) ||
                item.Conditions.Any(c => Situations.Last(state, c.SituationId, here.ViewpointId) is not { } known ||
                    !Situations.Matches(known, c))) continue;
            var margin = (long)start.Minute + item.Delay - state.Minute - item.Travel - item.Work;
            yield return new(quote, item.Travel, item.Work, item.Deadline.ReturnActionId != null, margin);
        }
    }
}
