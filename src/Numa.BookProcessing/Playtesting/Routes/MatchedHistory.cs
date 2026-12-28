using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Private comparison results contain no prose, memories, hidden conditions or scores.
internal sealed record MatchedStep(int Step, int Chapter, string[] Differences)
{
    internal MenuDifference Menu { get; init; }
    internal bool SuggestionsChanged => Menu != MenuDifference.None;
    internal (int First, int Second)? ExclusiveActions { get; init; }
    internal (RouteInstruction First, RouteInstruction Second)? SharedAction { get; init; }
    internal (RouteDestination First, RouteDestination Second)? Destination { get; init; }
}
internal sealed record MatchedOpportunity(int Step, string ActionId, string Branch, bool Applied, bool Rejected)
{
    // Show the verified choice in a Studio comparison without adding it to exported reports.
    internal string? Label { get; init; }
    internal bool Offered { get; init; }
    internal bool OutcomeRestored { get; init; }
    internal bool Verified => Applied && Rejected && OutcomeRestored;
    internal MatchedFollowup? Followup { get; init; }
}
internal sealed record MatchedComparison(MatchedStep? FirstVisible, IReadOnlyList<MatchedStep> Steps,
    MatchedOpportunity? Opportunity, string Reconvergence, bool Reloaded)
{
    internal MatchedOpportunity? LaterOpportunity { get; init; }
    internal IReadOnlyList<MatchedOpportunity> VerifiedChoices { get; init; } = [];
    internal string StopReason { get; init; } = "";
    internal int UnverifiedAttempts { get; init; }
    internal (int First, int Second)? Elapsed { get; init; }
    internal MatchedStep? FirstLaterDifference => Steps.FirstOrDefault(s => s.Step > 0 && s.Differences.Length > 0);
}

internal static partial class MatchedHistory
{
    private const int MaximumDepth = 320;
    internal const int ProbeLimit = 6;

    // Both paths start at the same opening. Only the common continuation can
    // demonstrate a changed reply. The fork itself naturally has different prose.
    internal static async Task<MatchedComparison> CompareAsync(PublishedBook edition, string? scenario,
        IReadOnlyList<string> control, IReadOnlyList<string> alternative, IReadOnlyList<string> matched,
        CancellationToken token = default, string? opportunity = null)
    {
        token.ThrowIfCancellationRequested();
        if (matched.Count > MaximumDepth || control.Count > MaximumDepth - matched.Count ||
            alternative.Count > MaximumDepth - matched.Count ||
            control.Concat(alternative).Concat(matched).Any(c => string.IsNullOrWhiteSpace(c) || c.Length > 600))
            throw new ArgumentException("Supply bounded preview routes with at most 320 steps per reading.");

        var left = await ReplayAsync(edition, scenario, control, token);
        var right = await ReplayAsync(edition, scenario, alternative, token);
        return await CompareRunsAsync(edition, left, right, matched, token, opportunity);
    }

