using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Web.Services;

internal sealed record SimulationMetric(ProfileCharacteristic Trait, int? Current);
internal sealed record SimulationScene(string Title, int Chapter, int Minute, int Turn, string Viewpoint,
    string ActorId, string Actor, string? TargetId, string? Target, string? ContactId, bool AdjustListener,
    IReadOnlyList<DialoguePartner> Contacts, IReadOnlyList<ChoiceCard> Actions, IReadOnlyList<SimulationMetric> Metrics,
    long AuthorRevision, NarrativeFreedom Freedom)
{
    internal DialoguePartner? Contact => Contacts.FirstOrDefault(p => p.Id == ContactId);
}
internal sealed record SimulationAdjustment(string Trait, int Value);
internal sealed record SimulationInput(string? ContactId, bool AdjustListener, long AuthorRevision,
    string? ActionId, string? Words, string? Mode, IReadOnlyList<SimulationAdjustment> Changes,
    int ChaptersAhead = 1, SimulationStrategy CurrentStrategy = SimulationStrategy.Ranked,
    SimulationStrategy TrialStrategy = SimulationStrategy.Same, bool CarryForward = false);
internal sealed record SimulationChoice(string Label, int? Weight);
internal sealed record SimulationResult(string? Wording, string Outcome, ProfileReaction? Reaction,
    SimulationInsights Insights, IReadOnlyList<SimulationChoice> Ranked,
    IReadOnlyList<ChoiceCard> Next, IReadOnlyList<ProfileEffect> Effects, bool Completed = true)
{
    internal SimulationPath? Path { get; init; }
}
internal sealed record SimulationPair(SimulationResult Current, SimulationResult Adjusted);
public sealed record SimulationInsights(ProfilePsychology Psychology, string Actor, string? Target);
public sealed record SimulationDraft(ProfilePoint Point, int Revision, long AuthorRevision);

internal sealed partial class CharacterProfileService
{
    internal const int SimulationLimit = 6;

    private sealed record Scenario(SimulationScene Scene, StoredRun Row, PublishedBook Edition, Cast Cast,
        ProfileCast Identities);

    internal async Task<SimulationScene> OpenSimulationAsync(Guid id, int revision, string? preferred,
        string? contact, bool adjustListener, CancellationToken token) =>
        (await ScenarioAsync(id, revision, preferred, contact, adjustListener, token)).Scene;

    private async Task<Scenario> ScenarioAsync(Guid id, int revision, string? preferred,
        string? contact, bool adjustListener, CancellationToken token)
    {
        var owner = await access.OwnerAsync(token);
        var row = await store.GetAsync(owner, id, last, token);
        if (row.Revision != revision) throw new InvalidOperationException("This reading changed. Reopen the profile.");
        var editor = await profiles.OpenAsync(catalog.For(row.Save), token);
        var edition = editor.Edition;
        var book = edition.Book;
        var state = row.Save.State;
        var scene = edition.Scene(state.SceneId).At(state);
        if (row.Save.Moments[^1].Detour != null || !ReaderIntentions.Available(scene, state) ||
            PovChoices.IsPicker(book, scene) || scene.ReplyReturn != null)
            throw new InvalidOperationException("Open a live character scene to simulate a turn.");
        var cast = Cast.For(edition, row.Save);
        var contacts = DialoguePartner.For(scene).Where(p => p.CanSpeak).ToArray();
        string Role(DialoguePartner p) => CharacterReality.Contact(scene, p.Id);
        var person = contact == null
            ? contacts.FirstOrDefault(p => Role(p) == preferred) ?? contacts.FirstOrDefault()
            : contacts.FirstOrDefault(p => p.Id == contact) ??
                throw new InvalidOperationException("That contact is no longer available.");
        string? other = person == null ? null : Role(person);
        string viewpoint = scene.ViewpointName ?? cast.Names.GetValueOrDefault(scene.ViewpointId) ?? "Viewpoint";
        adjustListener &= person != null;
        string actor = adjustListener ? other! : scene.ViewpointId;
        string? target = adjustListener ? scene.ViewpointId : other;
        cast.Validate(actor, target);
        var active = ProfileTimeline.Active(book, state, actor, target);
        var metrics = ProfileCharacteristic.Defaults.Where(t => !t.Directed || target != null)
            .Select(t => new SimulationMetric(t, t.Directed ? active.Directed(t.Key) : active.Personal(t.Key))).ToArray();

        // A preview can use an offered choice only while it is still eligible
        // for the original viewpoint. Keep other routes and reader controls out.
        var actions = PublicMenu(edition, row.Save, editor.Cast).Choices.Select(c => c.Card).ToArray();
        last = row;
        return new(new(scene.Title, scene.Chapter, ProfileTimeline.Elapsed(book, state), state.Revision, viewpoint,
            actor, adjustListener ? person!.Name : viewpoint, target, adjustListener ? viewpoint : person?.Name,
            person?.Id, adjustListener, contacts, actions, metrics, editor.AuthorRevision, ReaderIntentions.Freedom(state)),
            row, edition, cast, editor.Cast);
    }

