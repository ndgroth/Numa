using Numa.Core;

namespace Numa.Web.Services;

public sealed record DecisionReplay(int ThroughTurn, int? DifferenceTurn, string Summary,
    IReadOnlyList<string> Changes, bool Complete);

public sealed partial class DecisionJournal
{
    private const int ReplayLimit = 128;

    // Both paths start immediately before the selected decision. Replay the
    // original as a control, so an old or irreproducible turn cannot be mistaken
    // for a consequence of changing the choice.
    public async Task<DecisionReplay> CompareAsync(int turn, int alternativeIndex, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (Transition(turn) is not { } first || first.Number != turn ||
            !ReadingContext.IsDecision(book, first.Origin, first.Before, first.After, first.Turn) ||
            AlternativeCards(book, first.Origin, first.Before, first.Turn).ElementAtOrDefault(alternativeIndex) is not { } card ||
            save.State.Turns.Count != save.State.Revision || published.Digest != save.EditionDigest)
            return new(0, null, "Reopen the journal and choose one of the saved alternatives.", [], false);

        var original = ReaderLibrary.ForkSnapshot(save, turn - 1);
        var alternative = original;
        var reader = new ReaderTurn(() => null, (edition, state, _) => Task.FromResult(MenuComposer.Local(edition, state)),
            (_, _, _) => null);
        int through = turn - 1;
        int? difference = null;
        var changes = new Dictionary<string, int>(StringComparer.Ordinal);
        DecisionReplay Result(string summary, bool complete = false) => new(through, difference, summary,
            changes.Select(change => $"Turn {change.Value} · {change.Key}").ToArray(), complete);
        var last = save.State.Revision;
        for (int index = turn; index <= last && index - turn < ReplayLimit; index++)
        {
            if ((index - turn) % 8 == 0) await Task.Yield();
            token.ThrowIfCancellationRequested();
            if (Transition(index) is not { } step || step.Number != index || step.Origin.ViewpointId != first.Origin.ViewpointId)
                return Result($"The same viewpoint could not be followed at turn {index}.");
            var selected = ActionTiming.SelectedActionId(step.Turn);
            if (step.Before.ReadThrough != null || step.Origin.Interventions.Count > 0 ||
                step.Before.Detour != null || step.After.Detour != null || step.After.Source != "authored" ||
                step.After.Sequence != null ||
                step.Turn.ContinuationOf == null && RecordedTurn.AuthoredAction(book, step.Origin, selected) == null ||
                step.Typed && !string.Equals(step.After.Request, step.Turn.Label, StringComparison.OrdinalIgnoreCase))
                return Result($"Turn {index} needs more than a saved book choice. The comparison stops here.");

            var replay = await RepeatAsync(reader, original, selected, step.Turn.Label, step.After.Request);
            if (replay == null || !MatchesSavedTurn(step, replay))
                return Result($"The original outcome at turn {index} could not be verified offline.");
            original = replay;
            token.ThrowIfCancellationRequested();

            var other = index == turn
                ? await RepeatAsync(reader, alternative, card.Id, card.Label, null)
                : await RepeatAsync(reader, alternative, selected, step.Turn.Label, step.After.Request);
            token.ThrowIfCancellationRequested();
            if (other == null)
            {
                // Disappearing from the four suggestions alone does not imply
                // that an action has become impossible.
                if (index > turn && step.After.Title == step.Turn.Label &&
                    !StoryEngine.Available(book, alternative.State).Any(a => a.Id == selected ||
                        string.Equals(a.Label.Trim(),step.Turn.Label.Trim(),StringComparison.OrdinalIgnoreCase)))
                {
                    difference ??= index;
                    return Result($"At turn {index}, “{step.After.Title}” would no longer be available.");
                }
                return Result($"The alternative path could not repeat turn {index} reliably.");
            }
            alternative = other;
            through = index;
            if (step.Destination.Ending && alternative.State.SceneId == original.State.SceneId &&
                step.Turn.ActionId != alternative.State.Turns[^1].ActionId &&
                (step.Turn.ContinuationOf != null || alternative.State.Turns[^1].ContinuationOf != null))
            {
                difference ??= index;
                return Result($"The choices lead to different endings at turn {index}.", index == last);
            }
            if (alternative.State.SceneId != original.State.SceneId)
            {
                difference ??= index;
                return Result($"The paths reach different passages at turn {index}.", index == last);
            }

            // Until the reader leaves a passage, even its first paragraph
            // could still be unread. A partial source segment has its own menu.
            if (index == last || step.After.ReadThrough != null || step.Destination.Interventions.Count > 0) continue;
            foreach (var category in Differences(original, alternative, index > turn))
            {
                difference ??= index;
                changes.TryAdd(category, index);
            }
        }
        if (through < last)
            return Result($"The comparison reached its limit of {ReplayLimit} turns. Later choices are unchecked.");
        if (through == turn)
            return Result("There are no later choices to repeat yet. The current passage is excluded.", true);
        return Result(difference == null
            ? $"The replay reached turn {through}. No further difference was visible in the completed passages."
            : $"The replay reached turn {through}. The first visible change was at turn {difference}.", true);
    }