    private static async Task<MatchedComparison> CompareRunsAsync(PublishedBook edition, SavedRun left, SavedRun right,
        IReadOnlyList<string>? matched, CancellationToken token, string? opportunity = null, int? forkMinute = null,
        RouteEvidenceDocument? evidence = null, string? routeRole = null)
    {
        var limit = matched?.Count ?? ComparisonDepth;
        var steps = new List<MatchedStep>(limit + 1);
        string[] continuation = [];
        var probes = new List<MatchedOpportunity>(ProbeLimit);
        var followupBranches = new HashSet<string>(StringComparer.Ordinal);
        int nearEncounters = 0, distantEncounters = 0;
        var stop = matched == null ? "The standard comparison reached its step limit." : "The supplied steps are complete.";
        for (int step = 0; step <= limit; step++)
        {
            token.ThrowIfCancellationRequested();
            if (step > 0)
            {
                var command = matched != null ? matched[step - 1] : CommonStep(edition, left, right,
                    step <= ComparisonDepth ? null : continuation[step - ComparisonDepth - 1]);
                if (command == null)
                {
                    stop = "The two menus have no shared onward action for the next step.";
                    break;
                }
                left = evidence == null ? await PlayAsync(edition, left, command, token) :
                    await PlayEvidenceAsync(edition, left, evidence.First.Shared[step - 1], "continuation", 1, step, token);
                right = evidence == null ? await PlayAsync(edition, right, command, token) :
                    await PlayEvidenceAsync(edition, right, evidence.Second.Shared[step - 1], "continuation", 2, step, token);
                if (left.State.Turns[^1].ActionId != right.State.Turns[^1].ActionId)
                    throw new InvalidOperationException("The readings followed different actions during a matched step.");
            }
            var a = edition.Scene(left.State.SceneId).At(left.State);
            var b = edition.Scene(right.State.SceneId).At(right.State);
            List<string> differences = [];
            var menu = MenuDifference.None;
            (int First, int Second)? exclusive = null;
            if (a.Id != b.Id || a.ViewpointId != b.ViewpointId)
                differences.Add("destination");
            else
            {
                if (step > 0 && PassageLayout.VisibleText(edition, left) != PassageLayout.VisibleText(edition, right))
                    differences.Add("wording");
                var before = VisibleContext(edition.Book, a, left.State);
                var after = VisibleContext(edition.Book, b, right.State);
                foreach (var (category, labels) in before)
                    if (!labels.SequenceEqual(after[category], StringComparer.Ordinal)) differences.Add(category);
                if (edition.Book.FormatVersion >= BookEdition.OutlookFormat &&
                    !VisibleOutlook(edition,left).Order(StringComparer.Ordinal)
                        .SequenceEqual(VisibleOutlook(edition,right).Order(StringComparer.Ordinal)))
                    differences.Add("character outlook");
                var first = Actions(edition, a, left, out var leftMenu);
                var second = Actions(edition, b, right, out var rightMenu);
                menu = ComparisonTrace.CompareMenus(leftMenu, rightMenu);
                var added = second.ExceptBy(first.Select(a => a.Id), a => a.Id, StringComparer.Ordinal)
                    .Select(x => (Action: x, Branch: "alternative", Allowed: right, Denied: left, Menu: rightMenu));
                var removed = first.ExceptBy(second.Select(a => a.Id), a => a.Id, StringComparer.Ordinal)
                    .Select(x => (Action: x, Branch: "control", Allowed: left, Denied: right, Menu: leftMenu));
                var changed = added.Concat(removed).ToArray();
                var firstOnly = changed.Count(c => c.Branch == "control");
                exclusive = (firstOnly, changed.Length - firstOnly);
                if (changed.Length > 0) differences.Add("access");
                else if (menu != MenuDifference.None) differences.Add("suggestions");
                // Reserve a separate encounter for distant consequences. A second
                // nearby consequence must not use up the longer search's budget.
                var canTest = evidence != null ? evidence.VerifiedChoices.Any(p => p.Step == step) :
                    matched != null ? probes.Count == 0 : step <= ComparisonDepth ? nearEncounters < 2 : distantEncounters == 0;
                if (changed.Length > 0 && canTest)
                {
                    var candidates = evidence != null ? changed.Where(c => evidence.VerifiedChoices.Any(p =>
                            p.Step == step && p.ActionId == c.Action.Id && p.Reading == ReadingNumber(c.Branch))) :
                        changed.Where(c => opportunity == null || c.Action.Id == opportunity)
                            .Where(c => !probes.Any(p => p.ActionId == c.Action.Id && p.Branch == c.Branch))
                            .OrderByDescending(c => c.Menu.Any(card => card.Id == c.Action.Id))
                            .DistinctBy(c => c.Branch).Take(matched == null ? 2 : 1);
                    var count = probes.Count;
                    foreach (var item in candidates)
                    {
                        var (probe, taken) = await ProbeAsync(edition, step, item.Action.Id, item.Branch,
                            item.Allowed, item.Denied, item.Menu, token);
                        // Only the interactive route search has a known shared decision.
                        // Try at most one local intervention per side on separate copies.
                        if (routeRole == a.ViewpointId && probe.Verified && taken != null &&
                            taken.State.SceneId == a.Id && (item.Action.Add.Count > 0 || item.Action.Remove.Count > 0) &&
                            followupBranches.Add(item.Branch))
                        {
                            var followup = await FollowupAsync(edition, item.Action, item.Allowed, taken, token);
                            probe = probe with { Followup = followup };
                        }
                        probes.Add(probe);
                    }
                    if (probes.Count > count && step <= ComparisonDepth) nearEncounters++;
                    else if (probes.Count > count) distantEncounters++;
                }
            }
            var checkpoint = new MatchedStep(step, a.Chapter, [.. differences])
            {
                Menu = menu, ExclusiveActions = exclusive,
                SharedAction = step == 0 ? null : (RouteInstruction.From(left.State.Turns[^1]), RouteInstruction.From(right.State.Turns[^1])),
                Destination = (new(a.Id, a.Title, a.Chapter), new(b.Id, b.Title, b.Chapter))
            };
            if (evidence != null) VerifyCheckpoint(evidence, checkpoint, probes);
            steps.Add(checkpoint);
            if (matched != null) continue;
            if (a.Id != b.Id || a.ViewpointId != b.ViewpointId)
            {
                stop = "The paths separated, so there is no shared scene to compare.";
                break;
            }
            if (a.Ending || b.Ending)
            {
                stop = "Both readings reached the ending of this route.";
                break;
            }
            if (step == ComparisonDepth)
            {
                continuation = CallbackPath(edition.Book, a, left.State, right.State, token);
                limit += continuation.Length;
                if (continuation.Length > 0) stop = "The comparison reached the later encounter selected for testing.";
            }
        }

        var firstVisible = steps.FirstOrDefault(s => s.Differences.Length > 0);
        var lastDifference = steps.LastOrDefault(s => s.Differences.Length > 0);
        var explanation = lastDifference is null
            ? "The matched steps showed no visible difference for this viewpoint."
            : lastDifference.Step == steps.Count - 1
                ? lastDifference.Differences.Contains("destination")
                    ? $"The readings still lead to different destinations at step {lastDifference.Step}."
                    : $"The readings reach the same scene in chapter {lastDifference.Chapter}. " +
                        $"They still differ in {string.Join(", ", lastDifference.Differences)} at step {lastDifference.Step}."
                : $"At step {lastDifference.Step + 1} the readings meet again. The earlier difference in " +
                    $"{string.Join(", ", lastDifference.Differences)} is no longer visible to this viewpoint.";
        var verified = probes.Where(p => p.Verified).ToArray();
        var firstProbe = verified.FirstOrDefault();
        return new(firstVisible, steps, firstProbe, explanation, SameAfterReload(left) && SameAfterReload(right))
        {
            // Only the route search forks a single saved decision. Independent
            // replay scripts need not have a known shared starting minute.
            Elapsed = forkMinute is int start && left.State.Minute >= start && right.State.Minute >= start
                ? (left.State.Minute - start, right.State.Minute - start) : null,
            LaterOpportunity = firstProbe == null ? null : verified.FirstOrDefault(p => p.Step > firstProbe.Step),
            VerifiedChoices = verified,
            UnverifiedAttempts = probes.Count - verified.Length,
            StopReason = stop
        };
    }