    internal async Task<SimulationPair> SimulateAsync(Guid id, int revision, SimulationInput input, CancellationToken token)
    {
        var context = await ScenarioAsync(id, revision, null, input.ContactId, input.AdjustListener, token);
        var scene = context.Scene;
        if (scene.AuthorRevision != input.AuthorRevision || scene.AdjustListener != input.AdjustListener ||
            scene.ContactId != input.ContactId)
            throw new InvalidOperationException("The profile or encounter changed. Reopen Simulation.");
        if (input.ChaptersAhead is < 1 or > 10 || !Enum.IsDefined(input.CurrentStrategy) ||
            input.CurrentStrategy == SimulationStrategy.Same || !Enum.IsDefined(input.TrialStrategy))
            throw new InvalidOperationException("Choose a strategy and a horizon of 1 to 10 chapters.");
        if (input.Changes.Count is < 1 or > SimulationLimit ||
            input.Changes.DistinctBy(c => c.Trait).Count() != input.Changes.Count)
            throw new InvalidOperationException($"Choose between 1 and {SimulationLimit} different traits.");
        if (input.ActionId == null)
        {
            if (input.Words is not { Length: > 0 and <= 600 } words || string.IsNullOrWhiteSpace(words) ||
                words.Any(char.IsControl) || scene.Contact?.Modes.Any(m => !m.Signal && m.Id == input.Mode) != true)
                throw new InvalidOperationException("Choose a spoken language and enter a single line of up to 600 characters.");
        }
        else if (input.Words != null || input.Mode != null || !scene.Actions.Any(c => c.Id == input.ActionId))
            throw new InvalidOperationException("Choose an eligible action from the current scene.");

        token.ThrowIfCancellationRequested();
        // Isolate both branches, including the mutable journal lists. The
        // immutable moments can be shared. No fork or temporary row is saved.
        var frozen = JsonSerializer.SerializeToUtf8Bytes(context.Row.Save.State);
        Reading Copy() => JsonSerializer.Deserialize<Reading>(frozen) ??
            throw new InvalidOperationException("Could not prepare this reading for simulation.");
        var trial = Copy();
        foreach (var change in input.Changes)
        {
            var metric = scene.Metrics.FirstOrDefault(m => m.Trait.Key == change.Trait) ??
                throw new InvalidOperationException("Choose a trait in the current profile.");
            var point = new ProfilePoint(scene.ActorId, metric.Trait.Directed ? scene.TargetId : null,
                change.Trait, scene.Chapter, scene.Minute, change.Value, Step: true,
                Duration: input.CarryForward ? ProfileDuration.FromHere : ProfileDuration.ChapterOnly);
            trial = WithEdit(trial, context.Cast, ProfileTimeline.BindToSource(context.Edition.Book, point), remove: false);
        }
        var current = await PreviewAsync(context, Copy(), input, input.CurrentStrategy, token);
        var adjusted = await PreviewAsync(context, trial, input,
            input.TrialStrategy == SimulationStrategy.Same ? input.CurrentStrategy : input.TrialStrategy, token);
        return new(current, adjusted);
    }

