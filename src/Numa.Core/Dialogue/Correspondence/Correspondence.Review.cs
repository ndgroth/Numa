namespace Numa.Core;

public enum MailFollowUpKind { AwaitingReply, Reply, Understanding, Corrected, Expired, Confidential }
public sealed record MailFollowUp(MailFollowUpKind Kind, string Text);

internal sealed record ReviewedMail(string Direction, string Channel, string Status, string? Person,
    string Text, int Revision)
{
    internal IReadOnlyList<MailFollowUp> FollowUps { get; init; } = [];
    internal int? ReplyDeadline { get; init; }
    internal string Summary => $"{Direction}{(Person == null ? "" : (Direction == "Received" ? " from " : " to ") + Person)}" +
        $" · {Channel}{(Status is "sent" or "drafted" or "understood" ? "" : " · " + Status)} · {Text}" +
        string.Concat(FollowUps.Select(f => " · " + f.Text));
}

public static partial class Correspondence
{
    private static bool Written(MessageRecord message) => message.Channel is "letter" or "email" or "text";

    // Delivery discloses the existence of an envelope. Its words, topic and
    // the sender's private intentions are not evidence of understanding.
    internal static int Unread(Reading state, string actor) =>
        Mailbox(state).Count(m => Written(m) && m.Recipient == actor && m.RecipientStatus == "delivered");

    internal static IEnumerable<ReviewedMail> Review(BookEdition book, Scene scene, Reading state)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || state.SceneId != scene.Id ||
            book.FindScene(state.SceneId)?.ViewpointId != scene.ViewpointId) yield break;
        var actor = scene.ViewpointId;
        var latest = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var corrected = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string,MessageRecord>? sentLetters = null;
        // A later read receipt changes delivery status, never the original
        // turn of sending. Only an actual understanding receipt unlocks text.
        foreach (var change in state.SocialHistory.AsEnumerable().Reverse())
        {
            if (change.Revision > state.Revision || change.Minute > state.Minute ||
                change.Message is not { } m || !Written(m) || Known(m,actor,state.Minute) is not { } status) continue;
            latest.TryAdd(m.Id,status);
            var current = latest[m.Id];
            if (current == "abandoned" || change.ActorId != actor) continue;
            bool sent = m.Sender == actor;
            bool draft = current == "drafted";
            if (sent ? m.SenderStatus != (draft ? "drafted" : "sent") : m.RecipientStatus != "understood") continue;
            if (!seen.Add(m.Id)) continue;
            var other = sent ? m.Recipient : m.Sender;
            if (CharacterReality.Masked(scene,state,other)) continue;
            var text = sent ? m.Text : m.MisunderstoodAs ?? m.Text;
            if (!PassageSafety.Allows(book,scene,state,text)) continue;
            var name = ReadingReview.Person(book,scene,state,other);
            int? deadline = sent && current is "read" or "delivered" or "unanswered" ? m.ReplyDeadline : null;
            List<MailFollowUp> followUps = [];
            if (deadline is int due)
                followUps.Add(new(MailFollowUpKind.AwaitingReply, due == state.Minute ? "Reply due now" :
                    due < state.Minute ? $"Reply overdue by {state.Minute-due} min" : $"Reply due in {due-state.Minute} min"));

            // Only quote a letter this character actually sent to this writer.
            // A forward's source can belong to someone else's conversation.
            if (!sent && m is { IsReply:true, SourceId:{ } parent })
            {
                sentLetters ??= SentLetters(state,actor);
                if (sentLetters.TryGetValue(parent,out var original) && original.Recipient == m.Sender &&
                    PassageSafety.Allows(book,scene,state,original.Text))
                    followUps.Add(new(MailFollowUpKind.Reply, $"In reply to “{original.Text}”"));
            }
            if (sent && !draft && m.Intent == "information" && m.Confidence == null && m.Commitment == null && book.FormatVersion >= 22 &&
                Acknowledgement(state,m.Id,actor) is { } receipt)
                followUps.Add(new(MailFollowUpKind.Understanding,UnderstandingLabel(receipt)));
            // A clarification repairs the recipient's interpretation. Only a
            // replacement statement revises what the sender actually wrote.
            if (sent && !draft && m.Corrects is { } older && m.SourceId == null) corrected.Add(older);
            if (corrected.Contains(m.Id) || m.EvidenceVersion is int version &&
                CorrectionHistory.Superseded(state,actor,Source(state,m),version,m.Topic))
                followUps.Add(new(MailFollowUpKind.Corrected,"Since corrected"));
            if (m.ValidUntil <= state.Minute)
                followUps.Add(new(MailFollowUpKind.Expired,"Information expired"));
            if (Confidential(m) && Confidence(state,m.Id,actor) is { } confidence)
            {
                string request = m.Confidence == "private" ? "Keep private" : "Withhold source";
                followUps.Add(new(MailFollowUpKind.Confidential,$"{request} · {confidence}"));
            }
            yield return new(!sent ? "Received" : draft ? "Draft" : "Sent",m.Channel,current,name,text,change.Revision)
                { FollowUps=followUps, ReplyDeadline=deadline };
        }
    }

    private static string UnderstandingLabel(string receipt) => receipt switch
    {
        "accurate" => "Repeated back accurately",
        "misunderstood" => "Repeated back differently",
        "accepted" => "Recipient accepted the information",
        "disputed" => "Recipient disputed the information",
        "acted" => "Recipient reported acting on it",
        "clarified" => "Understanding clarified",
        _ => "Understanding unconfirmed"
    };

    private static Dictionary<string,MessageRecord> SentLetters(Reading state,string actor)
    {
        var letters = new Dictionary<string,MessageRecord>(StringComparer.Ordinal);
        foreach (var change in state.SocialHistory)
            if (change.Revision <= state.Revision && change.Minute <= state.Minute && change.ActorId == actor &&
                change.Message is { SenderStatus:"sent" } m && m.Sender == actor && Written(m))
                letters.TryAdd(m.Id,m);
        return letters;
    }
}
