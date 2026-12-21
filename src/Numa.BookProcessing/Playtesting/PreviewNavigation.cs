using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Preview retains the engine state and enough recent displayed moments for the narrator and sound director.
public static class PreviewNavigation
{
    private const int RecentLimit = 48;
    public static SavedRun Open(PublishedBook book, Reading state)
    {
        var scene = book.Scene(state.SceneId);
        var opening = Snapshot(scene.Title, ReaderActions.Opening(scene,state), scene, scene.ViewpointId, state, null, MenuComposer.Local(book, state));
        return new(state, book.Digest, [CharacterReading.Open(book, state, opening)], []);
    }

    public static async Task<SavedRun> AdvanceAsync(PublishedBook book, SavedRun save, string? actionId, string? input,
        Func<StoryWriter?> writerForRequest, string? dialogueTarget = null,int? intervention = null, string? mode = null,
        bool environment = false,int? sourcePart=null,ILocalActionInterpreter? localInterpreter=null)
    {
        var request = input?.Trim();
        if (request is { Length: 0 or > 600 }) throw new InvalidOperationException("Use 1–600 characters for your action.");

        StoryWriter? WriterForDetour(SavedRun reading, string? action, string? text)
        {
            if (ReaderDetours.WantsChapter(reading, action, text)) return writerForRequest();
            // Generated choices and returning to the book remain usable without a provider.
            if (text is null) return null;
            return ReaderDetours.HasOffScriptSequence(reading) || reading.Moments[^1].Detour?.Choices.All(choice =>
                !choice.Label.Equals(text, StringComparison.OrdinalIgnoreCase)) == true &&
                text.ToLowerInvariant() is not ("return" or "return to the story" or "go back") ? writerForRequest() : null;
        }

        var submission = new TurnSubmission(default, save.State.Revision, actionId,
            ReaderTurn.OffersViewpoint(book, save, actionId), dialogueTarget, intervention)
        {
            DialogueMode = mode, ChangeEnvironment = environment, SourcePart = sourcePart
        };
        var turn = new ReaderTurn(writerForRequest, (edition, state, _) => Task.FromResult(MenuComposer.Local(edition, state)),
            WriterForDetour, localInterpreter: localInterpreter);
        return Compact(await turn.AdvanceAsync(book, save, submission, request));
    }

    private static Moment Snapshot(string label, string text, Scene scene, string actor, Reading state, string? request, List<ChoiceCard> menu) =>
        new(label, scene.Id, scene.Location, scene.Chapter, state.Minute, [], text, PassageLayout.Illustration(scene,state), request, "authored", menu, actor)
        { ArrivalIndex=SceneContinuity.ArrivalIndex(scene,state), ChangedClaims=SceneContinuity.ChangedClaims(scene,state) };

    private static SavedRun Compact(SavedRun run)
    {
        var last = run.Moments[^1];
        // Keep whether a proposal was made for the engine's offer cooldown and preserve detour titles for sound continuity.
        var prior = run.Moments.SkipLast(1).TakeLast(RecentLimit - 1).Select(m => m with
        {
            Text = m.JournalText.Length <= 1000 ? m.JournalText : m.JournalText[..500] + " … " + m.JournalText[^500..],
            ReadThrough = null,
            // Keep the labels paired with the next turn's offered IDs. A cut
            // or detour can have its own menu in place of the passage's menu.
            Menu = m.ReadThrough is null && m.Detour is null &&
                m.Menu is { Count: > 0 and <= StoryEngine.MaximumSuggestions } ? m.Menu : null,
            Facts = [],
            PersonalItems = null,
            CharacterMemories = null,
            CharacterBeliefs = null,
            CharacterTraits = null,
            GeneratedSpeech = null,
            Detour = m.Detour is null ? null : new(m.Detour.Title, m.Detour.Location, "", []),
            OfferedDetour = m.OfferedDetour is null ? null : new(m.OfferedDetour.Title, "", "", [])
        });
        // The deterministic engine uses the IDs of all visited turns, and checks its revision against
        // their count. Once a preview turn ages out, keep those IDs while dropping its display-only text.
        var state = run.State;
        if (state.Turns.Count > RecentLimit)
        {
            var turns = state.Turns.ToList();
            var expired = turns.Count - RecentLimit - 1;
            turns[expired] = turns[expired] with { Passage = "", Label = "", Location = "" };
            state = state with { Turns = turns };
        }
        return run with { State = state, JournalArrivalMinute = run.Moments.Count > RecentLimit ? run.SceneArrivalMinute() : null,
            Moments = [.. prior, last with { Facts = [], PersonalItems = null, CharacterMemories = null, CharacterBeliefs = null, CharacterTraits = null }] };
    }
}
