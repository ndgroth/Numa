namespace Numa.Core;

internal static partial class SocialInteractions
{
    internal static bool CanRaiseIntention(BookEdition book, Scene here, Reading state, string id) =>
        IntentionBlock(book, here, state, id) == null;

    internal static string? IntentionBlock(BookEdition book, Scene here, Reading state, string id)
    {
        if (book.AuthorPolicy!=null && !AuthorialIntegrity.CanInitiate(book,here,id))
            return "This edition reserves the initiative for the author.";
        if (here.People.Find(p => p.Id == id && p.CanConverse) is not { } actor ||
            !Identified(here, state, actor) || DiscreetAddress.Restricted(here, state, id))
            return "Waiting for a recognised contact who can converse.";
        if (CharacterDeliberation.Policy(here, id, here.ViewpointId)?.Aim is "distance" or "protect" ||
            CharacterDeliberation.Withdrawn(book, state, id, here.ViewpointId) ||
            Stance(here, state, id, here.ViewpointId) == Response.Withdraw)
            return "The character is keeping their distance.";
        if (!ConfrontationAccess.CanSummon(book, here, state, id, requirePrivacy: true))
            return "Waiting for a private channel both people can use.";
        if (!ConfrontationAccess.Free(book, state, id) || Negotiations.OfferedNow(here, state, id) != null)
            return "An existing commitment or offer takes priority.";
        // A return is a fresh opportunity, even when the location has
        // the same scene ID. The plan's own delivery remains permanent.
        var arrival = state.Turns.TakeLast(4096).LastOrDefault(t => t.SceneId == here.Id &&
            t.FromSceneId != here.Id && t.Revision <= state.Revision)?.Revision ?? 0;
        if (state.SocialHistory.TakeLast(256).Any(e => e.Revision >= arrival && e.ActorId == id && e.SubjectId == here.ViewpointId &&
            e.Kind == "exchange" && e.SceneId == here.Id &&
            (e.Response == "initiative" || e.Revision >= state.Revision - 1)))
            return "Allow a pause after the last exchange.";
        return null;
    }

    // The reader can give someone the floor after a known, unfinished
    // exchange. Never expose a private plan, reserve a benefit or duplicate
    // a published pause (even when its passage window has elapsed).
    private static bool OfferPause(BookEdition book, Scene scene, Reading state, List<StoryAction> pool)
    {
        if (state.Revision < 2 || !ProfileTimeline.Enabled(book, state) || scene.Ending ||
            scene.ReplyReturn != null || scene.Interventions.Count != 0 ||
            scene.Actions.Any(a => ProfileIntent.ReadLabel(a.Label).Wait) ||
            !state.SocialHistory.TakeLast(4096).Any(e => e.Kind == "exchange" && e.SubjectId == scene.ViewpointId &&
                e.Response is "clarify" or "clarifying" or "Ask" && e.SceneId != scene.Id)) return false;
        foreach (var actor in scene.People.Where(p => p.CanConverse).Take(16))
        {
            if (!Identified(scene, state, actor) || !CanRaiseIntention(book, scene, state, actor.Id)) continue;
            var plan = ProfileTimeline.Intentions(book, state, actor.Id, scene.ViewpointId)
                .FirstOrDefault(p => p.Kind == "resume" && p.Status == "ready");
            if (plan == null || state.Turns[plan.OriginRevision - 1].SceneId == scene.Id) continue;
            int index = scene.Canonical.People.FindIndex(p => p.Id == actor.Id);
            bool french = StoryEnvironment.French(book);
            var id = $"conversation-pause-{index}-{plan.OriginRevision}";
            if (state.Turns.TakeLast(4096).Any(t => t.FromSceneId == scene.Id && t.ActionId == id)) continue;
            if (ConsequenceActions.TryOffer(book, scene, state, pool, new()
            {
                Id = id, Label = french ? $"Laisser parler {actor.Name}" : $"Let {actor.Name} speak",
                Passage = french ? "Un instant de silence." : "A moment of silence.",
                PauseFor = new(actor.Id, plan.OriginRevision), FollowUp = FollowUpKind.Dialogue
            })) return true;
        }
        return false;
    }

