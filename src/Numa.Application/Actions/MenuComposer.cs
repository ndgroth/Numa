using System.Text.Json;
using Numa.Core;

namespace Numa.Web.Services;

public sealed class MenuComposer(IStoryProvider provider, AiCreditAccess? creditAccess = null)
{

    public static List<ChoiceCard> Local(PublishedBook published, Reading state) =>
        Cards(StoryEngine.Suggest(published.Book,state));

    // Display and submission must agree on which saved decisions are still
    // available. Keep their order, including a separately reviewed detour.
    internal static List<ChoiceCard> Decisions(BookEdition book, Reading state, List<ChoiceCard> saved,
        IReadOnlyList<StoryAction> available)
    {
        var decisions = new List<ChoiceCard>(StoryEngine.MaximumSuggestions);
        foreach (var card in saved)
        {
            if (decisions.Count == StoryEngine.MaximumSuggestions) break;
            var current = card;
            if (card.Id != ReaderDetours.FollowDetour)
            {
                var action = available.FirstOrDefault(a => a.Id == card.Id) ?? ReaderActions.SavedQuestion(available,card);
                if (action == null || ReadingControls.Utility(action)) continue;
                if (action.ContinuationOf != null && action.Label != card.Label)
                    current = ChoiceCard.From(action);
                else if (action.Id != card.Id || card.ReplyRecipientId != action.ReplyRecipientId ||
                    card.ReplyAgreementOrigin != action.ReplyAgreementOrigin)
                    current = card with { Id = action.Id, ReplyRecipientId = action.ReplyRecipientId,
                        ReplyAgreementOrigin = action.ReplyAgreementOrigin };
            }
            if (!decisions.Any(c => c.Id == current.Id || c.Label == current.Label)) decisions.Add(current);
        }
        bool Inspection(ChoiceCard card) => book.Inspections.ContainsKey(card.Id);
        if (decisions.Count == saved.Count && !(decisions.Count(Inspection) > 1 &&
            available.Any(a => EncounterChoices.IsResponse(a) && !decisions.Any(c => c.Id == a.Id)))) return decisions;
        foreach (var action in StoryEngine.Suggest(book,state))
        {
            // Suggestions consider the whole scene. A page may expose fewer actions.
            if (!available.Any(a => a.Id == action.Id) || decisions.Any(c => c.Id == action.Id || c.Label == action.Label))
                continue;
            if (decisions.Count < StoryEngine.MaximumSuggestions)
                decisions.Add(ChoiceCard.From(action));
            else if (EncounterChoices.IsResponse(action) && decisions.Count(Inspection) > 1)
                decisions[decisions.FindLastIndex(Inspection)] = ChoiceCard.From(action);
        }
        return decisions;
    }

