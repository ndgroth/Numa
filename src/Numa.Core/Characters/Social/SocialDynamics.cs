namespace Numa.Core;

public static partial class SocialDynamics
{
    internal static bool Active(Scene scene, Reading state, CharacterShift shift)
    {
        var track = scene.World!.Development!.First(t=>t.Actor(scene)==shift.ActorId && t.Key==shift.Track);
        return CharacterGrowth.Known(scene,state,track) && CharacterGrowth.Meets(scene,state,track) != shift.Below;
    }

    public static SocialAttitude Attitude(Reading state,string actor,string subject) =>
        state.SocialHistory.FindLast(e=>e.ActorId==actor && e.SubjectId==subject && e.Attitude!=null &&
            e.Revision<=state.Revision && e.Minute<=state.Minute)?.Attitude ?? new();

    internal static bool Meets(Reading state,string actor,SocialRequirement requirement)
    {
        var current = Attitude(state,actor,requirement.SubjectId);
        var value = requirement.Aspect switch
        {
            "trust" => current.Trust, "suspicion" => current.Suspicion,
            "loyalty" => current.Loyalty, "reputation" => current.Reputation,
            "resentment" => current.Resentment,
            _ => throw new InvalidOperationException("Unknown relationship aspect.")
        };
        return value >= requirement.Minimum && value <= requirement.Maximum;
    }

    internal static bool Eligible(Scene scene,Reading state,StoryAction action)
    {
        if (scene.World?.Social is not { } social) return true;
        if (social.Requirements.Any(g=>g.ActionId == action.Id && !Meets(state,scene.ViewpointId,g.Requires)))
            return false;
        if (!social.Profiles.Any(p=>p.Communication!=null)) return true;
        if (action.Speech.Any(s=>!CharacterDialogue.CanQuote(scene,s.CharacterId))) return false;
        if (action.Account is not { } account) return true;
        var language = account.Language ?? CharacterDialogue.DefaultLanguage(scene,account.SpeakerId);
        return CharacterDialogue.Speaks(scene,account.SpeakerId,language) &&
            (account.SpeakerId == scene.ViewpointId || WorldRules.CanSense(scene,scene.ViewpointId,"hearing") &&
                CharacterDialogue.Understands(scene,scene.ViewpointId,language));
    }

    public static IReadOnlyList<string> Visible(BookEdition book,Scene scene,Reading state)
    {
        if (state.SceneId != scene.Id || scene.ViewpointId == "source-narrator") return [];
        var lines = new List<string>();
        foreach (var shift in scene.World?.Social?.Profiles ?? [])
            if (shift.ActorId == scene.ViewpointId && Active(scene,state,shift) &&
                PassageSafety.Allows(book,scene,state,shift.Detail)) lines.Add(shift.Detail);
        var present = scene.At(state).People.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var impressions = state.SocialHistory.TakeLast(256).Reverse()
            .Where(c => c.ActorId == scene.ViewpointId && c.Kind is "reaction" or "interpretation" && c.Detail != null &&
                c.Revision <= state.Revision && c.Minute <= state.Minute)
            .DistinctBy(c => (c.SubjectId, c.Kind))
            .OrderByDescending(c => present.Contains(c.SubjectId));
        foreach (var change in impressions)
        {
            if (lines.Count >= 8) break;
            if (!CharacterReality.Masked(scene,state,change.SubjectId) &&
                PassageSafety.Allows(book,scene,state,change.Detail!)) lines.Add(change.Detail!);
        }
        return ReplyHistory.Visible(book, scene.At(state), state)
            .Concat(Inspection.Visible(book,scene,state)).Concat(CorrectionHistory.Visible(book,scene,state))
            .Concat(Correspondence.Visible(book, scene, state)).Concat(Negotiations.Visible(book,scene,state))
            .Concat(EvidenceHistory.Visible(book,scene,state)).Concat(Cooperation.Visible(book,scene,state))
            .Concat(lines).Distinct(StringComparer.Ordinal).Take(12).ToArray();
    }

