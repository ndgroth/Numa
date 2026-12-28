namespace Numa.Core;

internal static partial class CharacterDeliberation
{
    // A listener's unspoken reaction is private. The speaker can adapt to
    // what they have since observed about that listener on this subject.
    private static SocialDecision? Influence(BookEdition book,Scene scene,Reading state,
        string actor,string other,string question,int after,IReadOnlyList<PerspectiveRecord> records)
    {
        var current = records.Reverse()
            .Where(r => r.Current && r.Revision > after && r.Revision < state.Revision &&
                r.Evidence.TowardId == other && SocialDynamics.Mention(question,r.Evidence.Topic) >= 0)
            .ToArray();
        var display = current.FirstOrDefault(r => r.Evidence.Kind is "withholds" or "pretends");
        if (display != null)
        {
            string key = StoryEngine.MatchText(display.Evidence.Topic);
            var exposure = current.FirstOrDefault(r => r.Index.HasValue && r.Revision > display.Revision &&
                PerspectiveEvidence.Exposure(r.Evidence.Kind) &&
                StoryEngine.MatchText(r.Evidence.Topic) == key);
            if (Feedback(book,scene,state,actor,other,display,key,exposure?.Revision) is { } response)
                return response;
            if (exposure != null) return exposure.Evidence.Kind == "knows-exposure" ?
                SocialDecision.CheckAwareness : SocialDecision.AskForEvidence;

            // An observed decision to withhold still stands. An assertion
            // alone simply retains the existing audience-specific answer.
            return display.Index.HasValue ? SocialDecision.Defer : null;
        }
        return current.FirstOrDefault(r => r.Index.HasValue &&
            r.Evidence.Kind is "trust-rises" or "trust-falls")?.Evidence.Kind switch
        {
            "trust-falls" => SocialDecision.AskForEvidence,
            "trust-rises" => SocialDecision.Invite,
            _ => null
        };
    }

    private static SocialDecision? Feedback(BookEdition book,Scene scene,Reading state,string actor,string other,
        PerspectiveRecord display,string key,int? exposure)
    {
        foreach (var receipt in state.SocialHistory.TakeLast(Horizon).Reverse())
        {
            if (receipt.Kind is not ("asserted" or "heard" or "estimate") ||
                receipt.ActorId != actor || receipt.SubjectId != other ||
                receipt.Revision >= state.Revision || receipt.Revision < display.Revision ||
                exposure is int known && receipt.Revision <= known || receipt.Minute > state.Minute ||
                book.FindScene(receipt.SceneId) is not { } origin ||
                origin.HistoryScope != scene.HistoryScope || origin.Chapter > scene.Chapter ||
                StoryEngine.MatchText(receipt.Key) != key) continue;

            // An authored exchange may include a claim and the listener's
            // reply in one turn. Stop at the latest assertion in that turn.
            if (receipt.Kind == "asserted" || display.Index.HasValue && receipt.Revision == display.Revision) break;
            if (receipt.Kind == "estimate" && receipt.Estimate is { } estimate &&
                estimate.SubjectId == other && StoryEngine.MatchText(estimate.Topic) == key &&
                (estimate.AboutId == null || estimate.AboutId == actor) &&
                receipt.QuestionEstimateUntil == null && CurrentEstimate(state,receipt))
            {
                if (estimate.Aspect == "suspicion") return SocialDecision.AskForEvidence;
                if (estimate.Aspect == "knowledge") return SocialDecision.CheckAwareness;
                if (estimate is { Aspect:"belief",AboutId:null } && !display.Index.HasValue)
                    return StatementMeaning.Compare(display.Evidence.Quote,estimate.Text) switch
                    {
                        ClaimRelation.Equivalent => SocialDecision.CheckUnderstanding,
                        ClaimRelation.Contradictory => SocialDecision.AskForEvidence,
                        _ => null
                    };
            }
            if (!display.Index.HasValue && receipt is { Kind:"heard",Claim:{ } account } &&
                StatementMeaning.Contradicts(display.Evidence.Quote,account.Text,account.PaidDaysPerWeek) &&
                state.CharacterMemories.TakeLast(Horizon).Any(m => m.CharacterId == actor && m.SubjectId == other &&
                    m.Revision == receipt.Revision && m.SceneId == receipt.SceneId && m.Kind == "heard-from" &&
                    !m.Confidential && m.Item == account.Text && KnowledgeHistory.Current(state,m)))
                return SocialDecision.AskForEvidence;
        }
        return null;
    }
}