    internal static async Task<SavedRun> ReplayAsync(PublishedBook edition, string? scenario,
        IEnumerable<string> commands, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var save = PreviewNavigation.Open(edition, edition.StartReading(scenario));
        int depth = 0;
        foreach (var command in commands)
        {
            if (++depth > MaximumDepth || string.IsNullOrWhiteSpace(command) || command.Length > 600)
                throw new ArgumentException("Supply at most 320 preview commands of 1–600 characters.");
            save = await PlayAsync(edition, save, command, token);
        }
        return Reload(save);
    }

    // Preserve chapter and character controls as explicit clicks. Removed menu
    // items can still be tried by their exact eligible wording through preview.
    internal static async Task<SavedRun> PlayAsync(PublishedBook edition, SavedRun save, string command,
        CancellationToken token, bool allowCustom = false)
    {
        token.ThrowIfCancellationRequested();
        var available = StoryEngine.Available(edition.Book, save.State);
        var action = available.FirstOrDefault(a => a.Id == command) ??
            available.FirstOrDefault(a => a.Label == command);
        if (action == null && !allowCustom)
            throw new InvalidOperationException("The selected action is unavailable on this route.");
        var cut = action == null ? null : FirstSegment(edition, save);
        var intervention = cut != null && cut.Choices.Concat(cut.Viewpoints).Any(c => c.Id == action!.Id)
            ? cut.AfterParagraph : null;
        var click = action != null && (intervention != null || ReadingControls.Navigation(action) ||
            save.Moments[^1].Menu?.Any(c => c.Id == action.Id) == true ||
            ReaderTurn.OffersViewpoint(edition, save, action.Id));
        var next = await PreviewNavigation.AdvanceAsync(edition, save, click ? action!.Id : null,
            click ? null : action?.Label ?? command, () => null, intervention: intervention);
        if (action != null && next.State.Turns[^1].ActionId != action.Id)
            throw new InvalidOperationException("The selected command resolved to a different action.");
        return next;
    }

