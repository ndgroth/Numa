namespace Numa.Core;

// A proposed line belongs to the arrival, not either speaker's memory.
// It has no effects and is valid only for the exact contact and channel.
public sealed record ConversationStarter(string Target, string Mode, string Words, string Evidence);

internal sealed record SocialInteraction(string Target, string Words, DialogueMode Mode, bool Reviewed)
{
    internal bool ExchangeFollowUp { get; init; }
}
internal sealed record ListeningPair(string First, string Second);
internal sealed record ConversationPause(string Actor, int OriginRevision);

internal static partial class SocialInteractions
{
    internal static void Append(BookEdition book, Scene scene, Reading state, List<StoryAction> pool)
    {
        OfferExchangeFollowUps(book,scene,state,pool);
        if (scene.People.Count == 0 || !ReaderIntentions.Available(scene,state) ||
            ReaderIntentions.Freedom(state) != NarrativeFreedom.Free || pool.Count == 0 ||
            CharacterReality.Interrupted(state)) return;

        var starter = state.Turns.LastOrDefault() is { Starter: { } proposal } arrival &&
            arrival.SceneId == scene.Id && arrival.Revision == state.Revision && arrival.FromSceneId != scene.Id
            ? proposal : null;
        int count = OfferContinuation(book,scene,state,pool) ? 1 : 0;
        if (OfferListening(book,scene,state,pool)) count++;
        if (OfferPause(book, scene, state, pool)) count++;
        var ownSignal = CharacterDialogue.KnownSignal(scene,scene.ViewpointId);
        foreach (var partner in CharacterDialogue.Contacts(scene))
        {
            if (book.AuthorPolicy!=null && !AuthorialIntegrity.CanConverse(book,scene,partner.Id)) continue;
            if (!Identified(scene,state,partner) || !partner.ObservesActions && !partner.HearsSpeech &&
                partner.SpeechCue == null && ownSignal == null &&
                !PhysicalItems.NamesItem(SceneContinuity.Passage(scene,state),partner.Name)) continue;
            // Keep the canonical index even when someone else leaves the room.
            int index = scene.Canonical.People.FindIndex(p => p.Id == partner.Id);
            var id = $"converse-{index}";
            if (state.Turns.Exists(t => t.FromSceneId == scene.Id && t.ActionId == id) ||
                state.CharacterMemories.Exists(m => m.SceneId == scene.Id && m.CharacterId == scene.ViewpointId &&
                    m.SubjectId == partner.Id && m.Kind is "said-to" or "sent-signal" && m.Revision <= state.Revision)) continue;

            var modes = CharacterDialogue.Modes(scene,partner.Id);
            bool returnsSignal = PossibleSignal(book,scene,state,partner) != null;
            var mode = modes.FirstOrDefault(m => !m.Signal && (returnsSignal ||
                m.SpokenReply && Attention.SoundReaches(scene,state,partner.Id,scene.ViewpointId)));
            if (mode == null || !Attention.SoundReaches(scene,state,scene.ViewpointId,partner.Id))
            {
                if (ownSignal == null || !CharacterDialogue.SignalReaches(scene,state,scene.ViewpointId,partner.Id,ownSignal)) continue;
                mode = modes.FirstOrDefault(m => m.Signal);
                if (mode == null) continue;
            }
            var reviewed = !mode.Signal && starter?.Target == partner.Id && starter.Mode == mode.Id &&
                ValidQuestion(book,scene,state,partner,starter.Words,starter.Evidence);
            var words = mode.Signal ? ownSignal! : reviewed ? starter!.Words : Opening(book,scene,state,partner);
            var passage = mode.Signal
                ? CharacterDialogue.SignalText(DialogueCast.Viewpoint(book,scene)?.Name ?? partner.SubjectName ?? (StoryEnvironment.French(book) ? "Quelqu’un" : "Someone"),words)
                : $"“{words}”";
            var label = mode.Signal ? (StoryEnvironment.French(book) ? $"Faire signe à {partner.Name}" : $"Signal to {partner.Name}") :
                StoryEnvironment.French(book) ? $"À {partner.Name} — « {words} »" : $"To {partner.Name} — {passage}";
            var action = new StoryAction
            {
                Id = reviewed ? id + ".reviewed" : mode.Signal ? id + ".signal" : id,
                Label = label, Passage = passage, FollowUp = FollowUpKind.Dialogue,
                Speech = mode.Signal ? [] : [new(0,passage.Length,scene.ViewpointId)],
                Interaction = new(partner.Id,words,mode,reviewed)
            };
            if (ConsequenceActions.TryOffer(book,scene,state,pool,action) && ++count == StoryEngine.MaximumSuggestions) break;
        }
    }

