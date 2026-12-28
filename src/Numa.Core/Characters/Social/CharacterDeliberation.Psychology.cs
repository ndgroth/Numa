namespace Numa.Core;

// A private projection of one character's experience of one other person.
// These are reasons to reconsider a response, never permission to act.
internal sealed record CharacterPsychology(string? Aim,SocialAttitude Attitude,
    bool EmotionallySignificant,bool OwesDuty,bool OwedDuty,bool ConflictingMotives,
    int Pressure,int PressureLimit,SocialDecision? Outlook)
{
    internal bool Repeated { get; init; }
    internal bool Faded { get; init; }
    internal SocialDecision? Influence { get; init; }

    internal SocialDecision? Approach()
    {
        if (Aim is "protect" or "distance" or "verify" or "probe") return null;
        if (ConflictingMotives) return SocialDecision.AskForEvidence;
        var invested = Attitude.Loyalty > 0 || Attitude.Trust > 0 || OwesDuty || OwedDuty;
        var wary = Attitude.Resentment > 0 || Attitude.Suspicion > 0 || Attitude.Trust < 0;
        if (invested && wary) return SocialDecision.WeighRisk;
        if (OwedDuty && !OwesDuty) return SocialDecision.AskForEvidence;
        // An emotional reaction has no inherent positive or negative sign.
        // An independent reason to engage makes it worth exploring options.
        if (OwesDuty || EmotionallySignificant && (invested || Aim == "support")) return SocialDecision.Explore;
        return null;
    }
}

internal static partial class CharacterDeliberation
{
    // Pressure is short-lived. A bond, an unsettled memory or an accepted
    // duty can span many conversations with other people.
    private const int RelationshipHistoryLimit = 4096;
    private static int Limit(ResponsePolicy? policy,SocialAttitude relation) =>
        Math.Clamp((policy?.PressureLimit ?? 3) + Math.Sign(relation.Willingness) +
            (policy?.Aim == "distance" ? -1 : policy?.Aim == "support" ? 1 : 0), 2, 8);

    // Independent plans can involve someone outside the current scene. Test
    // presence and the ability to communicate at the action's normal gates.
    internal static CharacterPsychology? Profile(BookEdition book,Scene scene,Reading state,
        string actor,string other,string? topic=null,string words="")
    {
        if (book.FormatVersion < BookEdition.PsychologyFormat || state.BookId != book.Id ||
            state.Edition != book.Edition || actor == other || actor == "source-narrator" || other == "source-narrator" ||
            book.FindScene(state.SceneId) is not { } here || here.HistoryScope != scene.HistoryScope ||
            CharacterReality.Identity(state,actor,other) is { State:not "recognized" }) return null;

        var after = LastDisguise(state,actor,other);
        var chapter = Math.Min(here.Chapter,scene.Chapter);
        bool OnRoute(string id) => book.FindScene(id) is { } origin &&
            origin.HistoryScope == scene.HistoryScope && origin.Chapter <= chapter;
        var records = state.SocialHistory.TakeLast(RelationshipHistoryLimit).Where(r => r.Revision > after &&
            r.Revision <= state.Revision && r.Minute <= state.Minute &&
            (r.ActorId == actor && r.SubjectId == other && (r.Attitude != null || r.Kind=="motive") ||
                r.Promise is { } p && p.Created > after && p.Audience.Contains(actor) &&
                (p.Debtor == actor && p.Creditor == other || p.Creditor == actor && p.Debtor == other)) &&
            OnRoute(r.SceneId)).ToList();
        var local = state with { SocialHistory=records };
        var policy = Policy(scene,actor,other);
        var attitude = SocialDynamics.Attitude(local,actor,other);
        var owes = false;
        var owed = false;
        foreach (var duty in Negotiations.Known(local,actor))
        {
            if (duty.Status != "accepted" || duty.Deadline < state.Minute || duty.Created <= after) continue;
            owes |= duty.Debtor == actor && duty.Creditor == other;
            owed |= duty.Creditor == actor && duty.Debtor == other;
        }

        var prior = Exchanges(book,state,actor,other,words,topic,OnRoute);
        var latest = state.CharacterMemories.TakeLast(RelationshipHistoryLimit).LastOrDefault(m =>
            m.CharacterId == actor && m.SubjectId == other && m.Kind == "emotional-encounter" &&
            m.Revision > after && m.Revision <= state.Revision && KnowledgeHistory.LearnedMinute(state,m) <= state.Minute &&
            OnRoute(m.SceneId));
        bool emotional = latest is { FollowedUp:false,ReportedBy:null,Confidential:false,TriggerActionId:{ } trigger } &&
            latest.Revision > 0 && latest.Revision <= state.Turns.Count &&
            state.Turns[latest.Revision-1] is { } turn && turn.Revision == latest.Revision &&
            turn.Minute <= state.Minute && turn.FromSceneId == latest.SceneId && turn.ActionId == trigger &&
            book.FindScene(latest.SceneId)?.ViewpointId == other &&
            book.EmotionalEffects.TryGetValue((latest.SceneId,trigger),out var effect) && effect.CharacterId == actor &&
            effect.Emotion == latest.Emotion && effect.Memory == latest.Item && KnowledgeHistory.Current(state,latest);

        SocialDecision? outlook = null, influence = null;
        bool contested = false;
        if (!string.IsNullOrWhiteSpace(topic ?? words))
        {
            var question = " " + StoryEngine.NormalizeWords(topic ?? words) + " ";
            var topics = records.Where(r => r.ActorId == actor && r.SubjectId == other && r.Kind == "motive" &&
                r.Interpretations != null && SocialDynamics.Mention(question,r.Key) >= 0)
                .Select(r => r.Key).Distinct().Take(2).ToArray();
            if (topics is [var subject])
            {
                var leads = MotiveInference.Latest(local,actor,other,subject).Where(s => s.Score > 0)
                    .OrderByDescending(s => s.Score).Take(2).ToArray();
                contested = leads.Length == 2 && leads[0].Score == leads[1].Score;
            }
            var history = PerspectiveHistory.For(book,here,state,actor,accounts:[])
                .Where(r => r.Scene.Chapter <= chapter &&
                    (r.Index == null || r.Revision < state.Turns.Count && state.Turns[r.Revision].Minute <= state.Minute))
                .ToArray();
            outlook = OutlookHistory.Reply(history,state,actor,other,question,after,
                Math.Max(after,LastDisguise(state,other,actor)));
            if (words.Length > 0) influence = Influence(book,scene,state,actor,other,question,after,history);
        }
        return new(policy?.Aim,attitude,emotional,owes,owed,contested,prior.Pressure,Limit(policy,attitude),outlook)
            { Repeated=prior.Repeated,Faded=prior.Faded,Influence=influence };
    }
}