    private static SourceSegment? FirstSegment(PublishedBook edition, SavedRun save) =>
        edition.Scene(save.State.SceneId).Interventions.Count == 0 ? null :
            SourceReading.Segments(edition, save, PassageLayout.Current(edition.Book, save)).FirstOrDefault();

    // Keep source order within a change. A detour that merely renumbered
    // the same experiences must not create a new outlook.
    internal static IEnumerable<string> VisibleOutlook(PublishedBook edition,SavedRun save,
        IReadOnlyList<OutlookNote>? notes=null)
    {
        if (FirstSegment(edition,save)?.AfterParagraph != null) return [];
        return (notes ?? PerspectiveTimeline.Review(edition,save).Outlook).Select(n => JsonSerializer.Serialize(
            new { n.Topic,n.Other,n.Summary,Moments=n.Moments.Select(m => new { m.Chapter,m.Label,m.Text }) }));
    }

    // Compare the reader's descriptions, never private scores, item identities
    // or the raw clock. Only category names leave this comparison.
    private static Dictionary<string, string[]> VisibleContext(BookEdition book, Scene scene, Reading reading)
    {
        var facts = FactVisibility.ForPrompt(book, scene, reading).ToArray();
        bool Safe(string line) => PassageSafety.Allows(book, scene, reading, line);
        static string[] Labels(IEnumerable<string> lines) =>
            lines.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var knowledge = facts.Where(f => f.Kind is "knowledge" or "clue")
            .Select(f => f.Label).Concat(CharacterReality.Visible(book, scene, reading))
            .Concat(reading.CharacterMemories.AsEnumerable().Reverse().Where(m => m.CharacterId == scene.ViewpointId &&
                (m.Topic != null || m.Kind is "observed-detail" or "event-observation" or "character-detail" or "fixture-observation"))
                .Take(128).Where(m => KnowledgeHistory.Current(reading, m) &&
                    !CharacterReality.Masked(scene, reading, m.SubjectId) && Safe(m.Item))
                .Select(m => m.Item));
        var relationships = facts.Where(f => f.Relationship is { } r && !CharacterReality.Masked(scene, reading, r.To))
            .Select(f => f.Label).Where(Safe);
        var conditions = Situations.Visible(book, scene, reading, limit: 32)
            .Concat(SceneContinuity.VisibleConditions(book, scene, reading)).Where(Safe);
        // Two identical objects still count as two. Ignore their generated IDs
        // and the order in which they were acquired.
        var inventory = facts.Where(f => f.Kind == "item").Select(f => f.Label)
            .Concat(SceneObservation.VisibleInventory(scene, reading)).Where(Safe);
        return new(StringComparer.Ordinal)
        {
            ["knowledge"] = Labels(knowledge),
            ["social context"] = Labels(relationships.Concat(SocialDynamics.Visible(book, scene, reading))),
            ["development"] = Labels(CharacterGrowth.Visible(book, scene, reading)),
            ["time"] = Labels(StoryTime.Visible(book, scene, reading).Take(32).Where(Safe)),
            ["conditions"] = Labels(conditions.Concat(Embodiment.Visible(book, scene, reading))),
            ["possessions"] = inventory.Order(StringComparer.Ordinal).ToArray()
        };
    }