    internal static bool Identified(Scene scene, Reading state, ScenePerson partner) =>
        Recognized(scene,state,partner) && !string.IsNullOrWhiteSpace(partner.Name) &&
        !scene.People.Any(other => other.Id != partner.Id &&
            (other.Name.Equals(partner.Name,StringComparison.OrdinalIgnoreCase) ||
             other.Aliases.Contains(partner.Name,StringComparer.OrdinalIgnoreCase)));

    internal static bool Recognized(Scene scene, Reading state, ScenePerson partner) =>
        !partner.Masked && CharacterReality.ActorPresent(scene,state,partner.Id) &&
        !CharacterReality.Masked(scene,state,partner.Id) &&
        CharacterReality.Identity(state,partner.Id,scene.ViewpointId) is not { State: not "recognized" };

    internal static bool ValidQuestion(BookEdition book, Scene scene, Reading state, ScenePerson partner,
        string words, string evidence)
    {
        if (DiscreetAddress.Restricted(scene,state,partner.Id) ||
            words is not { Length: >= 4 and <= 110 } || words != words.Trim() || words[^1] != '?' ||
            !CommunicationProfile.ValidSignal(words) || words.AsSpan()[..^1].ContainsAny('?', '!', '.') ||
            evidence is not { Length: >= 8 and <= 320 } || !PhysicalItems.NamesItem(evidence,partner.Name)) return false;
        var passage = SceneContinuity.Passage(scene,state);
        int start = passage.IndexOf(evidence,StringComparison.Ordinal);
        return start >= 0 && start == passage.LastIndexOf(evidence,StringComparison.Ordinal) &&
            PassageSafety.Allows(book,scene,state,evidence,visiblePassage:passage) &&
            PassageSafety.Allows(book,scene,state,words,visiblePassage:passage) &&
            !StoryEngine.NamesPreparedAction(book,state,words);
    }

    private static string Opening(BookEdition book, Scene scene, Reading state, ScenePerson partner)
    {
        bool fr = StoryEnvironment.French(book);
        var actor = scene.ViewpointId;
        // Only the initiator's own outlook and public circumstances can
        // influence a menu. Evaluate the other side after the selection.
        var stance = Stance(scene,state,actor,partner.Id);
        if (stance == Response.Withdraw || stance == Response.Guarded)
            return fr ? "On peut parler un instant ?" : "Could we talk for a moment?";
        if (KnowledgeHistory.InCompany(scene,state,actor,partner.Id))
            return fr ? "Ça peut attendre qu’on soit seuls ?" : "Should we talk about this in private?";
        if (!DiscreetAddress.Restricted(scene,state,partner.Id) && SharedTopic(book,scene,state,actor,partner.Id) is { } topic)
            return fr ? $"Et pour {topic}, que suggérez-vous ?" : $"What do you suggest about {topic}?";
        if (state.CharacterMemories.TakeLast(128).Any(m => m.CharacterId == actor && m.SubjectId == partner.Id &&
            m.Kind == "heard-from" && KnowledgeHistory.Current(state,m)))
            return fr ? "On peut reprendre notre conversation ?" : "Can we pick up where we left off?";
        return stance == Response.Open
            ? fr ? "À ma place, que feriez-vous ?" : "What would you do in my place?"
            : fr ? "Qu’en pensez-vous ?" : "What do you make of this?";
    }

    private static string? SharedTopic(BookEdition book, Scene scene, Reading state, string first, string second)
    {
        foreach (var entry in state.SituationHistory.TakeLast(64).Reverse().DistinctBy(s => s.SituationId))
        {
            if (entry.Value == null || entry.Revision > state.Revision || entry.Minute > state.Minute ||
                !entry.KnownTo.Contains(scene.ViewpointId) ||
                !entry.KnownTo.Contains(first) || !entry.KnownTo.Contains(second) ||
                !book.SituationsById.TryGetValue(entry.SituationId,out var definition) ||
                definition.Label is not { Length: > 1 and <= 48 } label || !CommunicationProfile.ValidSignal(label) ||
                !PassageSafety.Allows(book,scene,state,label)) continue;
            return label;
        }
        return null;
    }
}
