namespace Numa.Core;

// A binding identifies one possible answer. Reply selects an already authored
// exchange by key. It never executes that exchange's triggering action.
public sealed record AnswerOption(string Outcome, IReadOnlyList<string> Phrases)
{
    public string? Explanation { get; init; }
    public string? Reply { get; init; }
    public bool Signal { get; init; }

    internal static bool Valid(ConversationRule rule, IReadOnlyList<ConversationRule> rules, string viewer)
    {
        if (rule.Answers is not { Count: >= 1 and <= 16 } ||
            !rule.Beats.Any(b => b is { Verbal: true } && b.SpeakerId == rule.ActorId &&
                b.ToId == viewer && b.Text?.TrimEnd().EndsWith('?') == true)) return false;
        var seen = new HashSet<(bool, string)>();
        foreach (var answer in rule.Answers)
        {
            if (answer == null || answer.Outcome is not ("answered" or "partial" or "evaded" or "refused" or "misleading") ||
                answer.Phrases is not { Count: >= 1 and <= 16 } ||
                answer.Phrases.Any(p => !MotiveCue.Name(p) || !CommunicationProfile.ValidSignal(p) ||
                    !seen.Add((answer.Signal, StoryEngine.MatchText(p)))) ||
                answer.Explanation != null && (answer.Outcome is "refused" or "evaded" ||
                    !MotiveCue.Name(answer.Explanation)) ||
                answer.Reply != null && !rules.Any(r => r?.Key == answer.Reply && r.Key != rule.Key &&
                    r.Beats is [ { } first, .. ] && first.SpeakerId == rule.ActorId && first.ToId == viewer &&
                    r.ActionId != null && r.Topic == rule.Topic)) return false;
        }
        return true;
    }
}

public sealed record AnswerRecord(string Rule, int Started, string Question, string? Explanation = null);

public static partial class SocialDynamics
{
    private static SocialChange? EarlierInquiry(Scene scene, Reading state, ConversationRule rule) =>
        state.SocialHistory.FindLast(s => s.SceneId == scene.Id && s.SubjectId == scene.ViewpointId &&
            s.Inquiry?.Rule == rule.Key && s.Revision <= state.Revision && s.Minute <= state.Minute);

    // Repeatable goals may raise an open question on a return visit. Silence
    // is not a new encounter, however many turns the reader spends here.
    private static bool HoldInquiry(Scene scene, Reading state, ConversationRule rule, ref int? arrival)
    {
        if (!rule.Repeat || EarlierInquiry(scene, state, rule) is not { } prior) return false;
        if (!Open(prior)) return true;
        // A person who was busy on arrival can still ask later in this visit.
        arrival ??= state.Turns.FindLast(t => t.SceneId == scene.Id && t.FromSceneId != scene.Id)?.Revision ?? 0;
        return prior.Revision >= arrival.Value;
    }

    private static SocialChange AskPlayer(Scene scene, Reading state, ConversationRule rule, ConversationBeat beat)
    {
        // A reminder is another delivery of the question. Keep the original
        // source and partial explanation so completing it replaces its weight.
        if (rule.Goal != null && rule.Repeat && EarlierInquiry(scene, state, rule) is { } prior &&
            prior.ActorId == beat.SpeakerId && prior.Inquiry!.Question == beat.Text && Open(prior))
            return prior with { Revision = state.Revision, Minute = state.Minute };
        return new(state.Revision, scene.Id, rule.Topic, beat.SpeakerId, scene.ViewpointId, "inquiry")
        {
            Minute = state.Minute, Response = "pending", Inquiry = new(rule.Key, state.Revision, beat.Text)
        };
    }

    private static IEnumerable<SocialChange> Inquiries(Scene scene, Reading state, string? speaker = null)
    {
        if (scene.World?.Social?.Conversations is not { Count: > 0 } rules) yield break;
        var seen = new HashSet<(string Actor, string Topic)>();
        for (int i = state.SocialHistory.Count - 1; i >= 0; i--)
        {
            var entry = state.SocialHistory[i];
            if (entry.SceneId != scene.Id || entry.SubjectId != scene.ViewpointId ||
                entry.Revision > state.Revision || entry.Minute > state.Minute || speaker != null && entry.ActorId != speaker) continue;
            if (entry.Inquiry != null)
            {
                if (seen.Add((entry.ActorId, entry.Key))) yield return entry;
                continue;
            }
            // Existing format 17 journals recorded only the actual utterance.
            // Reconstruct a pending probe only if the player heard it.
            if (entry.Kind == "exchange" && entry.Speech != null &&
                rules.FirstOrDefault(r => r.Key == entry.Key && r.Motive is { Probe: true }) is { } probe &&
                !seen.Contains((entry.ActorId, probe.Topic)) &&
                state.CharacterMemories.FindLast(m => m.Revision == entry.Revision && m.Kind == "heard-from" &&
                    m.CharacterId == scene.ViewpointId && m.SubjectId == entry.ActorId && m.Item.EndsWith('?') &&
                    ReadingConcepts.Remembered(state,m)) is { } heard)
            {
                seen.Add((entry.ActorId, probe.Topic));
                yield return entry with { Kind = "inquiry", Key = probe.Topic, Response = "pending",
                    Inquiry = new(probe.Key, entry.Revision, heard.Item) };
            }
        }
    }