    public static SocialChange? Transcript(Reading state)
    {
        // A receipt for an agreement or a relationship can follow the spoken
        // line. Never reach back into an earlier turn to find a reply.
        SocialChange? latest = null;
        for (int i = state.SocialHistory.Count - 1; i >= 0; i--)
        {
            var change = state.SocialHistory[i];
            if (change.Revision != state.Revision) break;
            if (change.Kind != "exchange" || change.SceneId != state.SceneId || change.Detail == null) continue;
            if (latest == null) latest = change;
            else if (change.ActorId == latest.ActorId && change.SubjectId == latest.SubjectId)
                return Combined(change, latest);
        }
        return latest;
    }

    internal static Reading WitnessChoice(Scene scene,Reading state,StoryAction action)
    {
        if (scene.World?.Social?.Experiences is not { Count:>0 } rules || state.Branch!=null ||
            ReadingWorld.Position(state)>=0) return state;
        var changes = new List<SocialChange>();
        foreach (var e in rules)
        {
            if (e.ActionId!=action.Id || state.CharacterMemories.FindLast(m=>m.CharacterId==e.ObserverId &&
                m.SubjectId==scene.ViewpointId && m.SceneId==scene.Id && m.Revision==state.Revision &&
                !Attention.Partial(m))==null) continue;
            var source = EvidenceLineage.AtVisit(state, scene, action.Id);
            if (state.SocialHistory.Exists(c => c.Kind == "reaction" && c.ActorId == e.ObserverId &&
                c.SubjectId == scene.ViewpointId && c.EvidenceSource == source)) continue;
            var before = Attitude(state,e.ObserverId,scene.ViewpointId);
            changes.Add(new(state.Revision,scene.Id,e.ActionId,e.ObserverId,scene.ViewpointId,"reaction")
            {
                Minute=state.Minute, Detail=e.Association, EvidenceSource=source,
                Attitude=Adjust(before,e.Trust,e.Suspicion,e.Loyalty,e.Reputation)
            });
        }
        return changes.Count==0 ? state : state with { SocialHistory=[..state.SocialHistory,..changes] };
    }