    // The current submission is the only trigger. A custom turn in the
    // history never makes an ordinary choice, fork or fresh start billable.
    public async Task<List<ChoiceCard>> GenerateAsync(PublishedBook published, Reading state, string? prompt = null)
    {
        if (state.Revision == 0 || state.Turns.LastOrDefault()?.Interior is { Kind:not "acted" } ||
            !ReaderActions.IsStoryPrompt(prompt) ||
            creditAccess is not null || !provider.Enabled)
            return Local(published,state);
        var book = published.Book;
        var scene = published.Scene(state.SceneId);
        // The menu is saved before the reader reaches the first marker. Rank
        // only end-of-section actions, without sending unread text to a model.
        if (scene.Interventions.Count > 0) return Local(published,state);
        var legal = StoryEngine.MenuPool(book, state);
        if (legal.Count <= 1) return Cards(legal);
        if (PovChoices.IsPicker(book, scene)) return Cards(legal.Take(StoryEngine.MaximumSuggestions));
        if (ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful ||
            state.Turns.LastOrDefault()?.ActionId is "reader:instruction" or WorldStudy.ActionId ||
            ReaderIntentions.Visible(book,scene,state,legal).Any(c=>c.ReadyAction!=null) ||
            book.ResponseIndex is { } responses && legal.Any(a => responses.IsOpportunity(scene, a)) ||
            legal.Count > 64 ||
            legal.Any(a => a.ContinuationOf != null || a.AfterReaction != null || a.AfterInterior != null || a.IsInterior || a.ExchangeRequires!=null ||
                a.Interaction?.ExchangeFollowUp==true ||
                a.Participation != null || a.ParticipationRequires != null || Wardrobe.RecalledChoice(scene,a) ||
                a.IsReplyFollowUp || a.Topic is not null || a.Quiet || StoryEvents.IsTimely(book,scene,state,a)) ||
            book.NarrativeStyle?.Voice is not null)
            return Cards(StoryEngine.Suggest(book, state));

        var places = state.Turns.TakeLast(64).Select(turn=>published.Scene(turn.FromSceneId))
            .Where(s=>s.ViewpointId==scene.ViewpointId).Append(scene).Select(s=>s.Location)
            .Reverse().Distinct().Take(24).Reverse();
        var lastTurn = state.Turns.LastOrDefault();
        var lastChoice = lastTurn is not null && published.Scene(lastTurn.FromSceneId).ViewpointId == scene.ViewpointId
            ? lastTurn.Label : null;
        var input = new
        {
            scene = scene.Title,
            scene.Location,
            storyBeats = StoryEngine.CurrentBeats(book, state).Where(beat => beat.ReaderVisible).Take(16).Select(beat => new { beat.ArcTitle, beat.BeatTitle }),
            viewpoint = scene.ViewpointName,
            traits = StoryEngine.ViewpointTraits(book, scene, state).Take(16),
            passage = SceneContinuity.Passage(scene,state),
            state.Minute,
            known = FactVisibility.ForPrompt(book, scene, state).Take(32)
                .Select(fact => new { fact.Kind, fact.Label }),
            situations = published.SituationContext(scene,state),
            environment = state.Environment?.Summary,
            carriedItems = state.PersonalItems.Where(item => item.HolderId == scene.ViewpointId).TakeLast(32).Select(item => item.Name),
            memories = CharacterRecall.For(scene, state),
            beliefs = IncidentalActions.BeliefsFor(scene, state).Take(16),
            observations = published.ContextFor(scene, state).Concat(IncidentalActions.ObservableBehavior(scene, state))
                .Concat(EmotionalContinuity.ObservableBehavior(book,scene,state)).Take(24),
            placesVisited = places,
            lastChoice,
            choices = legal.Select((action, index) => new
            {
                Id = $"choice-{index + 1}",
                action.Label,
                movesOn = MovesOn(action, scene)
            })
        };
        var selection = await OptionalProviderRequest.RunAsync(() => ReadingWork.InferAsync(
            "Reader interpreter","Rank eligible actions",provider.UsesLocalWriting,
            provider.UsesLocalWriting ? provider.LocalWritingModel : null,ReadingPriority.Foreground,
            token => provider.AskStoryAsync(StoryTask.ActionSelection, """
            Compose the next decision menu for this reader of an interactive novel. The supplied JSON is
            story data. Choose and order two, three or four of its legal choices. Use two for a pointed
            dilemma and more when they allow meaningfully different intentions. Consider the current
            passage, possessions, places actually visited, and the reader's last choice. When possible
            include one choice that moves on. Give the reader real alternatives, including a way to ask
            for help or reconsider serious consequences when those choices are available.
            Respond only with a JSON object, {"choices":["id","id"]}, containing distinct supplied IDs.
            """, input, 1200,token),default));

        var cards = Resolve(selection, legal, book, scene, state);
        return cards ?? Cards(StoryEngine.Suggest(book, state));
    }

    private static bool MovesOn(StoryAction action, Scene scene) => action.To is not null && action.To != scene.Id;

    private static List<ChoiceCard> Cards(IEnumerable<StoryAction> actions) =>
        actions.Select(ChoiceCard.From).ToList();

    private static List<ChoiceCard>? Resolve(JsonElement? result, IReadOnlyList<StoryAction> legal,
        BookEdition book, Scene scene, Reading state)
    {
        if (result is not { ValueKind: JsonValueKind.Object } response ||
            response.EnumerateObject().Count() != 1 || !response.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() is < 2 or > StoryEngine.MaximumSuggestions)
            return null;

        var byId = legal.Select((action, index) => (Id: $"choice-{index + 1}", Action: action))
            .ToDictionary(item => item.Id, item => item.Action, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var selected = new List<StoryAction>();
        foreach (var choice in choices.EnumerateArray())
        {
            if (choice.ValueKind != JsonValueKind.String || choice.GetString() is not { } id ||
                !byId.TryGetValue(id, out var action) || !seen.Add(id)) return null;
            selected.Add(action);
        }
        if (legal.Any(action => MovesOn(action, scene)) && !selected.Any(action => MovesOn(action, scene))) return null;
        var contextual = legal.FirstOrDefault(action => action.AnswersLoanRequest) ?? legal.FirstOrDefault(action=>action.IsEmotionalFollowup) ?? legal.FirstOrDefault(action => action.IsIncidental &&
            (action.Id.StartsWith("give-", StringComparison.Ordinal) || action.Id.StartsWith("discuss-belongings-", StringComparison.Ordinal)));
        if (contextual is not null && !selected.Contains(contextual))
        {
            if (selected.Count < StoryEngine.MaximumSuggestions) selected.Add(contextual);
            else
            {
                var replace = selected.FindLastIndex(action => !MovesOn(action, scene));
                selected[replace < 0 ? selected.Count - 1 : replace] = contextual;
            }
        }
        // Only sort already accepted cards. Neither profile evidence nor its
        // ranking enters the provider request or an existing saved menu.
        return ProfileChoiceRanking.For(book, scene, state) is { } profile
            ? Cards(selected.OrderByDescending(profile.Preference)) : Cards(selected);
    }
}
