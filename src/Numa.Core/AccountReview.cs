namespace Numa.Core;

public sealed record ReviewedAccount(string Topic, string Text, int Revision, bool Direct, bool Conflict,
    bool Stale, string? Speaker);

public static class AccountReview
{
    // Keep source IDs and the link to an opposing statement inside Core.
    internal sealed record Entry(ReviewedAccount Row, CharacterMemory Memory, bool Supporting, CharacterMemory? Rival);

    internal static bool Covers(CharacterMemory memory) =>
        !string.IsNullOrWhiteSpace(memory.Topic) &&
        memory.Kind is "account-observed" or "event-observation" or "account-heard" or "account-correction";

    public static IReadOnlyList<ReviewedAccount> For(BookEdition book, Scene scene, Reading state) =>
        Entries(book,scene,state).Select(entry => entry.Row).ToArray();

    internal static bool Visible(BookEdition book, Scene scene, Reading state, CharacterMemory m)
    {
        bool Safe(string line) => PassageSafety.Allows(book, scene, state, line);
        return m.CharacterId == scene.ViewpointId && !m.Confidential && m.Revision >= 0 && m.Revision <= state.Revision &&
            Covers(m) && m.Item.Length is > 0 and <= 1000 && !m.Item.TrimEnd().EndsWith('?') &&
            KnowledgeHistory.ObservedMinute(state,m) <= state.Minute && KnowledgeHistory.LearnedMinute(state,m) <= state.Minute &&
            CharacterAccounts.PublicTopic(book,m) && ReadingConcepts.Remembered(state,m) &&
            (KnowledgeHistory.Direct(m) || !CharacterReality.Masked(scene,state,m.ReportedBy ?? m.SubjectId)) &&
            Safe(m.Topic!) && Safe(m.Item) && (Speaker(m) is not { } name || Safe(name));
    }

    internal static Entry[] Entries(BookEdition book, Scene scene, Reading state)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || state.SceneId != scene.Id ||
            book.FindScene(state.SceneId) != scene.Canonical || scene.ViewpointId == "source-narrator") return [];
        var actor = scene.ViewpointId;

        // A private correction or an undelivered letter cannot retire a public
        // account. Apply correction, expiry and comparison to this view only.
        var visible = state.CharacterMemories.AsEnumerable().Reverse()
            .Where(m => Visible(book, scene, state, m)).Take(64).Reverse().ToList();
        if (visible.Count == 0) return [];
        var personal = state with { CharacterMemories = visible };
        // Some dialogue and legacy receipts carry a correction from a named
        // speaker without a version number. Respect that speaker's retraction.
        var corrections = visible.Where(m => m.Kind == "account-correction" && m.ReportedBy != null).Reverse().ToArray();
        var recent = CharacterRecall.Candidates(scene,personal,null,null).Reverse()
            .Where(m => CharacterRecall.AccountConfidence(m,corrections) != KnowledgeConfidence.Unknown).ToArray();
        var supporting = new HashSet<CharacterMemory>();
        var rivals = new Dictionary<CharacterMemory,CharacterMemory>();
        foreach (var group in recent.GroupBy(m => m.Topic!))
        {
            var history = KnowledgeHistory.Evidence(personal,actor,group.Key,group);
            var current = KnowledgeHistory.Supporting(personal,history);
            supporting.UnionWith(current);
            foreach (var account in current)
                if (Array.Find(current, other => StatementMeaning.Disagree(account,other)) is { } rival)
                    rivals[account] = rival;
        }

        var entries = new List<Entry>(recent.Length);
        foreach (var m in recent)
        {
            bool direct = KnowledgeHistory.Direct(m);
            bool stale = KnowledgeHistory.Stale(personal,m);
            var rival = rivals.GetValueOrDefault(m);
            var speaker = Speaker(m);
            string source = direct ? "I observed" : $"From {speaker ?? "an unnamed source"}";
            if (m.Kind == "account-correction") source = direct ? "My correction" : $"Correction from {speaker ?? "an unnamed source"}";
            int observed = KnowledgeHistory.ObservedMinute(personal,m);
            string time = m.ReceivedAt is int received && received > observed
                ? $"minute {observed}, received at minute {received}" : $"minute {observed}";
            string status = stale ? "Out of date. " : rival != null ? "Accounts differ. " : "";
            string text = $"{status}{source} ({time}) — {m.Item}";
            if (!PassageSafety.Allows(book, scene, state, text)) continue;
            entries.Add(new(new(m.Topic!,text,m.Revision,direct,rival != null,stale,speaker),m,supporting.Contains(m),rival));
        }
        return [..entries];
    }

    private static string? Speaker(CharacterMemory m) =>
        (m.Kind == "account-heard" || m.ReportedBy != null) && !string.IsNullOrWhiteSpace(m.SubjectName)
            ? m.SubjectName : null;
}