    // Activation is independent of being able to carry out an objective. Register on
    // entry and reassess after each local turn. A temporarily blocked speaker may wait.
    internal static Reading Advance(BookEdition book,Scene scene,Reading state,string? actionId=null,string? addressed=null,
        string? words=null, string? signalTo=null)
    {
        if (state.Branch != null || scene.Ending ||
            ReadingWorld.Position(state)>=0 ||
            actionId == "reader-detour" || Transcript(state) != null) return state;
        if (DeductionDialogue.Received(book,scene,state,actionId,addressed,words) is { } evidence) return evidence;
        if (addressed != null && words != null && EvidenceDialogue.Answer(book,scene,state,addressed,words) is { } challenge)
            return challenge;
        var rules = scene.World?.Social?.Conversations ?? [];
        string? answering = null;
        var beforeAnswer = state;
        if ((addressed ?? signalTo) is { } speaker && words != null && rules.Count > 0)
            state = ReceiveAnswer(book,scene,state,speaker,words,signalTo != null,out answering);
        bool replied = !ReferenceEquals(beforeAnswer,state);
        if (addressed != null && words != null)
        {
            if (!replied)
                state = HearQuestions(book,scene,state,addressed,words,rules);
            else if (FirstReply(words) is { } lead && lead.Length < words.Length)
                state = HearQuestions(book,scene,state,addressed,words[lead.Length..],rules);
        }
        var questions = state.SocialHistory.AsEnumerable().Reverse().TakeWhile(c=>c.Revision==state.Revision)
            .Where(s=>s.Kind == "question" && s.ActorId == scene.ViewpointId && s.SceneId == scene.Id)
            .Reverse().ToArray();
        if (rules.Count == 0 && questions.Length == 0) return state;
        if (questions.Length > 0)
        {
            if (CharacterReality.Interrupted(state)) return state;
            addressed ??= questions[0].SubjectId;
        }
        scene = scene.At(state);
        if (book.FormatVersion >= BookEdition.SimulationFormat && questions.Length > 0)
            state = CharacterDeliberation.ObserveQuestions(book,scene,state,questions);
        var pending = new List<SocialChange>();
        var candidates = new List<(ConversationRule Rule, SocialChange? Question)>();
        int? arrival = null;
        foreach (var rule in rules)
        {
            var last = state.SocialHistory.FindLast(c=>c.SceneId==scene.Id && c.Key==rule.Key && c.Response!="report" &&
                c.Kind is "goal" or "abandoned" or "exchange");
            if (last?.Kind == "exchange" && !rule.Repeat) continue;
            var actor = rule.ActorId;
            SocialChange? question = null;
            if (rule.WhenAddressed && rule.WhenNegotiating == null)
            {
                question = questions.FirstOrDefault(q=>q.SubjectId == actor && q.Key == rule.Topic &&
                    (rule.Reply?.Form == null || q.Detail == rule.Reply.Form));
                if (question == null ||
                    rule.Reply?.After is { } after &&
                    PreviousQuestion(state,scene.ViewpointId,actor,rule.Topic,question.Detail)?.Response != after) continue;
            }
            if(rule.WhenNegotiating is { } stage && !state.SocialHistory.Any(s=>s.Revision==state.Revision &&
                s.Promise is { } p && p.Status==stage && p.Audience.Contains(actor) &&
                p.Audience.Contains(scene.ViewpointId)))continue;
            var subtext = scene.World?.Reality?.Subtext.FirstOrDefault(s=>s.Conversation==rule.Key);
            var ready = CharacterReality.ActorPresent(scene,state,actor) &&
                (subtext?.When==null || CharacterReality.Meets(state,actor,subtext.When)) &&
                (rule.Requires == null || Meets(state,actor,rule.Requires)) &&
                CharacterAccounts.Matches(state,rule.Believes) &&
                (rule.Motive == null || rule.Motive.Matches(state,actor)) &&
                rule.Estimates?.All(e=>Expects(state,actor,e)) != false &&
                (rule.AfterDevelopment == null || CharacterGrowth.Meets(scene,state,
                    scene.World!.Development!.First(t=>t.Actor(scene)==actor && t.Key==rule.AfterDevelopment)));
            if (rule.Goal != null)
            {
                if (HoldInquiry(scene,state,rule,ref arrival)) continue;
                if (!ready && last?.Kind == "goal")
                    pending.Add(new(state.Revision,scene.Id,rule.Key,actor,actor,"abandoned") { Minute=state.Minute });
                if (!ready) continue;
                if (last?.Kind != "goal")
                {
                    last = new(state.Revision,scene.Id,rule.Key,actor,actor,"goal") { Detail=rule.Goal,Minute=state.Minute };
                    pending.Add(last);
                }
                // Leave room for an answer or acknowledgment. Competing goals
                // stay registered and will compete again on the next turn.
                if (state.Minute - last.Minute < rule.Delay || questions.Length > 0 || replied) continue;
            }
            else if (!ready || rule.Key != answering && (rule.WhenAddressed ? addressed != actor : rule.ActionId != actionId)) continue;
            if (actionId != null) candidates.Add((rule,question));
        }
        if (pending.Count != 0) state = state with { SocialHistory=[..state.SocialHistory,..pending] };
        // A single utterance may answer one question and open another. Keep
        // separate receipts and allow one reply to each of those two acts.
        bool acknowledged = false;
        foreach (var (rule,question) in candidates.OrderByDescending(c => c.Rule.Key == answering)
            .ThenBy(c => c.Question == null ? int.MaxValue : Array.IndexOf(questions, c.Question))
            .ThenByDescending(c=>c.Rule.Reply?.After != null).ThenByDescending(c=>c.Rule.Reply?.Form != null)
            .ThenByDescending(c=>c.Rule.Priority))
        {
            if (acknowledged && question == null) continue;
            if (TryExchange(book,scene,state,rule) is not { } updated) continue;
            if (rule.Key == answering && questions.Length > 0)
            {
                state = updated;
                acknowledged = true;
                continue;
            }
            // Seeing a gesture or hearing a fragment cannot settle a question
            // whose answer did not reach this particular listener.
            if (question==null || !updated.CharacterMemories.Skip(state.CharacterMemories.Count).Any(m=>
                m.CharacterId==scene.ViewpointId && m.SubjectId==rule.ActorId &&
                m.Kind is "heard-from" or "observed-signal")) return updated;
            return Answered(updated,question,rule.Reply?.Outcome ?? "answered");
        }
        return acknowledged || questions.Length == 0 ? state : ReplyToQuestion(book,scene,state,questions[0],rules);
    }
}
