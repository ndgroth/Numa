namespace Numa.Core;

public static partial class KnowledgeHistory
{
    internal readonly record struct Assessment(CharacterMemory? Best, CharacterMemory? Rival = null);

    // Every claim is judged from this observer's receipts. ReceivedAt controls
    // when the evidence becomes available, ObservedAt when it was true.
    internal static CharacterMemory[] Evidence(Reading state, string observer, string topic,
        IEnumerable<CharacterMemory>? newestFirst = null) =>
        (newestFirst ?? state.CharacterMemories.AsEnumerable().Reverse())
            .Where(m => m.CharacterId == observer && (m.Topic ?? m.EventId) == topic &&
                m.Revision <= state.Revision && LearnedMinute(state,m) <= state.Minute &&
                (CharacterRecall.IsAccount(m) || m.Kind == "event-observation") &&
                !m.Item.EndsWith('?') && ReadingConcepts.Remembered(state,m) && !CorrectionHistory.Superseded(state,m))
            .DistinctBy(m => (EvidenceLineage.SourceOf(m),m.Kind,m.Item,m.ObservedAt,m.ValidUntil))
            .Take(64).OrderByDescending(m => ObservedMinute(state,m)).ToArray();

    internal static bool Direct(CharacterMemory m) => m.ReportedBy == null &&
        m.Kind is "account-observed" or "account-correction" or "event-observation";

    public static CharacterMemory? Preferred(Reading state,string observer,string topic) =>
        Weigh(state,Evidence(state,observer,topic)) is { Best: { } best, Rival:null } &&
            Current(state,best) ? best : null;

    // Include the latest receipt from an origin even if it is now expired.
    // Otherwise an old version could reappear as supporting evidence.
    internal static CharacterMemory[] Supporting(Reading state, CharacterMemory[] ordered)
    {
        if (ordered.Length == 0 || !Current(state,ordered[0])) return [];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var current = new List<CharacterMemory>();
        foreach (var m in ordered)
        {
            // A late letter cannot change an observation that took place
            // after it was written, or count as extra support for the old state.
            if (seen.Add(EvidenceLineage.SourceOf(m)) && Current(state,m) &&
                !current.Any(n => (Direct(n) || n.ValidUntil != null) &&
                    ObservedMinute(state,n) > ObservedMinute(state,m) && StatementMeaning.Disagree(n,m)))
                current.Add(m);
            if (m.Change != null && Direct(m)) break;
            // A third party can retract their own testimony. They cannot
            // retract another witness's observation on the viewer's behalf.
            if (m.Kind == "account-correction" && m.ReportedBy == null) break;
        }
        return [..current];
    }

    internal static Assessment Weigh(Reading state, CharacterMemory[] ordered)
    {
        if (ordered.Length == 0) return default;
        var latest = ordered[0];
        if (ordered.Length == 1 || !Current(state,latest)) return new(latest);
        var current = Supporting(state,ordered);
        if (current.Length == 0) return default;
        if (current.Length == 1 || !current.Any(m => StatementMeaning.Disagree(current[0],m)))
            return new(current[0]);

        var weighted = current.Select(m => (Memory:m, Weight:Weight(state,m))).ToArray();
        int Support(CharacterMemory claim)
        {
            int best = 0, count = 0;
            foreach (var (witness,weight) in weighted)
            {
                if (!StatementMeaning.Equivalent(witness.Item,claim.Item,
                        StatementMeaning.SharedDays(witness.PaidDaysPerWeek,claim.PaidDaysPerWeek))) continue;
                count++;
                best = Math.Max(best,weight);
            }
            // Independent support can outweigh a better connected single
            // witness. An arbitrary number of rumours cannot swamp direct sight.
            return best + Math.Clamp(count - 1,0,3);
        }

        var ranked = current.Select(m => (Memory:m, Score:Support(m)))
            .OrderByDescending(pair => pair.Score).ThenByDescending(pair => ObservedMinute(state,pair.Memory))
            .ThenBy(pair => EvidenceLineage.SourceOf(pair.Memory),StringComparer.Ordinal).ToArray();
        var first = ranked[0];
        var rival = ranked.FirstOrDefault(pair => pair.Score == first.Score &&
            StatementMeaning.Disagree(first.Memory,pair.Memory));
        return new(first.Memory,rival.Memory);
    }

    private static int Weight(Reading state,CharacterMemory memory)
    {
        if (Direct(memory)) return 9;
        if (memory.ReportedBy is not { } speaker) return 3;
        var observer = memory.CharacterId;
        var standing = state.SocialHistory.FindLast(s => s.Revision <= state.Revision && s.Minute <= state.Minute &&
            s.ActorId == observer && s.SubjectId == speaker && s.Attitude != null)?.Attitude ?? new();
        // Only a motive the observer has inferred can discount testimony.
        // Never consult the speaker's secret goals or an author's truth marker.
        var estimate = state.SocialHistory.FindLast(s => s.Revision <= state.Revision && s.Minute <= state.Minute &&
            s.ActorId == observer && s.Estimate is { Aspect:"desire" or "intention", AboutId:null } e &&
            e.SubjectId == speaker && e.Topic == memory.Topic);
        var interested = estimate?.Estimate is { } aim &&
            StatementMeaning.Equivalent(aim.Text,memory.Item,memory.PaidDaysPerWeek);
        var accuracy = memory.Topic == null ? 0 : Reliability(state,observer,speaker,memory.Topic,memory.InCompany);
        return 3 + Math.Clamp(standing.Trust + standing.Reputation - standing.Suspicion + accuracy -
            (interested ? 2 : 0),-2,2);
    }
}
