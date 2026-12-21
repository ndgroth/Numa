namespace Numa.Core;

// The two lines are reviewed independently. Old approvals have no consequences
// at all and keep the original private, speaker-only receipt.
public sealed record ReplyConsequences(string Original = "remember", string Alternative = "remember")
{
    public const int Format = 27;

    public string? Problem(string original, string alternative, StoryCalendar? calendar)
    {
        static bool Valid(string option) => option is "unheard" or "remember" or "support" or "rebuff" or "offer";
        if (!Valid(Original) || !Valid(Alternative)) return "Choose how each answer affects the listener.";
        if (Original == "offer" && !Negotiations.IsReplyOffer(original, calendar))
            return "The manuscript reply needs a single explicit offer to use this effect. Choose another effect.";
        if (Alternative == "offer" && !Negotiations.IsReplyOffer(alternative, calendar))
            return "Use a single, unconditional offer such as “I will check the gate within 20 minutes.”";
        return null;
    }
}

internal static partial class ReplyHistory
{
    private static bool Recognized(Scene scene, Reading state, string other) =>
        CharacterReality.ActorPresent(scene, state, other) && !CharacterReality.Masked(scene, state, other) &&
        CharacterReality.Identity(state, other, scene.ViewpointId) is not { State: not "recognized" };

    // The opening is heard on entry. The answer is recorded in the speaking
    // scene, before the viewpoint switches back to the narrator.
    internal static Reading Record(BookEdition book, Scene origin, Scene destination, Reading state,
        StoryAction action)
    {
        if (action.ReplyFollowUp is { } followUp)
            return Respond(book, origin, state, action, followUp);
        if (destination.ReplyReturn is { Consequences: not null } entered && entered.EntryAction == action.Id)
        {
            var scene = destination.At(state);
            return Deliver(scene, state, scene.Speech[0].CharacterId, scene.ViewpointId, scene.Passage,
                action.Id, out _);
        }
        if (origin.ReplyReturn is not { Consequences: { } effects } reply || destination.Id != reply.SourceId ||
            !origin.Actions.Any(a => a.Id == action.Id)) return state;
        var effect = origin.Actions[0].Id == action.Id ? effects.Original : effects.Alternative;
        var listener = origin.Speech[0].CharacterId;
        state = Deliver(origin, state, origin.ViewpointId, listener, action.Passage, action.Id, out var heard,
            unheard: effect == "unheard");
        if (!heard) return state;
        var speaker = origin.ViewpointId;
        var prior = SocialDynamics.Attitude(state, listener, speaker);
        var attitude = effect switch
        {
            "support" => SocialDynamics.Adjust(prior, trust: 1, loyalty: 1, suspicion: -1),
            "rebuff" => SocialDynamics.Adjust(prior, trust: -1, suspicion: 1, resentment: 1),
            _ => null
        };
        if (effect == "offer")
        {
            var line = action.Passage[1..^1].Trim().TrimEnd(',', '.', '!').TrimEnd();
            state = Negotiations.Hear(book, origin, state, speaker, listener, line);
            if (state.SocialHistory.LastOrDefault() is not { Promise: { Status: "offered" } offer } ||
                offer.Created != state.Revision || offer.Debtor != speaker || offer.Creditor != listener)
                effect = "remember";
        }
        var change = new SocialChange(state.Revision, origin.Id, action.Id, listener, speaker, "source-reply")
            { Minute = state.Minute, Response = effect, Attitude = attitude };
        return state with { SocialHistory = [.. state.SocialHistory, change] };
    }

    private static Reading Deliver(Scene scene, Reading state, string speaker, string listener, string quotation,
        string key, out bool heard, bool unheard = false)
    {
        heard = false;
        var other = listener == scene.ViewpointId ? speaker : listener;
        if (!Recognized(scene, state, other) || CharacterReality.Interrupted(state)) return state;
        var person = scene.People.Find(p => p.Id == other);
        if (person == null) return state;
        var words = quotation[1..^1].Trim();
        var sender = speaker == other ? person.Name : person.SubjectName ?? scene.ViewpointName;
        var recipient = listener == other ? person.Name : person.SubjectName ?? scene.ViewpointName;
        var memories = new List<CharacterMemory>();
        var shared = CharacterDialogue.TryLanguage(scene, speaker, listener, out var language);
        if (!shared) language = CharacterDialogue.DefaultLanguage(scene, speaker);
        if (!CharacterDialogue.Speaks(scene, speaker, language)) return state;
        if (!unheard && Attention.Full(scene, state, speaker, listener, language, words, "say", sender, state.Revision,
            memories, namedListener: true))
        {
            if (shared)
            {
                heard = true;
                memories.Add(Line(speaker, listener, "said-to", recipient));
                memories.Add(Line(listener, speaker, "heard-from", sender));
            }
            else memories.Add(new(listener, speaker, "unfamiliar-speech", "", scene.Id, state.Revision, sender));
        }
        // The sender remembers speaking even when the words did not reach the
        // other person. Shared recall accepts only paired said-to/heard-from lines.
        if (!heard) memories.Add(Line(speaker, listener, "unshared-speech", recipient) with { Confidential = true });
        return state with { CharacterMemories = [.. state.CharacterMemories, .. memories] };

        CharacterMemory Line(string owner, string subject, string kind, string? name) =>
            new(owner, subject, kind, words, scene.Id, state.Revision, name)
            {
                Language = language, TriggerActionId = key, ObservedAt = state.Minute, ReceivedAt = state.Minute
            };
    }
}