    private async Task<SavedRun?> RepeatAsync(ReaderTurn reader, SavedRun run, string id, string label, string? request)
    {
        var scene = published.Scene(run.State.SceneId);
        var available = StoryEngine.Available(book, run.State);
        if (available.FirstOrDefault(a => a.Id == id && a.Label == label) is not { } action ||
            action.ContinuationOf == null && RecordedTurn.AuthoredAction(book, scene, id) == null ||
            request != null && StoryEngine.MatchAction(available, request) != id) return null;
        var related = request == null && !ReadingControls.PassageLink(action) &&
            run.Moments[^1].Menu?.Any(c => c.Id == id && c.Label == label) != true;
        var submission = new TurnSubmission(default, run.State.Revision, request == null ? id : null, false, null, null)
            { RelatedLabel = related ? label : null };
        try
        {
            var next = await reader.AdvanceAsync(published, run, submission, request);
            return ActionTiming.SelectedActionId(next.State.Turns[^1]) == id && next.Moments[^1].Source == "authored"
                ? next : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    private static bool MatchesSavedTurn(RecordedTurn step, SavedRun replay)
    {
        var result = replay.State.Turns[^1];
        var moment = replay.Moments[^1];
        return result.Revision == step.Number && result.ActionId == step.Turn.ActionId &&
            result.FromSceneId == step.Turn.FromSceneId && result.SceneId == step.Turn.SceneId &&
            result.Label == step.Turn.Label && result.Minute == step.Turn.Minute && result.Passage == step.Turn.Passage &&
            result.Wear == step.Turn.Wear && result.ContinuationOf == step.Turn.ContinuationOf &&
            (step.Turn.OfferRevision == null || result.OfferRevision == step.Turn.OfferRevision) &&
            (result.Response?.Matches(step.Turn.Response) ?? step.Turn.Response == null) &&
            moment.Minute == step.After.Minute && moment.Text == step.After.Text && moment.Title == step.After.Title &&
            moment.Facts.SequenceEqual(step.After.Facts) && moment.HasSameSavedMenu(step.After);
    }

    private IEnumerable<string> Differences(SavedRun original, SavedRun alternative, bool later)
    {
        // Different immediate replies to two different choices are expected.
        // Compare wording only after repeating the very same later action.
        IEnumerable<(string? Speaker, string Text, bool Correspondence)> Passage(SavedRun run) =>
            PassageLayout.Current(book, run).Select(b => (b.Speaker, b.Text, b.IsCorrespondence));
        if (later && !Passage(original).SequenceEqual(Passage(alternative))) yield return "The passage changes";
        if (original.State.Minute != alternative.State.Minute) yield return "The elapsed time changes";
        if (!(original.Moments[^1].Menu ?? []).Select(c => c.Label)
            .SequenceEqual((alternative.Moments[^1].Menu ?? []).Select(c => c.Label)))
            yield return "The suggestions change";

        IReadOnlyList<ReadingChange> Visible(SavedRun run)
        {
            var scene = published.Scene(run.State.SceneId).At(run.State);
            var facts = ReadingContext.VisibleFacts(book, scene, run.State);
            return ReadingContext.LatestChanges(book, run, scene, facts);
        }
        var changes = Visible(original).ToHashSet();
        changes.SymmetricExceptWith(Visible(alternative));
        foreach (var change in changes)
            yield return change.Group switch
            {
                "Discovered" => "What you discover changes",
                "Acquired" or "No longer carrying" => "What you carry changes",
                _ => change.Group
            };
    }
}
