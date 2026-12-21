using System.Security.Cryptography;
using System.Text;

namespace Numa.Core;

internal static partial class ReplyHistory
{
    // The proposer can change sides more than once. Follow the newest shared
    // wording, even if an earlier proposal used the very same deadline.
    private static Encounter? CounterMeeting(BookEdition book, Scene scene, Reading state,
        SocialChange item, Agreement counter, Dictionary<int, SocialChange> agreements,
        int index, int entry, int position)
    {
        var latest = agreements[counter.Origin];
        var viewer = scene.ViewpointId;
        if (latest.Promise is not { Status: "accepted" or "countered", MessageId: null, DelegatedBy: null } current ||
            current.Proposer is not string proposer || proposer != current.Debtor && proposer != current.Creditor ||
            counter.Proposer != proposer || counter.Terms != current.Terms || counter.Deadline != current.Deadline ||
            counter.Debtor != current.Debtor || counter.Creditor != current.Creditor ||
            item.ActorId != current.Debtor || item.SubjectId != current.Creditor ||
            !counter.Audience.Contains(current.Debtor) || !counter.Audience.Contains(current.Creditor) ||
            !Negotiations.Actionable(state,current) ||
            current.Status == "accepted" && (latest.Revision >= entry || agreements.Values.Any(s =>
                s.Promise is { Status: "offered" or "countered" } next && next.Replaces == current.Origin))) return null;
        var id = viewer == current.Debtor ? current.Creditor : current.Debtor;
        if (scene.People.Find(p => p.Id == id) is not { } other || !Recognized(scene,state,id)) return null;

        var recipient = proposer == current.Debtor ? current.Creditor : current.Debtor;
        CharacterMemory? spoken = null, heard = null;
        for (var i = index; i >= 0 && state.CharacterMemories[i].Revision == item.Revision; i--)
        {
            var m = state.CharacterMemories[i];
            if (m.SceneId != item.SceneId || m.Confidential || m.ReportedBy != null ||
                m.ReceivedAt > item.Minute || m.ObservedAt > item.Minute || !ReadingConcepts.Remembered(state,m) ||
                !Negotiations.CounterMatches(book,item.Minute,m.Item,counter)) continue;
            if (m.CharacterId == proposer && m.SubjectId == recipient && m.Kind == "said-to") spoken ??= m;
            if (m.CharacterId == recipient && m.SubjectId == proposer && m.Kind == "heard-from") heard ??= m;
        }
        if (spoken == null || heard == null || spoken.Item != heard.Item || spoken.Language != heard.Language) return null;
        var memory = viewer == proposer ? spoken : heard;
        if (!PassageSafety.Allows(book,scene,state,KnowledgeHistory.Describe(state,memory))) return null;

        var key = AgreementKey("counter", current, position, proposer, counter.Replaces);
        return new(item with { Key = key }, other, memory,
            current.Status == "accepted" ? viewer == current.Creditor : viewer == recipient, current);
    }

    // Two forks can reuse an agreement number for different terms.
    private static string AgreementKey(string kind, Agreement current, int position, string proposer, int? replaces)
    {
        var identity = FormattableString.Invariant(
            $"{current.Origin}\n{position}\n{current.Debtor}\n{current.Creditor}\n{proposer}\n{current.Terms}\n{current.Deadline}\n{replaces}");
        return kind + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)), 0, 12).ToLowerInvariant();
    }
}
