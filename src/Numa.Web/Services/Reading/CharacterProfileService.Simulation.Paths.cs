using Numa.BookStudio;
using Numa.Core;

namespace Numa.Web.Services;

internal enum SimulationStrategy { Same, Ranked, Alternative, Continue, Pause }

internal sealed record SimulationStep(int Chapter, int Destination, string Choice, string Outcome, string? Wording,
    string Why, IReadOnlyList<string> Offered, string ActionId, string SceneId)
{
    internal IReadOnlyList<SimulationMetric> Projected { get; init; } = [];
    internal int? Unfinished { get; init; }
}

internal sealed record SimulationPath(SimulationStrategy Strategy, int ChaptersAhead, IReadOnlyList<SimulationStep> Steps,
    string Stop, string Reason);

internal sealed partial class CharacterProfileService
{
    private sealed record Move(ChoiceCard Card, StoryAction Action, Scene Destination, ChoicePage? Page);
    private sealed record PreviewMenu(Move[] Choices, Move? Forward, ChoicePage? EndPage);

    // The preview can inspect the remaining text, but a choice must be in
    // both the reader's offered menu and its current, legal passage window.
    // The ordinary continue button is separate from the four suggestions.
    private static PreviewMenu PublicMenu(PublishedBook edition, SavedRun reading, ProfileCast identities)
    {
        var book = edition.Book;
        var state = reading.State;
        var current = reading.Moments[^1];
        var scene = edition.Scene(state.SceneId);
        if (current.Detour != null || scene.ReplyReturn != null || !ReaderIntentions.Available(scene, state) ||
            PovChoices.IsPicker(book, scene)) return new([], null, null);
        var pool = StoryEngine.Available(book, state);
        var windows = ChoicePage.Project(edition, reading, pool);
        var authored = edition.Metadata.ChoiceWindows?.GetValueOrDefault(scene.Id);
        int length = ChoiceWindow.WordCount(current.Text);
        ChoicePage? end = windows == null || length == 0 ? null : new(length - 1, length);
        Move? Option(StoryAction action, ChoiceCard card)
        {
            var destination = action.To == null ? scene : book.FindScene(action.To);
            if (destination == null || destination.ViewpointId != scene.ViewpointId ||
                destination.HistoryScope != scene.HistoryScope || destination.Chapter < scene.Chapter ||
                identities.IdFor(scene.ViewpointId, destination.Chapter) != identities.IdFor(scene.ViewpointId, scene.Chapter))
                return null;
            var page = end;
            if (windows?.GetValueOrDefault(action.Id) is { } window)
            {
                if (!window.Overlaps(0, length)) return null;
                int first = Math.Max(0, window.FirstWord - 1), last = Math.Min(length, window.LastWord ?? length);
                if (!window.Overlaps(first, last)) return null;
                page = new(first, last);
            }
            // A standalone local reply can replace the opening entirely.
            // A window that cannot be located in the new text is unavailable.
            else if (authored?.ContainsKey(action.Id) == true) return null;
            return new(card, action, destination, page);
        }

        var menu = current.Menu ?? MenuComposer.Local(edition, state);
        var moves = new List<Move>();
        foreach (var card in menu.Take(StoryEngine.MaximumSuggestions))
        {
            var action = pool.FirstOrDefault(a => a.Id == card.Id);
            if (action == null || action.IsReaderControl || ReadingControls.Utility(action) ||
                action.Label != card.Label || !PassageSafety.Allows(book, scene, state, card.Label)) continue;
            if (Option(action, card) is { } move) moves.Add(move);
        }
        Move? next = null;
        if (pool.FirstOrDefault(ReadingControls.Continue) is { To: { } to } forward &&
            book.FindScene(to) is { } target && target.Id != scene.Id)
        {
            var label = target.Ending ? "Finish reading" : $"Continue to chapter {target.Chapter}";
            next = Option(forward, new(forward.Id, ReadingControls.ContinueLabel(forward, pool, label)));
        }
        return new([..moves], next, end);
    }