    private static async Task<SimulationResult> PreviewAsync(Scenario context, Reading state,
        SimulationInput input, SimulationStrategy strategy, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var scene = context.Scene;
        var book = context.Edition.Book;
        var insights = Insights(book, state, scene);
        var save = context.Row.Save with { State = state, Moments = [..context.Row.Save.Moments],
            Generation = null, LastSubmission = null };
        var menu = PublicMenu(context.Edition, save, context.Identities);
        var ranked = StoryEngine.Suggest(book, state).Select(a => a.Id).ToList();
        var weights = ProfileTimeline.ExplainChoices(book, state, menu.Choices.Select(a => a.Card.Id).ToArray());
        var suggestions = menu.Choices.OrderBy(c => ranked.IndexOf(c.Card.Id) is >= 0 and var position
            ? position : int.MaxValue).Select(c => new SimulationChoice(c.Card.Label,
            weights.GetValueOrDefault(c.Card.Id)?.Score)).ToArray();
        var first = menu.Choices.FirstOrDefault(c => c.Card.Id == input.ActionId);
        if (input.ActionId != null && first == null)
            return new(null, "The original choice is unavailable in this preview.", null, insights, suggestions, [], [], false);
        if (first?.Destination.Chapter > (long)scene.Chapter + input.ChaptersAhead)
            return new(null, "The choice would pass the chapter limit.", null, insights, suggestions, [], [], false);
        var submission = new TurnSubmission(Guid.Empty, context.Row.Revision, input.ActionId, false,
            input.ActionId == null ? scene.ContactId : null, null) { DialogueMode = input.Mode };
        // Use the ordinary delivery, action eligibility, rendering and audit
        // path with a local menu and no generation, discovery or assessment.
        var runner = new ReaderTurn(() => null, (edition, next, _) =>
            Task.FromResult(MenuComposer.Local(edition, next)), (_, _, _) => null);
        SavedRun after;
        try
        {
            after = await runner.AdvanceAsync(context.Edition, save, submission, input.Words,
                page: first?.Page ?? menu.EndPage, token: token);
        }
        catch (InvalidOperationException ex)
        {
            return new(null, ex.Message, null, insights, suggestions, [], [], Completed: false);
        }
        token.ThrowIfCancellationRequested();
        var next = after.State;
        var origin = context.Edition.Scene(state.SceneId);
        var destination = context.Edition.Scene(next.SceneId);
        if (destination.ViewpointId != origin.ViewpointId || destination.HistoryScope != origin.HistoryScope ||
            destination.Chapter < origin.Chapter || destination.Chapter > (long)origin.Chapter + input.ChaptersAhead ||
            context.Identities.IdFor(destination.ViewpointId, destination.Chapter) !=
                context.Identities.IdFor(origin.ViewpointId, origin.Chapter))
            return new(null, "The turn left this viewpoint or chapter range.", null, insights, suggestions, [], [], false);
        var response = SocialDynamics.Transcript(next);
        var receipt = next.Turns[^1];
        string outcome = response != null ? Outcome(response) : input.ActionId == null ? "No recorded reply" : receipt.Label;
        string? text = input.ActionId == null ? response?.Detail : receipt.Passage;
        if (input.ActionId == null && response == null)
        {
            if (receipt.Participation != null)
                (outcome, text) = (receipt.Label, receipt.Passage);
            else if (receipt.Speech is [{ Start: 0 } line, ..] && line.Length > 0 && line.Length < receipt.Passage.Length)
            {
                // A visible gesture can follow the spoken line without an
                // exchange transcript. Display only the recorded response.
                text = receipt.Passage[line.Length..].Trim();
                if (text.Length != 0) outcome = "Visible response";
            }
        }
        if (input.ActionId != null && response?.Detail is { Length: > 0 } reply && !receipt.Passage.Contains(reply, StringComparison.Ordinal))
            text = $"{text}\n\n{reply}";
        var changes = ProfileTimeline.RecentEffects(book, next)
            .Where(e => e.Revision == next.Revision && (e.ActorId == scene.ActorId || e.ActorId == scene.TargetId))
            .Take(6).ToArray();
        var nextMenu = PublicMenu(context.Edition, after, context.Identities);
        var path = await FollowAsync(context, runner, input, strategy, after, nextMenu, outcome, text, token);
        return new(text, outcome, response?.ProfileReaction, insights, suggestions,
            nextMenu.Choices.Select(c => c.Card).ToArray(), changes) { Path = path };
    }

    private static SimulationInsights Insights(BookEdition book, Reading state, SimulationScene scene) =>
        new(ProfileTimeline.Psychology(book, state, scene.ActorId, scene.TargetId), scene.Actor, scene.Target);
}