    // One interjection at a real decision boundary. An authored response,
    // a pending question or a hard boundary takes precedence.
    internal static Reading PursueObjective(BookEdition book, Scene origin, Scene destination,
        Reading state, StoryAction action)
    {
        // A committed chapter transition is distinct from turning a
        // screen of text. A linked excerpt must remain byte-for-byte intact.
        bool continuation = ReadingControls.Continue(action);
        if (!ProfileTimeline.Enabled(book, state) || destination.People.Count == 0 ||
            destination.Ending || destination.ReplyReturn != null || destination.Interventions.Count != 0 ||
            destination.ViewpointId != origin.ViewpointId || destination.HistoryScope != origin.HistoryScope ||
            !ReaderIntentions.Available(destination, state) || ReaderIntentions.Freedom(state) != NarrativeFreedom.Free ||
            action.IsReaderControl || !continuation && ReadingControls.Utility(action) || action.Speech.Count > 0 ||
            action.Participation != null || action.Exchange != null || action.Listening != null ||
            action.IsInterior || action.IsIncidental && action.PauseFor == null || action.Quiet || action.IsReplyFollowUp ||
            state.Turns.LastOrDefault() is not { Participation: null, Interior: null } turn ||
            !PersonalSignal.Performed(origin, action, turn) || action.PauseFor == null && !origin.Actions.Any(a => a.Id == action.Id) ||
            SocialDynamics.Transcript(state) != null || CharacterReality.Interrupted(state) ||
            state.SocialHistory.TakeLast(128).Any(e => e.Revision == state.Revision &&
                (e.Promise != null || e.Kind is "question" or "inquiry" or "source-reply"))) return state;

        if (continuation && (origin.Id == destination.Id || destination.Chapter <= origin.Chapter ||
            origin.ReplyReturn != null || state.Environment != null || state.Branch != null ||
            ReadingWorld.Position(state) >= 0 || PovChoices.IsPicker(book, destination) ||
            PovChoices.ChapterOpening(book, destination) != null || destination.HistoryScope != null ||
            SceneContinuity.ArrivalIndex(destination, state) != null ||
            SceneContinuity.Passage(destination, state) != destination.Passage)) return state;
        var here = destination.At(state);
        bool waiting = origin.Id == here.Id && (action.PauseFor != null || ProfileIntent.ReadLabel(action.Label).Wait);
        var candidates = new List<(ScenePerson Person, ProfileObjective Goal, IReadOnlyList<ProfileIntention> Plans)>();
        foreach (var actor in here.People.Where(p => p.CanConverse).Take(16))
        {
            string id = actor.Id;
            if (action.PauseFor is { } pause && pause.Actor != id || !CanRaiseIntention(book, here, state, id)) continue;

            var plans = ProfileTimeline.Intentions(book, state, id, here.ViewpointId);
            foreach (var plan in plans.Where(p => p.Status == "ready" &&
                (waiting || origin.Id != here.Id ||
                    p.Kind == "promise" && state.Turns.Count >= 2 && turn.Minute > state.Turns[^2].Minute) &&
                (action.PauseFor == null || p.Kind == "resume" && p.OriginRevision == action.PauseFor.OriginRevision) &&
                (!continuation || p.OriginRevision < state.Revision && p.Chapter < here.Chapter)))
                candidates.Add((actor, new(plan.Kind, plan.Priority, plan.Aim, plan.Motivation, [], plan.OriginRevision), plans));

            // The chapter link is never itself evidence of a choice,
            // interest or promise. Only a pre-existing plan can use it.
            if (continuation || action.PauseFor != null ||
                plans.Any(p => p.Kind == "respect" && p.Status == "pending")) continue;
            foreach (var goal in ProfileTimeline.Objectives(book,state,id,here.ViewpointId))
            {
                if (goal.Priority < 65 || goal.Kind is not ("boundary" or "caution" or "cooperation" or "authority" or "influence"))
                    continue;
                if (goal.FromRevision is int revision)
                {
                    if (revision < state.Revision && plans.Any(p => p.OriginRevision == revision)) continue;
                    if (state.SocialHistory.TakeLast(4096).Any(e => e.ActorId == id && e.SubjectId == here.ViewpointId &&
                        e.Response == "initiative" && e.ProfileReaction?.EpisodeRevision == revision)) continue;
                    if (revision < state.Revision && origin.Id == here.Id && !waiting) continue;
                }
                else if (!waiting || goal.Priority < 80) continue;
                candidates.Add((actor, goal, plans));
            }
        }
        if (candidates.Count == 0) return state;
        // The strongest eligible reason still determines who gets the floor.
        // Only that speaker may weigh their competing reasons for using it.
        var (person, _, agenda) = candidates.MaxBy(pair => pair.Goal.Priority);
        var choices = candidates.Where(c => c.Person.Id == person.Id).Select(c => c.Goal)
            .OrderByDescending(g => g.Priority).DistinctBy(g => g.Kind).ToArray();
        choices = ProfileTimeline.ConsiderInitiatives(book,state,person.Id,here.ViewpointId,choices,agenda);
        var motive = choices[0];
        bool french = StoryEnvironment.French(book);
        var line = motive.Kind switch
        {
            "recover-tool" => french ? "Il me manquait un outil pour travailler. Pouvez-vous m’aider à le retrouver ?" :
                "I couldn’t find the tool I needed. Can you help me look?",
            "compare-account" => french ? "Ce que j’ai constaté ne correspond pas à ce que vous m’avez dit. On peut en reparler ?" :
                "What I found doesn’t match what you told me. Can we go over it?",
            "reopen-inquiry" => french ? "Est-ce le bon moment pour reprendre ma question ?" :
                "Is this a better time for the question I asked you?",
            "verify" => french ? "J’aimerais vérifier un détail avec vous. On peut en parler ?" :
                "I wanted to check something with you. Can we talk?",
            "limit" => french ? "Je veux pouvoir répondre sans qu’on insiste." :
                "I want a chance to answer without being pushed.",
            "reciprocate" when ProfileTimeline.GuardedOffer(book, state, person.Id, here.ViewpointId) =>
                french ? "Je veux bien vous aider, mais avant, qu’attendez-vous de moi ?" :
                    "I’d like to help. What would that involve?",
            "reciprocate" => french ? "Est-ce que je peux vous aider à mon tour ?" :
                "Is there anything I can do for you in return?",
            "reconsider" => french ? "Je ne m’attendais pas à ça. Qu’est-ce qui a changé ?" :
                "I didn’t expect that. What changed?",
            "resume" when continuation => french ? "Vous aviez une question pour moi. Vous voulez y revenir ?" :
                "You had a question for me. Did you want to come back to it?",
            "resume" => french ? "Vous vouliez préciser quelque chose ? Je vous écoute." :
                "Did you want to say more about that question?",
            "promise" => french ? "Pouvons-nous refaire le point sur ce qui était convenu ?" :
                "Can we check where things stand with our agreement?",
            "boundary" => french ? "Un instant. Vous pouvez m’expliquer ?" : "Wait. Can you explain that?",
            "caution" => french ? "Que voulez-vous dire exactement ?" : "What exactly do you mean?",
            "cooperation" => french ? "De quoi avez-vous besoin ?" : "What do you need?",
            "authority" => french ? "Dites-moi ce que vous voulez." : "Tell me what you want.",
            _ => french ? "Qu’attendez-vous de moi ?" : "What are you hoping for?"
        };
        var alternatives = choices.Take(4)
            .Select(g => new ProfileAlternative(g.Kind, g.Priority, g.FromRevision == null ? "objective" : "opportunity"))
            .ToArray();
        var decision = ProfileTimeline.ReactionFor(book, state, motive) with
        {
            Strategy = new(motive.Aim, motive.Kind, 0, motive.FromRevision, alternatives)
        };
        return InitiateLine(book, here, state, person.Id, line, 0, false, decision) ?? state;
    }
}
