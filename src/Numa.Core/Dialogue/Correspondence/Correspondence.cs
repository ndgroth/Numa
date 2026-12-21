using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed record MessageReply(string Intent, string Text);
public sealed record MessageCommitment(string Terms, string ResultFact, int WithinMinutes);

// The published choice names a communication. Only a committed transmission
// creates an envelope, with its own immutable wording and independent delivery.
public sealed record MessageOperation(string Id, string Kind, string Evidence)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Confidence { get; init; }
    [JsonIgnore] public bool UsesFormat23 => Confidence != null;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Acknowledgement { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MisunderstoodAs { get; init; }
    [JsonIgnore] public bool UsesFormat22 => Acknowledgement != null || MisunderstoodAs != null;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FindingKey { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Corrects { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Intent { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<MessageReply>? Replies { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MessageCommitment? Commitment { get; init; }
    [JsonIgnore] public bool UsesFormat20 => Intent != null || Replies != null || Commitment != null;
    public int? ValidForMinutes { get; init; }
    public string? CarrierId { get; init; }
    public string? AttachmentId { get; init; }
    public string? RecipientId { get; init; }
    public string? Channel { get; init; }
    public string? Topic { get; init; }
    public string? Text { get; init; }
    public string? Language { get; init; }
    public string? SourceId { get; init; }
    public int Delay { get; init; }
    public int? ReplyWithin { get; init; }
    public bool ReadReceipt { get; init; }
}

public sealed record MessageRequirement(string Id, string Status)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Confidence { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Acknowledgement { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Intent { get; init; }
}

public sealed record MessageRecord(string Id, string Sender, string Recipient, string Channel, string Topic,
    string Text, string? Language, string SenderStatus, string? RecipientStatus = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Confidence { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Acknowledgement { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MisunderstoodAs { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Corrects { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EvidenceVersion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Intent { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MessageCommitment? Commitment { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? SentAt { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ValidUntil { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CarrierId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? AttachmentId { get; init; }
    public int? DeliveryMinute { get; init; }
    public int? ReplyDeadline { get; init; }
    public string? SourceId { get; init; }
    public bool IsReply { get; init; }
    public bool ReadReceipt { get; init; }
}

public static partial class Correspondence
{
    internal static MessageRecord? Latest(Reading state, string id) =>
        state.SocialHistory.FindLast(s => s.Key == id && s.Message != null &&
            s.Revision <= state.Revision && s.Minute <= state.Minute)?.Message;

    // Copies of a message preserve the source of the assertion. An answer
    // has its own author and starts a new chain.
    public static string Source(Reading state, MessageRecord message)
    {
        for (int i = 0; i < 16; i++)
        {
            string? parentId=message.Corrects ?? (message.IsReply ? null : message.SourceId);
            if (parentId == null || Latest(state, parentId) is not { } parent) break;
            message = parent;
        }
        return "message/" + message.Id;
    }

    private static IEnumerable<MessageRecord> Mailbox(Reading state) =>
        state.SocialHistory.AsEnumerable().Reverse().Where(s => s.Message != null && s.Revision <= state.Revision &&
            s.Minute <= state.Minute)
            .Select(s => s.Message!).DistinctBy(m => m.Id);

    // Sender knowledge comes exclusively from receipts, time and replies.
    private static string? Known(MessageRecord message, string actor, int minute)
    {
        if (message.Sender != actor)
            return message.Recipient == actor ? message.RecipientStatus : null;
        return message.ReplyDeadline <= minute && message.SenderStatus is "delivered" or "read"
            ? "unanswered" : message.SenderStatus;
    }

    public static string? Status(Reading state, string id, string actor) =>
        Latest(state, id) is { } message ? Known(message, actor, state.Minute) : null;

    internal static IEnumerable<string> Visible(BookEdition book, Scene scene, Reading state)
    {
        if (!book.HasMessages) yield break;
        foreach (var message in Mailbox(state))
        {
            var status = Known(message, scene.ViewpointId, state.Minute);
            if (status == null || status == "abandoned") continue;
            var knows = message.Sender == scene.ViewpointId || status is "understood" or "answered" or "forwarded";
            var line = !knows ? $"{message.Channel} · {status}" :
                message.Intent == null ? $"{message.Topic} · {message.Channel} · {status}" :
                $"{message.Topic} · {message.Channel} · {status} · {message.Intent}";
            if (message.Confidence!=null && Confidence(state,message.Id,scene.ViewpointId) is { } confidence)
                line+=" · "+(message.Confidence=="private" ? "keep private" : "withhold source")+" · "+confidence;
            else if (book.FormatVersion>=22 && Acknowledgement(state,message.Id,scene.ViewpointId) is { } receipt)
                line += " · " + (receipt=="pending" ? "understanding unconfirmed" : receipt);
            if (PassageSafety.Allows(book, scene, state, line)) yield return line;
        }
    }

    internal static bool Eligible(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        var actor = scene.ViewpointId;
        if (action.Discretion is { } policy && !policy.Eligible(scene,state)) return false;
        if (action.MessageRequires is { } gate && (Status(state, gate.Id, actor) != gate.Status ||
            gate.Confidence != null && Confidence(state,gate.Id,actor) != gate.Confidence ||
            gate.Acknowledgement != null && Acknowledgement(state,gate.Id,actor) != gate.Acknowledgement ||
            gate.Intent != null && Latest(state,gate.Id)?.Intent != gate.Intent)) return false;
        if (action.Message is not { } op) return true;
        var current = Latest(state, op.Id);
        if (op.Corrects is { } older &&
            (Latest(state,older) is not { } previous || previous.Sender != actor || previous.Recipient != op.RecipientId ||
             previous.Topic != op.Topic || previous.SenderStatus is "abandoned" or "drafted" ||
             previous.Intent != "information" || previous.Commitment != null ||
             Mailbox(state).Any(m => m.Sender == actor && m.Corrects == previous.Id && m.Acknowledgement != "clarify"))) return false;
        if (op.SourceId is { } sourceId)
        {
            var source = Latest(state, sourceId);
            if (current != null || source?.Recipient != actor || !Authorised(book,scene,state,source,op)) return false;
            if (op.Kind == "answer" && op.RecipientId != source.Sender) return false;
            if (op.Acknowledgement != null && !CanAcknowledge(state,source,op.Acknowledgement)) return false;
            if (op.Confidence=="anonymous" ? !CurrentTip(state,source) : Superseded(state,source)) return false;
        }
        var channel = current?.Channel ?? op.Channel;
        var language = current?.Language ?? op.Language;
        bool call = channel == "phone";
        if (call && op.Kind is "send" or "answer" or "forward" &&
            !CharacterDialogue.Speaks(scene, actor, language)) return false;
        if (op.Kind is "draft" or "answer" or "forward" || op.Kind == "send" && op.Text != null)
            return current == null;
        if (current == null) return false;
        if (op.Kind is "revise" or "abandon" or "send")
            return current.Sender == actor && current.SenderStatus == "drafted" &&
                (op.Kind != "revise" || op.Text != current.Text);
        if (actor != current.Recipient) return false;
        if (op.Kind == "ignore") return current.RecipientStatus is "delivered" or "read" or "understood";
        if (op.Kind == "read")
            return current.RecipientStatus is "delivered" or "ignored" &&
                WorldRules.CanSense(scene, actor, call ? "hearing" : "sight") &&
                CharacterSchedules.CanRespond(book, state, actor, state.Minute);
        return op.Kind == "understand" && current.RecipientStatus == "read" &&
            CharacterDialogue.Understands(scene, actor, language) &&
            PassageSafety.Allows(book, scene, state, current.MisunderstoodAs ?? current.Text);
    }

    private static SocialChange Receipt(Reading state, MessageRecord message, string actor, int minute) =>
        new(state.Revision, state.SceneId, message.Id, actor,
            actor == message.Sender ? message.Recipient : message.Sender, "message")
            { Minute = minute, Message = message };

    internal static Reading Record(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (!book.HasMessages) return state;
        var actor = scene.ViewpointId;
        if (action.Message is not { } op) return Deliver(book, state);
        var original = op.SourceId == null ? null : Latest(state, op.SourceId);
        var current = Latest(state, op.Id);
        var history = new List<SocialChange>(state.SocialHistory);
        void Keep(MessageRecord record, string owner) => history.Add(Receipt(state, record, owner, state.Minute));
        string? Meaning() => book.FormatVersion < 20 ? null : op.Intent ?? IntentOf(op.Text!);
        MessageRecord? promised = null;
        bool learned = false;
        switch (op.Kind)
        {
            case "draft":
                Keep(new(op.Id, actor, op.RecipientId!, op.Channel!, op.Topic!, op.Text!, op.Language, "drafted")
                    { Intent=Meaning(), Commitment=op.Commitment }, actor);
                break;
            case "revise":
                Keep(current! with { Text = op.Text!, Topic=op.Topic ?? current.Topic,
                    Intent=Meaning(), Commitment=op.Commitment }, actor);
                break;
            case "abandon":
                Keep(current! with { SenderStatus = "abandoned" }, actor);
                break;
            case "send":
            case "forward":
            case "answer":
                if (original != null)
                {
                    Keep(original with { RecipientStatus = op.Kind == "forward" ? "forwarded" : "answered" }, actor);
                    if (Confidential(original))
                        history.Add(op.Kind=="answer" ? AgreementReceipt(state,original,actor,op.Confidence!) :
                            Disposition(state,original,op.Confidence=="betray" ? "betrayed" : "honoured","forward"));
                }
                var envelope = current ?? new MessageRecord(op.Id, actor, op.RecipientId!, op.Channel!,
                    op.Topic ?? original!.Topic, op.Text ?? original!.Text,
                    op.Kind == "forward" ? original!.Language : op.Language, "sent")
                    { Intent=op.Kind=="forward" ? original!.Intent : Meaning(), Commitment=op.Commitment,
                      Acknowledgement=op.Acknowledgement, MisunderstoodAs=op.MisunderstoodAs, Confidence=op.Confidence };
                if (op.Confidence=="betray" && original!=null)
                {
                    var name=KnownWriter(state,original) ?? throw new InvalidOperationException("The writer is unknown.");
                    envelope=envelope with { Text=name+" wrote, “"+original.Text+"”" };
                }
                var due = (long)state.Minute + op.Delay;
                if (due + (op.ReplyWithin ?? 0) > int.MaxValue)
                    throw new InvalidOperationException("The delivery exceeds the story clock.");
                var clarified = op.Acknowledgement=="clarify" ? Latest(state,original!.SourceId!) : null;
                var sent = envelope with { SenderStatus = "sent", DeliveryMinute = (int)due, ReadReceipt = op.ReadReceipt,
                    Corrects = op.Kind == "forward" ? original!.Corrects : clarified?.Id ?? op.Corrects,
                    EvidenceVersion = book.FormatVersion < 21 ? null : op.Kind == "forward" ? original!.EvidenceVersion :
                        clarified != null ? (clarified.EvidenceVersion ?? 0)+1 :
                        op.Corrects is { } older ? NextVersion(Latest(state,older)!) : 0,
                    SentAt = op.Kind == "forward" ? original!.SentAt : clarified?.SentAt ?? state.Minute,
                    ValidUntil = op.Kind == "forward" ? original!.ValidUntil : clarified != null ? clarified.ValidUntil :
                        op.ValidForMinutes is int valid ? (int)Math.Min(int.MaxValue, (long)state.Minute + valid) : null,
                    CarrierId = op.CarrierId, AttachmentId = op.AttachmentId,
                    ReplyDeadline = (int)due + op.ReplyWithin, SourceId = op.SourceId, IsReply = op.Kind == "answer" };
                Keep(sent,actor);
                if (sent.Commitment != null) promised = sent;
                break;
            case "read":
                Keep(current! with { RecipientStatus = "read",
                    SenderStatus = current.ReadReceipt ? "read" : current.SenderStatus }, actor);
                break;
            case "ignore":
                Keep(current! with { RecipientStatus = "ignored" }, actor);
                break;
            case "understand":
                Keep(current! with { RecipientStatus = "understood" }, actor);
                // Rereading displays the wording again. It cannot create a
                // second witness, refresh an expiry or reinstate a withdrawn claim.
                if (state.SocialHistory.Exists(s => s.Revision <= state.Revision && s.Minute <= state.Minute && s.Key == op.Id &&
                    s.Message is { RecipientStatus: "understood" })) break;
                if (current.Commitment != null) { promised=current; learned=true; }
                if (current.IsReply && Latest(state, current.SourceId!) is { } parent && parent.Sender == actor)
                {
                    Keep(parent with { SenderStatus = "answered" }, actor);
                    RecordAcknowledgement(state,history,parent,current);
                    if (current.Confidence is "accept" or "decline")
                        history.Add(AgreementReceipt(state,parent,actor,current.Confidence));
                    if (current.Confidence=="accept" && ProofAfterAcceptance(state,parent) is { } priorProof)
                        history.Add(priorProof);
                }
                if (ReturnedCopy(state,current) is { } breach) history.Add(breach);
                var speaker = CharacterReality.Identity(state, actor, current.Sender)?.Detail ??
                    scene.People.Find(p => p.Id == current.Sender)?.Name ?? book.CastById?.GetValueOrDefault(current.Sender)?.Name;
                if (speaker != null && !PassageSafety.Allows(book, scene, state, speaker)) speaker = null;
                // Understanding a statement is evidence for its recipient.
                // A question carries no assertion. Neither reveals to the
                // sender whether the reader actually understands the words.
                var testimony = current.Intent is null or "information" && current.Commitment == null &&
                    current.Acknowledgement is null or "clarify" && current.Confidence is not ("accept" or "decline");
                var perceived = current.MisunderstoodAs ?? current.Text;
                var source = Source(state,current);
                bool obsolete = current.EvidenceVersion is int version &&
                    CorrectionHistory.Superseded(state,actor,source,version);
                if (!perceived.EndsWith('?') && !(current.ValidUntil <= state.Minute) && testimony && !obsolete)
                {
                    var changes = new List<SocialChange>();
                    EvidenceHistory.RecordClaim(scene, state, changes, current.Sender, actor, current.Topic,
                        perceived, witness: true, cover: false, correction: current.Corrects != null);
                    history.AddRange(changes);
                }
                // Requests and instructions can be recalled, but do not
                // establish the truth of a claim or the completion of a job.
                var memory = new CharacterMemory(actor, current.Sender,
                    current.Corrects != null ? "account-correction" : testimony ? "account-heard" : "heard-from", perceived,
                    scene.Id, state.Revision, speaker) { ReportedBy = current.Sender, Topic = current.Topic,
                        Confidential=Confidential(current),
                        EvidenceSource = source, EvidenceVersion=current.EvidenceVersion, ObservedAt = current.SentAt, ReceivedAt = state.Minute,
                        ValidUntil = current.ValidUntil,
                        Language = current.Language, PaidDaysPerWeek = scene.World?.Social?.PayPeriod?.PaidDaysPerWeek };
                state = state with { CharacterMemories = [..state.CharacterMemories, memory] };
                break;
        }
        state = state with { SocialHistory = history };
        if (promised != null) state = Negotiations.MessagePromise(state,scene,promised,learned);
        return Deliver(book,state);
    }

    internal static Reading Deliver(BookEdition book, Reading state)
    {
        if (!book.HasMessages) return state;
        List<SocialChange>? history = null;
        foreach (var pending in Mailbox(state).Where(m => m.DeliveryMinute <= state.Minute)
            .OrderBy(m => m.DeliveryMinute).ThenBy(m => m.Id, StringComparer.Ordinal))
        {
            int due = pending.DeliveryMinute!.Value;
            var missed = pending.Channel == "phone" && !CharacterSchedules.CanRespond(book, state, pending.Recipient, due);
            var status = missed ? "missed" : "delivered";
            var arrival = pending with { SenderStatus = status,
                RecipientStatus = pending.CarrierId == null ? status : null, DeliveryMinute = null };
            history ??= [..state.SocialHistory];
            history.Add(Receipt(state, arrival, pending.Recipient, due));
        }
        return history == null ? state : state with { SocialHistory = history };
    }

    public static IEnumerable<string> Discoveries(Scene scene, Reading state)
    {
        foreach (var change in state.SocialHistory.AsEnumerable().Reverse().TakeWhile(c => c.Revision == state.Revision))
            if (change.Minute <= state.Minute && change.Message is { RecipientStatus: "understood" } message && change.ActorId == scene.ViewpointId &&
                message.Recipient == scene.ViewpointId && change.SceneId == scene.Id)
                yield return message.EvidenceVersion is int version && CorrectionHistory.Superseded(state,
                    scene.ViewpointId,Source(state,message),version)
                        ? "Earlier message, since corrected. " + (message.MisunderstoodAs ?? message.Text) :
                            message.MisunderstoodAs ?? message.Text;
    }
}