    private static async Task<SimulationPath> FollowAsync(Scenario context, ReaderTurn runner, SimulationInput input,
        SimulationStrategy strategy, SavedRun after, PreviewMenu menu, string outcome, string? wording,
        CancellationToken token)
    {
        var edition = context.Edition;
        var book = edition.Book;
        var opening = edition.Scene(context.Row.Save.State.SceneId);
        int horizon = input.ChaptersAhead;
        long limit = (long)opening.Chapter + horizon;
        int budget = 2 * horizon + 2;
        var steps = new List<SimulationStep>(budget);
        var seen = new HashSet<(string Scene, string Action)>();
        SimulationStep Inspect(SimulationStep step, Reading state)
        {
            var profile = context.Scene;
            bool Same(string id) => context.Identities.IdFor(id, profile.Chapter) ==
                context.Identities.IdFor(id, step.Destination);
            // A new holder of the same role has a separate timeline.
            if (!Same(profile.ActorId) || profile.TargetId != null && !Same(profile.TargetId)) return step;
            var active = ProfileTimeline.Active(book, state, profile.ActorId, profile.TargetId);
            var metrics = input.Changes.Select(c => context.Scene.Metrics.First(m => m.Trait.Key == c.Trait))
                .Select(m => new SimulationMetric(m.Trait, m.Trait.Directed ?
                    active.Directed(m.Trait.Key) : active.Personal(m.Trait.Key))).ToArray();
            return step with
            {
                Projected = metrics,
                Unfinished = profile.TargetId == null ? null :
                    ProfileTimeline.Intentions(book, state, profile.ActorId, profile.TargetId)
                        .Count(p => p.Status is "pending" or "ready")
            };
        }
        var first = after.State.Turns[^1];
        var initial = edition.Scene(after.State.SceneId);
        steps.Add(Inspect(new(opening.Chapter, initial.Chapter, first.Label, outcome, Clip(wording), "Your test input.",
            [], first.ActionId, initial.Id), after.State));
        seen.Add((opening.Id, first.ActionId));
        var acted = new HashSet<string>();
        if (input.ActionId != null) acted.Add(opening.Id);

        SimulationPath Stop(string kind, string reason) => new(strategy, horizon, steps.ToArray(), kind, reason);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var state = after.State;
            var scene = edition.Scene(state.SceneId);
            if (scene.Ending) return Stop("ending", $"Reached an ending in chapter {scene.Chapter}.");
            if (scene.Chapter >= limit) return Stop("horizon", $"Reached the requested limit at chapter {scene.Chapter}.");
            if (steps.Count >= budget) return Stop("bounded", $"Stopped at the {budget}-turn limit for this preview.");
            if (scene.ViewpointId != opening.ViewpointId || scene.HistoryScope != opening.HistoryScope ||
                after.Moments[^1].Detour != null || !ReaderIntentions.Available(scene, state) ||
                scene.ReplyReturn != null || CharacterReality.Interrupted(state))
                return Stop("uncertain", "The next encounter needs a reader decision or a different viewpoint.");
            if (ActionTiming.SelectedActionId(state.Turns[^1]) != state.Turns[^1].ActionId)
                return Stop("uncertain", "An interruption requires a new decision.");

            var available = menu.Choices.Where(m => !seen.Contains((scene.Id, m.Action.Id))).ToArray();
            if (available.Any(m => m.Action.Participation != null || m.Action.ParticipationRequires != null))
                return Stop("uncertain", "The reader must decide whether to participate.");
            int count = available.Length + (menu.Forward == null ? 0 : 1);
            if (strategy == SimulationStrategy.Pause && count > 1)
                return Stop("uncertain", $"The reader has {count} possible choices. No choice was assumed.");

            // Both branches get the same opening. Thereafter the strategy
            // selects at most one local decision per visit before moving on.
            Move? move;
            string why;
            if (strategy == SimulationStrategy.Continue || available.Length == 0 ||
                acted.Contains(scene.Id) && menu.Forward != null)
            {
                move = menu.Forward;
                why = "Follow the ordinary chapter link.";
            }
            else
            {
                if (acted.Contains(scene.Id))
                    available = available.Where(m => m.Destination.Id != scene.Id).ToArray();
                if (strategy == SimulationStrategy.Alternative && available.Length > 1)
                {
                    move = available[1];
                    why = "Take the second eligible suggestion.";
                }
                else
                {
                    move = available.FirstOrDefault();
                    why = available.Length == 1 ? "Take the remaining eligible suggestion." : "Take the top eligible suggestion.";
                }
            }
            if (move == null)
                return Stop("uncertain", strategy == SimulationStrategy.Continue
                    ? "There is no ordinary chapter link for this viewpoint."
                    : "No new eligible way forward in the remaining passage. The reader must choose how to proceed.");
            if (move.Destination.Chapter > limit)
                return Stop("horizon", "The next move would go beyond the selected chapter limit.");
            if (!seen.Add((scene.Id, move.Action.Id)))
                return Stop("bounded", "The next move would repeat a step already tried in this scene.");
            acted.Add(scene.Id);

            var before = after;
            var submission = new TurnSubmission(Guid.Empty, state.Revision, move.Action.Id, false, null, null);
            // Return to the circuit between local turns so closing or
            // cancelling a long preview can interrupt it without a write.
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            try
            {
                after = await runner.AdvanceAsync(edition, before, submission, null, page: move.Page, token: token);
            }
            catch (InvalidOperationException)
            {
                return Stop("unavailable", "The reader could no longer verify the next offered choice.");
            }
            var receipt = after.State.Turns[^1];
            var destination = edition.Scene(after.State.SceneId);
            if (receipt.FromSceneId != scene.Id || receipt.Revision != state.Revision + 1 ||
                ActionTiming.SelectedActionId(receipt) != move.Action.Id || destination.ViewpointId != opening.ViewpointId ||
                destination.HistoryScope != opening.HistoryScope || destination.Chapter > limit ||
                context.Identities.IdFor(destination.ViewpointId, destination.Chapter) !=
                    context.Identities.IdFor(opening.ViewpointId, opening.Chapter))
                return Stop("uncertain", "The turn left the verified viewpoint or chapter range.");

            var reply = SocialDynamics.Transcript(after.State);
            string result = ActionTiming.SelectedActionId(receipt) != receipt.ActionId ? "Interrupted" :
                reply != null ? Outcome(reply) : destination.Ending ? "Ending" :
                destination.Id != scene.Id ? destination.Title : "Action taken";
            var text = reply?.Detail ?? (move == menu.Forward ? null : receipt.Passage);
            var visible = after.Moments[^1].JournalText;
            if (text != null && !visible.Contains(text, StringComparison.Ordinal)) text = null;
            steps.Add(Inspect(new(scene.Chapter, destination.Chapter, move.Card.Label, result, Clip(text), why,
                menu.Choices.Select(c => c.Card.Label).ToArray(), move.Action.Id, destination.Id), after.State));
            menu = PublicMenu(edition, after, context.Identities);
        }

        static string? Clip(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            if (line.Length <= 240) return line;
            int end = line.LastIndexOf(' ', 239);
            return line[..(end < 120 ? 239 : end)].TrimEnd() + "…";
        }
    }
}
