namespace Numa.Core;

public static partial class ProfileTimeline
{
    // Motives compete, rather than cancelling each other out of the history.
    // An obligation is distinct from a willingness to offer another favour.
    private static int Willingness(ActiveProfile profile)
    {
        int gratitude = Math.Max(0, (profile.Directed("gratitude") ?? 50) - 50);
        int resentment = Math.Max(0, (profile.Directed("resentment") ?? 50) - 50);
        int trust = (profile.Directed("trust") ?? 50) - 50;
        return gratitude / 5 + trust / 6 - resentment / 3;
    }

    internal static bool GuardedOffer(BookEdition book, Reading state, string actor, string other)
    {
        var profile = Direct(book, state, actor, other);
        return profile.Directed("gratitude") >= 65 &&
            (profile.Directed("resentment") >= 65 || profile.Directed("trust") <= 35);
    }

    // Private plans are projections of verified events, not additional facts.
    // Rebuild them after a fork, correction, equipment return or change of role.
    private static void Unfinished(BookEdition book, Reading state, Scene here, string actor, Evolution history,
        Dictionary<(string Target, int Origin), SocialChange> fulfilled, List<ProfileIntention> plans)
    {
        string other = here.ViewpointId;
        if (actor == other || state.Revision != state.Turns.Count || here.Ending ||
            !RecallAllowed(here, state, actor, other) ||
            here.People.Find(p => p.Id == actor && p.CanConverse) is not { } person ||
            !SocialInteractions.Identified(here, state, person) ||
            plans.Any(p => p.TargetId == other && p.Kind == "respect" && p.Status == "pending")) return;
        bool duty = book.EventEntries[here.Id].Any(r => r.ActorId == actor && r.Routine?.ToolId != null);
        var question = history.Exchanges.LastOrDefault(e => e.From == actor && e.To == other && e.Kind == "question");
        if (!duty && question == null && !state.SocialHistory.TakeLast(256).Any(c => c.Kind == "reported-to" &&
            c.ActorId == other && c.SubjectId == actor)) return;
        int first = FirstVerifiedTurn(state);
        var owner = book.ProfileIdentities.At(actor, other, here.Chapter);
        bool SamePeople(Scene scene) => scene.HistoryScope == here.HistoryScope && scene.Chapter <= here.Chapter &&
            owner == book.ProfileIdentities.At(actor, other, scene.Chapter);
        bool OnPath(int revision, int minute) => revision >= first && revision <= state.Revision &&
            minute <= state.Turns[revision - 1].Minute && minute <= state.Minute &&
            (revision == 1 || state.Turns[revision - 2].Minute <= minute);
        void Plan(int origin, int chapter, string kind, int priority, string aim, string reason)
        {
            bool done = fulfilled.ContainsKey((other, origin));
            var blocker = SocialInteractions.IntentionBlock(book, here, state, actor);
            plans.Add(new(origin, chapter, actor, other, kind, aim, reason,
                "Wait for a private conversation.", priority, null,
                done ? "fulfilled" : blocker == null && state.Revision > origin ? "ready" : "pending")
            {
                Explanation = done ? "The question reached the other person." :
                    blocker ?? "A later pause or meeting can bring this up.",
                Duration = "Until raised or resolved"
            });
        }

        // PeerExchanges already verified the event, the two participants and
        // delivery in both directions. Silence is neither assent nor refusal.
        // A later answer, correction or fresh contact ends this opportunity.
        if (question != null && OnPath(question.Revision, question.Minute) &&
            !history.Exchanges.Any(e => e.To == actor && e.Topic == question.Topic && e.Received != null &&
                (e.Revision > question.Revision || e.Minute > question.Minute)) &&
            !state.CharacterMemories.TakeLast(HistoryLimit).Any(m => m.CharacterId == actor &&
                m.Topic == question.Topic && m.Revision > question.Revision && CharacterRecall.IsAccount(m)) &&
            !state.SocialHistory.TakeLast(HistoryLimit).Any(c => c.Revision > question.Revision && c.Kind == "exchange" &&
                (c.ActorId == actor && c.SubjectId == other || c.ActorId == other && c.SubjectId == actor) &&
                c.Response != "initiative"))
            Plan(question.Revision, question.Chapter, "reopen-inquiry", 66, "Return to a pending question",
                "The earlier question was delivered without an answer.");

        if (duty)
        {
            // Repeated missed slots strengthen one concern. A subsequent
            // completed shift ends that episode even if the tool moves again.
            foreach (var rule in book.EventEntries[here.Id].Where(r => r.ActorId == actor && r.Routine?.ToolId != null).Take(8))
            {
                if (!rule.Routine!.MissingAt(here, state, actor)) continue;
                var recent = state.Events.TakeLast(256).Reverse().Where(e => e.RuleId == rule.Id)
                    .TakeWhile(e => e.Outcome != EventOutcome.Applied)
                    .Where(e => e is { Outcome:EventOutcome.Cancelled, NoticedMissingTool:true, ResolvedRevision:int r } &&
                        e.ResolvedMinute == e.DueMinute && e.DueMinute > e.CauseMinute && OnPath(r, e.DueMinute))
                    .ToArray();
                if (recent.Length == 0) continue;
                Plan(recent[^1].ResolvedRevision!.Value, here.Chapter, "recover-tool", 65 + Math.Min(15, recent.Length * 3),
                    "Resume the interrupted work", "A necessary tool was missing at a scheduled attempt.");
                break;
            }
        }

        // A report and an independent inspection can disagree. Only the
        // recipient can ask its actual source, without exposing either text.
        var receipts = state.SocialHistory.TakeLast(256).Reverse().Where(c => c.Kind == "reported-to" &&
            c.ActorId == other && c.SubjectId == actor && c.EvidenceSource != null)
            .DistinctBy(c => c.Key).Take(4);
        foreach (var receipt in receipts)
        {
            if (!OnPath(receipt.Revision, receipt.Minute) || book.FindScene(receipt.SceneId) is not { } site ||
                !SamePeople(site)) continue;
            var evidence = KnowledgeHistory.Evidence(state, actor, receipt.Key,
                state.CharacterMemories.TakeLast(HistoryLimit).Reverse());
            if (evidence.FirstOrDefault(m => m.ReportedBy == other) is not { Kind:"account-heard" } report ||
                report.SubjectId != other || report.Revision != receipt.Revision || report.SceneId != site.Id ||
                report.ReceivedAt != receipt.Minute || report.EvidenceSource != receipt.EvidenceSource ||
                report.EvidenceVersion != receipt.EvidenceVersion || !CharacterAccounts.Reportable(book, state, report) ||
                !KnowledgeHistory.Current(state, report) || Attention.Partial(report) || report.ReportedSpeech ||
                KnowledgeHistory.Weigh(state, evidence) is not { Best:{ Kind:"account-observed" } observation, Rival:null } ||
                !KnowledgeHistory.Direct(observation) || observation.Revision <= report.Revision ||
                !OnPath(observation.Revision, KnowledgeHistory.ObservedMinute(state, observation)) ||
                !KnowledgeHistory.Current(state, observation) || !CharacterAccounts.Reportable(book, state, observation) ||
                observation.ReportedSpeech || Attention.Partial(observation) ||
                EvidenceLineage.SourceOf(report) == EvidenceLineage.SourceOf(observation) ||
                book.FindScene(observation.SceneId) is not { } observed || !SamePeople(observed) ||
                !StatementMeaning.Disagree(report, observation)) continue;
            Plan(observation.Revision, observed.Chapter, "compare-account", 75,
                "Check a conflicting report", "A later observation differs from what this person reported.");
            break;
        }
    }
}
