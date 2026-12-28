using Numa.Core;

namespace Numa.Web.Services;

public sealed record ChapterCheckpoint(int Chapter, int Turn, string? Viewpoint = null, bool Bookmarked = false);
public sealed record ReadingChange(string Group, string Detail);
public sealed record RecentDecision(int Turn, string Choice, string? Outcome);

// These projections are local to the saved reading. No new turn or provider
// request is needed to open one of the reader's reference panels.
public sealed record ReadingContext(string Time, DateTimeOffset SavedAt,
    Lazy<IReadOnlyList<ReadingChange>> Changes, Lazy<IReadOnlyList<RecentDecision>> Decisions,
    Lazy<IReadOnlyList<ChapterCheckpoint>> Checkpoints)
{
    public WeatherOutlook Weather { get; init; } = WeatherOutlook.Unknown;
    public bool RelativeTime { get; init; }
    public bool NarrativeTime { get; init; }
    public bool TimeUnspecified { get; init; }
    internal ReadingLighting? Lighting { get; init; }

    internal static ReadingContext For(PublishedBook edition, StoredRun row, Scene scene,
        IReadOnlyList<FactDefinition> visible)
    {
        var book = edition.Book;
        var save = row.Save;
        var weather = WeatherOutlook.At(edition, scene, save);
        var relative = UsesRelativeTime(book, save.State);
        // A zero-cost chapter transition can span a night or longer. Don't
        // repeat the opening hour as the time of every later chapter.
        var unchanged = book.Calendar is null && save.Moments.Count > 1 &&
            save.Moments.Any(m => m.Minute == save.State.Minute && m.Chapter > 0 && m.Chapter != scene.Chapter);
        return new(StoryClock(book, scene, save.State), row.Updated, new(() => LatestChanges(book, save, scene, visible)),
            new(() => Recent(book, save, scene)), new(() => Chapters(book, save)))
        {
            Weather = weather,
            RelativeTime = relative,
            TimeUnspecified = relative ? save.State.Minute == 0 : unchanged,
            // A scenario can give an exact opening hour without defining
            // a daily schedule. Later time cues still belong to the prose.
            NarrativeTime = book.Calendar is null,
            Lighting = PovChoices.IsPicker(book, scene) || !WorldRules.CanSense(scene, scene.ViewpointId, "sight")
                ? null : new ReadingLighting(edition, save, weather, relative || unchanged ? null : save.State.Minute)
        };
    }

    // Zero is also the default for undated manuscripts. Their action costs
    // measure elapsed time and give no evidence of an opening at midnight.
    internal static bool UsesRelativeTime(BookEdition book, Reading state) =>
        book.Calendar is null && (state.ScenarioId is null ||
            book.Scenarios.Find(s => s.Id == state.ScenarioId)?.StartMinute is null or 0);

    public static string StoryClock(BookEdition book, Scene scene, Reading state) =>
        UsesRelativeTime(book, state) ? ElapsedTime(state.Minute) :
        book.Calendar != null && scene.Id != state.SceneId ? $"Story minute {state.Minute}" :
            StoryClock(book.Calendar, state.Minute);

    internal static string ElapsedTime(int minute) =>
        minute == 0 ? "Time unspecified" : $"{Duration(minute)} elapsed";

    internal static string Duration(int minute)
    {
        var days = minute / 1440;
        var hours = minute / 60 % 24;
        var minutes = minute % 60;
        var duration = (days == 1 ? "1 day " : days > 1 ? $"{days} days " : "") + (hours > 0 ? $"{hours} h " : "") +
            (minutes > 0 ? $"{minutes} min" : "");
        return duration.TrimEnd();
    }

    // Clock-based schedules retain their day boundaries and exact wait targets.
    internal static string StoryClock(StoryCalendar? calendar, int minute) => calendar is null
        ? $"Day {minute / 1440 + 1} · {minute / 60 % 24:D2}:{minute % 60:D2}"
        : StoryTime.CalendarTime(calendar, minute);

    private static IReadOnlyList<ChapterCheckpoint> Chapters(BookEdition book, SavedRun save)
    {
        var result = new List<ChapterCheckpoint>();
        var bookmarks = save.Bookmarks.ToHashSet();
        int chapter = 0;
        for (int i = 0; i < save.Moments.Count; i++)
        {
            var moment = save.Moments[i];
            if (moment.Chapter < 1 || book.FindScene(moment.SceneId) is not { } site || PovChoices.IsPicker(book, site))
            {
                chapter = 0;
                continue;
            }
            // A journal card labels the action's origin. The checkpoint belongs
            // to its arrival, including the viewpoint at the start of this visit.
            if (chapter != moment.Chapter)
            {
                chapter = moment.Chapter;
                result.Add(new(chapter, i, site.ViewpointName, bookmarks.Contains(i)));
            }
            else if (!result[^1].Bookmarked && bookmarks.Contains(i))
                result[^1] = result[^1] with { Bookmarked = true };
        }
        result.Reverse();
        return result;
    }

    private static IReadOnlyList<RecentDecision> Recent(BookEdition book, SavedRun save, Scene scene)
    {
        var results = new List<RecentDecision>();
        var last = save.Moments.Count - 1;
        for (int i = last; i >= Math.Max(1, last - 127) && results.Count < 4; i--)
        {
            if (RecordedTurn.At(book, save, i) is not { SameViewpoint: true } step ||
                step.Origin.ViewpointId != scene.ViewpointId || PovChoices.IsPicker(book, step.Origin) ||
                !IsDecision(book, step.Origin, step.Before, step.After, step.Turn) ||
                !PassageSafety.Allows(book, scene, save.State, step.After.Title)) continue;
            var moment = step.After;
            // The current page may be partway through an arrival. For previous
            // turns use the same clipped, attributed passage as the journal.
            string? outcome = null;
            if (i < last && moment.Narration == null && PassageLayout.At(book, save, i).FirstOrDefault() is { } first)
            {
                var line = first.Text.Trim();
                if (line.Length > 220)
                {
                    var end = line.LastIndexOf(' ', 220);
                    line = end > 0 ? line[..end] + "…" : "";
                }
                if (PassageSafety.Allows(book, scene, save.State, line)) outcome = line;
            }
            results.Add(new(i, moment.Title, outcome));
        }
        results.Reverse();
        return results;
    }

    internal static bool IsDecision(BookEdition book, Scene origin, Moment before, Moment moment, Turn turn)
    {
        var id = ActionTiming.SelectedActionId(turn);
        // Check the saved action against its original scene. Availability can
        // change after choosing, so rebuilding today's menu would lose choices.
        if (RecordedTurn.AuthoredAction(book, origin, id) is { } authored) return !RecordedTurn.IsControl(authored);
        // A step inside a side scene can be a decision. Opening a recollection
        // or returning to the book should never displace it in the recap.
        if (id == "reader-detour") return before.Detour is { Recollection: false } && moment.Detour is { Recollection: false };
        if (moment.Source is Moment.ReflectionSource or Moment.ComparisonSource) return false;
        return id is not (CharacterRecall.ActionId or WorldStudy.ActionId or StoryEnvironment.ActionId or
            "reader:instruction" or "correct-reading" or "wait-in-place" or "observe-surroundings" or "survey-scene") &&
            !id.StartsWith("clock:", StringComparison.Ordinal);
    }

    internal static IReadOnlyList<FactDefinition> VisibleFacts(BookEdition book, Scene scene, Reading state)
    {
        var held = state.Facts.ToHashSet(StringComparer.Ordinal);
        return book.Facts.Where(f => held.Contains(f.Id) && FactVisibility.ForViewpoint(f, scene)).ToArray();
    }

    internal static IReadOnlyList<ReadingChange> LatestChanges(BookEdition book, SavedRun save,
        Scene scene, IReadOnlyList<FactDefinition> visible)
    {
        var state = save.State;
        var actor = scene.ViewpointId;
        if (save.Moments.Count < 2 || save.Moments[^1].Detour != null || save.Moments[^2].Detour != null ||
            book.FindScene(save.Moments[^2].SceneId)?.ViewpointId != actor || actor == "source-narrator" ||
            PovChoices.IsPicker(book, scene)) return [];

        var before = save.Moments[^2];
        var changes = new List<ReadingChange>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string group, string? detail)
        {
            if (string.IsNullOrWhiteSpace(detail) || !seen.Add(detail) ||
                !PassageSafety.Allows(book, scene, state, detail)) return;
            changes.Add(new(group, detail));
        }

        var priorFacts = before.Facts.ToHashSet(StringComparer.Ordinal);
        foreach (var fact in visible.Where(f => !priorFacts.Contains(f.Id)))
        {
            if (fact.Relationship is { } relation && CharacterReality.Masked(scene, state, relation.To)) continue;
            Add(fact.Relationship != null ? "Relationships" : fact.Kind switch
            {
                "item" => "Acquired",
                "condition" => "Conditions",
                _ => "Discovered"
            }, fact.Label);
        }
        var lost = priorFacts.Except(state.Facts).ToHashSet(StringComparer.Ordinal);
        if (lost.Count > 0)
        {
            foreach (var fact in book.Facts.Where(f => f.Kind == "item" && lost.Contains(f.Id) &&
                FactVisibility.ForViewpoint(f, scene))) Add("No longer carrying", fact.Label);
        }
        if (before.PersonalItems is { } items)
        {
            var earlier = items.Where(i => i.HolderId == actor).ToDictionary(i => i.Id);
            var now = state.PersonalItems.Where(i => i.HolderId == actor).ToDictionary(i => i.Id);
            foreach (var id in now.Keys.Except(earlier.Keys)) Add("Acquired", now[id].Name);
            foreach (var id in earlier.Keys.Except(now.Keys)) Add("No longer carrying", earlier[id].Name);
        }

        foreach (var memory in state.CharacterMemories.AsEnumerable().Reverse()
            .TakeWhile(m => m.Revision == state.Revision).Where(m => m.CharacterId == actor &&
                ReadingConcepts.Remembered(state, m) && !CharacterReality.Masked(scene, state, m.SubjectId)))
        {
            if (memory.Kind is "observed-detail" or "event-observation" or "character-detail" or "fixture-observation"
                or "account-correction" or "account-heard" || memory.Kind == "account-observed" && memory.ItemId == null)
                Add("Discovered", KnowledgeHistory.Describe(state, memory));
            if (memory.Kind is "emotional-encounter" or "accepted-apology" or "declined-offer" or "declined-request")
                Add("Relationships", KnowledgeHistory.Describe(state, memory));
        }
        if (before.CharacterBeliefs is { } beliefs)
            foreach (var belief in state.CharacterBeliefs.Except(beliefs))
                if (belief.CharacterId == actor && belief.Strength > 0 && !CharacterReality.Masked(scene, state, belief.SubjectId))
                    Add("Relationships", belief.Description);

        var terms = state.SocialHistory.AsEnumerable().Reverse().TakeWhile(c => c.Revision == state.Revision)
            .Where(c => c.Promise != null && c.Promise.Audience.Contains(actor)).Select(c => c.Promise!.Terms).ToArray();
        if (terms.Length > 0)
            foreach (var label in Negotiations.Visible(book, scene, state))
                if (terms.Any(term => label.Contains(term, StringComparison.Ordinal))) Add("Promises and commitments", label);

        if (state.BodyHistory.LastOrDefault() is { } body && body.ActorId == actor && body.Revision == state.Revision &&
            body.Key == scene.World?.Body?.Key)
            foreach (var label in Embodiment.Visible(book, scene, state)) Add("Physical changes and limits", label);

        foreach (var clock in state.ClockHistory.AsEnumerable().Reverse().TakeWhile(c => c.Revision == state.Revision))
        {
            if (clock.ActorId != actor || clock.SceneId != scene.Id) continue;
            if (clock.Opportunity?.Status is OpportunityStatus.Available or OpportunityStatus.Reopened)
                Add("New opportunities", clock.Text);
            else if (clock.Opportunity?.Status is OpportunityStatus.Expired or OpportunityStatus.Withdrawn &&
                OpportunityWindows.Status(scene, state, clock.Key) == clock.Opportunity.Status)
                Add("Opportunities that closed", clock.Text);
        }
        // A refreshed menu is not evidence that an action became possible.
        // Only highlight a saved choice whose visible prerequisite just changed.
        if (before.SceneId == scene.Id && save.Moments[^1].Menu is { } menu)
        {
            var learned = visible.Where(f => !priorFacts.Contains(f.Id)).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var choice in menu.Take(StoryEngine.MaximumSuggestions))
                if (scene.Actions.Any(action => action.Id == choice.Id && action.Requires.Any(learned.Contains)))
                    Add("New opportunities", choice.Label);
        }
        return changes;
    }
}