    private static StoryAction[] Actions(PublishedBook edition, Scene scene, SavedRun run, out ChoiceCard[] menu)
    {
        var book = edition.Book;
        // Generated question IDs can contain a private revision or topic.
        // Compare stable authored IDs only, within the current passage.
        var authored = scene.Actions.Select(a => a.Id).Concat(book.Rules.Select(r => r.Action.Id))
            .ToHashSet(StringComparer.Ordinal);
        var segment = FirstSegment(edition, run);
        if (segment != null) authored.IntersectWith(segment.Choices.Select(c => c.Id));
        var actions = StoryEngine.Available(book, run.State).Where(a => authored.Contains(a.Id) &&
            !ReadingControls.Utility(a) && !a.IsIncidental && PassageSafety.Allows(book, scene, run.State, a.Label))
            .ToArray();
        var shown = segment?.Choices ?? run.Moments[^1].Menu ?? [];
        menu = shown.Where(c => actions.Any(a => a.Id == c.Id && a.Label == c.Label)).ToArray();
        return actions;
    }

    private static async Task<(MatchedOpportunity Probe, SavedRun? Outcome)> ProbeAsync(
        PublishedBook edition, int step, string id, string branch,
        SavedRun allowed, SavedRun denied, ChoiceCard[] shown, CancellationToken token)
    {
        bool applied = false, rejected = false, restored = false;
        string? label = null;
        SavedRun? outcome = null;
        try
        {
            var result = await PlayAsync(edition, Reload(allowed), id, token);
            applied = result.State.Turns[^1].ActionId == id;
            if (applied)
            {
                label = result.State.Turns[^1].Label;
                restored = SameAfterReload(result, out outcome);
            }
        }
        catch (InvalidOperationException) { }
        token.ThrowIfCancellationRequested();
        try
        {
            await PreviewNavigation.AdvanceAsync(edition, Reload(denied), id, null, () => null);
        }
        catch (InvalidOperationException)
        {
            rejected = !StoryEngine.Available(edition.Book, denied.State).Any(a => a.Id == id);
        }
        return (new(step, id, branch, applied, rejected)
        {
            Label = label,
            OutcomeRestored = restored,
            Offered = shown.Any(c => c.Id == id && c.Label == label)
        }, outcome);
    }

    internal static SavedRun Reload(SavedRun run) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run, JsonSerializerOptions.Web),
            JsonSerializerOptions.Web) ?? throw new InvalidDataException("The preview could not be restored.");

    internal static bool SameAfterReload(SavedRun run) => SameAfterReload(run, out _);

    private static bool SameAfterReload(SavedRun run, out SavedRun restored)
    {
        restored = Reload(run);
        return restored.State.SceneId == run.State.SceneId && restored.State.Revision == run.State.Revision &&
            restored.State.Minute == run.State.Minute && restored.State.Facts.SequenceEqual(run.State.Facts) &&
            restored.State.Turns.LastOrDefault()?.ActionId == run.State.Turns.LastOrDefault()?.ActionId &&
            restored.State.Turns.LastOrDefault()?.Passage == run.State.Turns.LastOrDefault()?.Passage &&
            restored.Moments[^1].Text == run.Moments[^1].Text &&
            restored.Moments[^1].HasSameSavedMenu(run.Moments[^1]);
    }
}
