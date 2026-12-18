using Numa.Core;

namespace Numa.Web.Services;

public sealed record ChapterCheckpoint(int Chapter, int Turn);
public sealed record ReadingChange(string Group, string Detail);
public sealed record RecentDecision(int Turn, string Choice, string? Outcome);

// These projections are local to the saved reading. No new turn or provider
// request is needed to open one of the reader's reference panels.
public sealed record ReadingContext(string Time, DateTimeOffset SavedAt,
    Lazy<IReadOnlyList<ReadingChange>> Changes, Lazy<IReadOnlyList<RecentDecision>> Decisions,
    Lazy<IReadOnlyList<ChapterCheckpoint>> Checkpoints)
{
    public WeatherOutlook Weather { get; init; } = WeatherOutlook.Unknown;

    internal static ReadingContext For(PublishedBook edition, StoredRun row, Scene scene,
        IReadOnlyList<FactDefinition> visible, int arrivalMinute)
    {
        var book = edition.Book;
        var save = row.Save;
        var minute = save.State.Minute;
        var dayLength = book.Calendar?.MinutesPerDay ?? 1440;
        var day = minute / dayLength;
        // A book without a named calendar still has a relative story clock.
        // Never use the reader's wall clock or invent a weekday.
        var time = book.Calendar is null
            ? $"Day {day + 1} · {minute / 60 % 24:D2}:{minute % 60:D2}"
            : StoryTime.Visible(book, scene, save.State).FirstOrDefault(line => line.StartsWith("Year ", StringComparison.Ordinal))
                ?? $"Story minute {minute}";
        return new(time, row.Updated, new(() => LatestChanges(book, save, scene, visible)),
            new(() => Recent(book, save, scene)), new(() => Chapters(book, save)))
        {
            Weather = WeatherOutlook.At(edition, scene, save, day - arrivalMinute / dayLength)
        };
    }

    private static IReadOnlyList<ChapterCheckpoint> Chapters(BookEdition book, SavedRun save)
    {
        var result = new List<ChapterCheckpoint>();
        for (int i = 0; i < save.Moments.Count; i++)
        {
            var moment = save.Moments[i];
            // HistoryCard.Chapter belongs to the action's origin. The moment
            // itself is the arrival a fork will actually restore.
            if (moment.Chapter < 1 || result.LastOrDefault()?.Chapter == moment.Chapter ||
                book.FindScene(moment.SceneId) is not { } site || PovChoices.IsPicker(book, site)) continue;
            result.Add(new(moment.Chapter, i));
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
            var moment = save.Moments[i];
            var before = save.Moments[i - 1];
            var revision = save.State.Revision - (last - i);
            if (moment.ViewpointId != scene.ViewpointId || book.FindScene(moment.SceneId)?.ViewpointId != scene.ViewpointId ||
                book.FindScene(before.SceneId) is not { } origin || origin.ViewpointId != scene.ViewpointId || PovChoices.IsPicker(book, origin) ||
                PassageLayout.IncomingTurn(save.State, revision, save.State.Revision) is not { } turn ||
                turn.Revision != revision || turn.FromSceneId != origin.Id || turn.SceneId != moment.SceneId ||
                !IsDecision(book, origin, before, moment, turn) ||
                !PassageSafety.Allows(book, scene, save.State, moment.Title)) continue;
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
        var authored = origin.Actions.Find(a => a.Id == id) ??
            book.Rules.FirstOrDefault(r => r.Action.Id == id && r.AppliesTo(origin))?.Action;
        if (authored != null) return !authored.IsReaderControl && !ReadingControls.Utility(authored);
        // A step inside a side scene can be a decision. Opening a recollection
        // or returning to the book should never displace it in the recap.
        if (id == "reader-detour") return before.Detour is { Recollection: false } && moment.Detour is { Recollection: false };
        return id is not (CharacterRecall.ActionId or WorldStudy.ActionId or StoryEnvironment.ActionId or
            "reader:instruction" or "correct-reading" or "wait-in-place" or "observe-surroundings" or "survey-scene") &&
            !id.StartsWith("clock:", StringComparison.Ordinal);
    }

    private static IReadOnlyList<ReadingChange> LatestChanges(BookEdition book, SavedRun save,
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