    // A bare utterance is safe only when it has one public addressee, one
    // heard question and a complete match. An unrelated request keeps going
    // through ordinary action resolution.
    public static (string Target, string Words, string? Mode)? AnswerTarget(Scene scene, Reading state, string request)
    {
        if (EvidenceDialogue.Target(scene,state,request) is { } challenge) return challenge;
        if (request.Length is 0 or > 600 ||
            !CommunicationProfile.ValidSignal(request) ||
            ReaderIntentions.IsControl(request) ||
            CharacterDialogue.IsDirectUtterance(request)) return null;
        if (QuestionTarget(scene,state,request) is { } listener) return (listener,request,null);
        if (scene.World?.Social?.Conversations.Count is not > 0) return null;
        var addressed = CharacterDialogue.AnswerWords(scene, request);
        var words = addressed?.Words ?? request;
        var matches = Inquiries(scene, state, addressed?.Target)
            .Where(q => AcceptsAnswer(q,words) && (addressed != null ||
                ReaderIntentions.CurrentEncounter(state,scene,q.Revision)))
            .Where(q => CharacterDialogue.Contacts(scene).Any(p => p.Id == q.ActorId) &&
                !CharacterReality.Masked(scene, state, q.ActorId) && CharacterReality.ActorPresent(scene,state,q.ActorId))
            .Select(q => (Question: q, Spoken: Match(scene,state,q,words,false),
                Gesture: addressed == null ? Match(scene,state,q,words,true) : null))
            .Where(item => item.Spoken != null || item.Gesture != null).Take(2).ToArray();
        if (matches is not [var match] || match.Spoken != null && match.Gesture != null) return null;
        var target = match.Question.ActorId;
        if (match.Gesture != null) return (target, words, "signal");
        if (!CharacterDialogue.CanConvey(scene,scene.ViewpointId,target))
            throw new InvalidOperationException("Choose a gesture or use a language the listener understands.");
        if (match.Spoken == AnswerMeaning.Ambiguous && StoryEngine.MatchText(words) is "oui" or "non" or "celui là")
            throw new ClarificationNeeded(["Le premier.", "Le deuxième."], "Quelle partie de la question voulez-vous dire ?");
        if (match.Spoken == AnswerMeaning.Ambiguous)
            throw new ClarificationNeeded(["The first one.", "The second one."], "Which part of the question do you mean?");
        return (target, words, null);
    }

    private static bool AcceptsAnswer(SocialChange question,string words) => Open(question) ||
        question.Response is "answered" or "misleading" && AnswerMeaning.Correction(words);

    private static AnswerOption? Match(Scene scene, Reading state, SocialChange question, string words, bool signal)
    {
        var rule = scene.World!.Social!.Conversations.FirstOrDefault(r => r.Key == question.Inquiry!.Rule);
        if (rule == null) return null;
        var normalized = StoryEngine.MatchText(words);
        var exact = rule.Answers?.FirstOrDefault(option => option.Signal == signal &&
            option.Phrases.Any(phrase => phrase.EndsWith('?') == words.EndsWith('?') && StoryEngine.MatchText(phrase) == normalized));
        if (exact != null) return exact;
        if (signal)
        {
            if (rule.Answers != null || rule.Motive is not { Probe: true }) return null;
            // A format 17 probe can already cite a visible gesture. Match only
            // that complete description so an action label still plays the action.
            var gestures = scene.Actions.SelectMany(a => a.Motives ?? [])
                .Where(c => c.ObserverId == question.ActorId && c.Topic == question.Key &&
                    StoryEngine.MatchText(c.Evidence) == normalized)
                .SelectMany(c => c.Weights).Where(w => w.Delta > 0)
                .Select(w => w.Explanation).Distinct().Take(2).ToArray();
            return gestures is [var shown] ? new("answered", [words]) { Signal = true, Explanation = shown } : null;
        }
        var clause = FirstReply(words);
        if (clause != words)
            return Match(scene,state,question,clause,false);
        var status = normalized switch
        {
            "ask me later" or "ask me again later" or "ll answer later" or "will answer later" or
                "on en reparle plus tard" or "je répondrai plus tard" or "redemande moi plus tard" or
                "redemandez moi plus tard" when !words.Contains('?') => "deferred",
            "no comment" or "won t say" or "prefer not to say" or "refuse to answer" or
                "that s private" or "je préfère ne pas répondre" => "refused",
            "maybe" or "don t know" or "i m not sure" or "m not sure" or "je ne sais pas" => "partial",
            "why do you ask" or "let s talk about something else" or "never mind" or "laissons tomber" => "evaded",
            _ => null
        };
        if (status != null) return new(status, [words]);
        if (words.Contains('?')) return null;
        var options = rule.Answers;
        if (options == null && rule.Motive is { Probe:true })
            options = MotiveInference.Latest(state,question.ActorId,scene.ViewpointId,question.Key)
                .Select(s => new AnswerOption("answered",[s.Explanation]) { Explanation=s.Explanation }).ToArray();
        return options == null ? null : AnswerMeaning.Interpret(question.Inquiry!.Question,words,options,rule.Answers != null);
    }

