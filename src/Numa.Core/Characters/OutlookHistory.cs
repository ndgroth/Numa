namespace Numa.Core;

// A trend describes recent evidence in one reading. It is not a permanent
// trait or a new fact that other characters can look up.
public sealed record OutlookSource(string SceneId,int Chapter,int Revision,string Quote,int Delta);

public sealed record OutlookTrend(string Dimension,string Topic,string? TowardId,string? Other,
    int Balance,IReadOnlyList<OutlookSource> Evidence)
{
    public int Direction => Math.Sign(Balance);
    public bool Sustained => Math.Abs(Balance) >= 2;
}

public static partial class OutlookHistory
{
    private const int TrendLimit = 12;
    private const int SourceLimit = 8;

    public static IReadOnlyList<OutlookTrend> For(BookEdition book,Scene scene,Reading state,ushort current=0)
    {
        if (!Applicable(book,scene,state)) return [];
        var records = PerspectiveHistory.For(book,scene,state,scene.ViewpointId,current,[]);
        return FromRecords(book,scene,state,records);
    }

    private static bool Applicable(BookEdition book,Scene scene,Reading state) =>
        book.FormatVersion >= BookEdition.OutlookFormat && state.BookId == book.Id && state.Edition == book.Edition &&
        state.SceneId == scene.Id && scene.ViewpointId != "source-narrator" && scene.ReplyReturn == null &&
        !PovChoices.IsPicker(book,scene) && state.Branch == null && ReadingWorld.Position(state) < 0;

    // The notebook can reuse its already projected history. Test the same
    // disclosure rules for each quotation as the ordinary perspective list.
    internal static IReadOnlyList<OutlookTrend> FromRecords(BookEdition book,Scene scene,Reading state,
        IReadOnlyList<PerspectiveRecord> records)
    {
        if (!Applicable(book,scene,state)) return [];
        ushort? visible = null;
        bool Disclosed(PerspectiveRecord row)
        {
            if (row.Scene.ViewpointId != scene.ViewpointId || row.Scene.HistoryScope != scene.HistoryScope ||
                row.Scene.Chapter > scene.Chapter || row.Revision > state.Revision) return false;
            if (row.Revision == state.Revision)
            {
                visible ??= SceneContinuity.Passage(scene,state) == scene.Passage
                    ? PerspectiveHistory.Observed(book,scene,state) : (ushort)0;
                if (row.Scene.Id != scene.Id || row.Index is not int at || (visible.Value & (1 << at)) == 0) return false;
            }
            return PerspectiveHistory.Visible(book,scene,state,row);
        }
        return Collect(records,Disclosed);
    }

    // One chapter contributes at most one observation to a particular
    // subject and direction of relationship. Preserve earlier evidence
    // even after a later reversal has retired its status as "current".
    private static IReadOnlyList<OutlookTrend> Collect(IReadOnlyList<PerspectiveRecord> records,
        Func<PerspectiveRecord,bool> eligible)
    {
        var groups = new Dictionary<(string Dimension,string Topic,string? Peer),List<PerspectiveRecord>>();
        var order = new List<(string Dimension,string Topic,string? Peer)>();
        for (int i=records.Count-1;i>=0;i--)
        {
            var row = records[i];
            var entry = row.Evidence;
            if (row.Index == null || !PerspectiveEvidence.Outlook(entry.Kind)) continue;
            var key = (PerspectiveEvidence.Lane(entry.Kind),StoryEngine.MatchText(entry.Topic),entry.TowardId);
            if (!groups.TryGetValue(key,out var rows))
            {
                if (order.Count == TrendLimit || !eligible(row)) continue;
                groups.Add(key,rows=[]);
                order.Add(key);
            }
            else if (rows.Count == SourceLimit || rows.Any(r => r.Scene.Chapter == row.Scene.Chapter ||
                r.Evidence.Quote.Equals(entry.Quote,StringComparison.OrdinalIgnoreCase)) || !eligible(row)) continue;
            rows.Add(row);
        }
        var result = new List<OutlookTrend>(groups.Count);
        foreach (var key in order)
        {
            var rows = groups[key];
            var latest = rows[0];
            var evidence = rows.AsEnumerable().Reverse().Select(r => new OutlookSource(r.Scene.Id,r.Scene.Chapter,
                r.Revision,r.Evidence.Quote,PerspectiveEvidence.OutlookDelta(r.Evidence.Kind))).ToArray();
            result.Add(new(key.Dimension,latest.Evidence.Topic,key.Peer,latest.Other,
                evidence.Sum(s => s.Delta),evidence));
        }
        return result;
    }

    // The speaker can act on their own witnessed history. Only a response
    // type crosses the viewpoint boundary, never the underlying evidence.
    internal static SocialDecision? Reply(IReadOnlyList<PerspectiveRecord> records,Reading state,string actor,
        string other,string question,int after,int companionAfter)
    {
        var trends = Collect(records,r => r.Revision < state.Revision &&
            (r.Evidence.ParticipantId == null ? r.Scene.ViewpointId == actor :
                r.Evidence.ParticipantId == actor && r.Scene.ViewpointId == other && r.Revision > companionAfter) &&
            (r.Evidence.TowardId == null || r.Evidence.TowardId == other && r.Revision > after) &&
            SocialDynamics.Mention(question,r.Evidence.Topic) >= 0);
        if (trends.Count == 0 || trends.Select(t => StoryEngine.MatchText(t.Topic)).Distinct().Skip(1).Any())
            return null;
        // Boundaries and caution take priority over an inclination to
        // talk. Even easing a boundary can only invite clarification.
        bool Shift(string dimension,int direction) => trends.Any(t =>
            t.Dimension == dimension && t.Sustained && t.Direction == direction &&
            (t.Evidence[^1].Delta==direction || !PerspectiveEvidence.ExtendedOutlook(dimension+"-rises")));
        if (Shift("boundary",1)) return SocialDecision.Decline;
        if (Shift("fear",1) || Shift("assertiveness",-1)) return SocialDecision.Defer;
        if (Shift("vulnerability",1) || Shift("resentment",1)) return SocialDecision.Defer;
        if (Shift("conflict",1) || Shift("dependence",1) || Shift("obligation",1) ||
            Shift("influence",1) || Shift("authority",1)) return SocialDecision.WeighRisk;
        if (Shift("suspicion",1) || Shift("rivalry",1) || Shift("opposition",1) ||
            Shift("respect",-1) || Shift("cooperation",-1)) return SocialDecision.AskForEvidence;
        if (Shift("risk",-1)) return SocialDecision.WeighRisk;
        if (Shift("loyalty",-1)) return SocialDecision.AskForEvidence;
        if (Shift("confidence",-1) || Shift("boundary",-1)) return SocialDecision.Clarify;
        // A changed desire can prompt a question about this subject. Neither
        // direction invites an activity or overrides a reservation above.
        if (Shift("desire",1) || Shift("desire",-1)) return SocialDecision.Clarify;
        if (Shift("assertiveness",1)) return SocialDecision.AskForEvidence;
        if (Shift("resolve",-1) || Shift("affection",-1)) return SocialDecision.Clarify;
        if (Shift("cooperation",1) || Shift("resolve",1)) return SocialDecision.Explore;
        if (Shift("affection",1) || Shift("respect",1) || Shift("admiration",1)) return SocialDecision.Invite;
        if (Shift("risk",1)) return SocialDecision.Explore;
        if (Shift("confidence",1) || Shift("loyalty",1) || Shift("fear",-1)) return SocialDecision.Invite;
        return null;
    }
}