    private static Reading ReceiveAnswer(BookEdition book, Scene scene, Reading state, string speaker, string words, bool signal,
        out string? response)
    {
        response = null;
        if (CharacterReality.Interrupted(state) || !CharacterReality.ActorPresent(scene,state,speaker) ||
            signal && (!WorldRules.CanSense(scene, speaker, "sight") ||
                !Attention.Sightline(scene,scene.ViewpointId,speaker)) ||
            !state.CharacterMemories.Exists(m => m.Revision == state.Revision && m.CharacterId == speaker &&
                m.SubjectId == scene.ViewpointId && m.Kind == (signal ? "observed-signal" : "heard-from") &&
                m.Item == words)) return state;
        var candidates = Inquiries(scene, state, speaker).Where(q => AcceptsAnswer(q,words))
            .Select(q => (Question:q, Answer:Match(scene,state,q,words,signal)))
            .Where(pair => pair.Answer != null).Take(2).ToArray();
        if (candidates is not [var pair]) return state;
        var (question, answer) = (pair.Question, pair.Answer!);
        if (answer == AnswerMeaning.Ambiguous) return state;
        var meaning = answer.Explanation;
        var prior = question.Inquiry!.Explanation;
        var source = $"answer/{question.SceneId}/{question.Inquiry!.Started}/{question.Inquiry.Rule}";
        var received = question with { Revision = state.Revision, Minute = state.Minute,
            Inquiry = question.Inquiry with { Explanation = meaning ?? prior }, Response = answer.Outcome,
            Detail = words, EvidenceSource = source };
        state = state with { SocialHistory = [..state.SocialHistory, received] };
        response = answer.Reply;
        if (meaning == null) return state;

        // Completing a partial answer replaces its contribution. Even repeated
        // fragments of the same explanation never add up to corroboration.
        var weight = answer.Outcome == "partial" ? 1 : 2;
        var weights = new List<MotiveWeight> { new(meaning,weight) };
        if (prior != null)
        {
            var oldWeight = question.Response is "answered" or "misleading" ? 2 : 1;
            weights.Add(new(prior,-oldWeight));
        }
        if (prior != meaning || question.Response != answer.Outcome)
            state = MotiveInference.Weigh(state, scene, speaker, question.Key, source + "/" + state.Revision, weights);
        if (response == null && weight == 2)
        {
            var available = StoryEngine.Available(book,state);
            response = scene.World!.Social!.Conversations.FirstOrDefault(r => r.ActionId != null && r.ActorId == speaker &&
                r.Topic == question.Key && r.Motive is { Probe: false } motive && motive.Explanation == meaning &&
                available.Any(a => a.Id == r.ActionId))?.Key;
        }
        return state;
    }

    // Only the person who saw the physical demonstration may compare it
    // with an earlier answer. A different gesture can disconfirm a claim.
    internal static Reading Demonstrate(Scene scene, Reading state, MotiveCue cue)
    {
        var question = Inquiries(scene,state,cue.ObserverId).FirstOrDefault(q => q.Key == cue.Topic);
        if (question?.Inquiry is not { } inquiry || question.Revision >= state.Revision) return state;
        var support = cue.Weights.Where(w => w.Delta > 0).ToArray();
        if (support is not [var shown]) return state;
        bool contrary = inquiry.Explanation != null && inquiry.Explanation != shown.Explanation &&
            cue.Weights.Any(w => w.Explanation == inquiry.Explanation && w.Delta < 0);
        if (!Open(question) && (!contrary || question.Response is not ("answered" or "misleading"))) return state;
        var observed = question with
        {
            Revision = state.Revision, Minute = state.Minute, Detail = cue.Evidence,
            Inquiry = inquiry with { Explanation = shown.Explanation },
            Response = contrary ? "contradicted" : "demonstrated",
            Attitude = contrary ? Adjust(Attitude(state, cue.ObserverId, scene.ViewpointId), suspicion: 1) : null
        };
        return state with { SocialHistory = [..state.SocialHistory, observed] };
    }
}
