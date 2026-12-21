namespace Numa.Core;

public static partial class Correspondence
{
    internal static bool Gated(StoryAction action) => action.Message != null || action.MessageRequires != null ||
        action.Discretion != null;

    internal static void Validate(BookEdition book)
    {
        if (book.Rules.Any(r => Gated(r.Action)))
            throw new BookValidationException("A message needs a local character scene.");
        var actions = book.Scenes.SelectMany(scene => scene.Actions.Where(Gated)
            .Select(action => (Scene: scene, Action: action))).ToArray();
        book.HasMessages = actions.Length > 0;
        if (!book.HasMessages) return;
        if (book.FormatVersion < 17 || actions.Length > 4096)
            throw new BookValidationException("Use at most 4,096 local message rules in format 17.");
        var cast = book.Scenes.Select(s => s.ViewpointId).Concat(book.Characters.Select(c => c.Id))
            .Where(id => id != "source-narrator").ToHashSet(StringComparer.Ordinal);
        var owners = new Dictionary<string, (string Sender, MessageOperation Origin)>(StringComparer.Ordinal);
        static bool Short(string? text, int limit) => !string.IsNullOrWhiteSpace(text) && text.Length <= limit &&
            text.Trim() == text && !text.Any(char.IsControl);
        foreach (var (scene, action) in actions)
        {
            if (scene.Id == "choose-viewpoint" || scene.Interventions.Count != 0 || scene.ViewpointId == "source-narrator")
                throw new BookValidationException($"'{action.Id}' needs a character viewpoint.");
            if (action.Message is not { } op) continue;
            BookValidator.Identifier(op.Id, "message.id");
            bool envelope = op.Kind is "draft" or "answer" or "forward" || op.Kind == "send" && op.Text != null;
            bool outgoing = op.Kind is "send" or "answer" or "forward";
            bool related = op.Kind is "answer" or "forward";
            if (op.Confidence is { } policy && (book.FormatVersion<23 || op.Commitment!=null ||
                op.Acknowledgement!=null || op.Replies!=null || op.MisunderstoodAs!=null || op.Corrects!=null ||
                op.AttachmentId!=null || (op.Kind switch
                {
                    "send" => policy is not ("private" or "anonymous") || op.Text==null ||
                        (op.Intent ?? IntentOf(op.Text))!="information" || op.Text.EndsWith('?'),
                    "answer" => policy is not ("accept" or "decline"),
                    "forward" => policy is not ("anonymous" or "betray"),
                    _ => true
                })))
                throw new BookValidationException($"'{action.Id}' needs a format 23 confidence request, response or disclosure.");
            if (op.UsesFormat22 && (book.FormatVersion<22 || op.Commitment!=null || op.Replies!=null ||
                op.Text==null || (op.Intent ?? IntentOf(op.Text))!="information" || op.Text.EndsWith('?') ||
                op.MisunderstoodAs is { } alternate && (op.Kind!="send" || !Short(alternate,600) ||
                    alternate.EndsWith('?') || !CommunicationProfile.ValidSignal(alternate) ||
                    StatementMeaning.Equivalent(op.Text,alternate)) ||
                op.Acknowledgement is { } response && (op.Kind!="answer" ||
                    response is not ("repeat" or "clarify" or "accept" or "dispute" or "acted") ||
                    response is "repeat" or "clarify" && (op.Text!="{statement}" || action.Speech.Count!=0 ||
                        action.Passage.Split("{statement}",StringSplitOptions.None).Length!=2 ||
                        op.ValidForMinutes!=null))))
                throw new BookValidationException($"'{action.Id}' needs a format 22 statement, interpretation or acknowledgement.");
            if (op.FindingKey!=null && (book.FormatVersion<21 || op.Kind!="send" ||
                op.Intent!="information" || op.Commitment!=null || op.Replies!=null ||
                !Short(op.Text,560) || op.Text!.Split("{value}",StringSplitOptions.None).Length!=2 ||
                action.Passage.Split("{value}",StringSplitOptions.None).Length!=2 || action.Speech.Count>0 ||
                scene.World?.Reality?.Calculations?.Any(c=>c.ActorId==scene.ViewpointId && c.Key==op.FindingKey)!=true))
                throw new BookValidationException($"'{action.Id}' needs a local format 21 result with one placeholder in a statement.");
            if (op.Corrects != null && (book.FormatVersion < 21 || op.Kind != "send" || op.Text == null ||
                op.Commitment != null || (op.Intent ?? IntentOf(op.Text)) != "information" || op.Text.EndsWith('?')))
                throw new BookValidationException($"'{action.Id}' needs a format 21 correction of an earlier statement.");
            if (op.UsesFormat20 && (book.FormatVersion < 20 || op.Kind != "revise" && (!envelope || op.Kind == "forward") ||
                op.Intent is { } intent && !ValidIntent(intent)))
                throw new BookValidationException($"'{action.Id}' needs an authored transmission or revision in format 20.");
            if (op.Replies is { } replies && (op.Kind != "answer" || replies.Count is < 1 or > 12 ||
                action.Speech.Count != 0 || !Short(op.Text,600) ||
                replies.Any(r => r == null || !ValidIntent(r.Intent) || !Short(r.Text,600) ||
                    !CommunicationProfile.ValidSignal(r.Text)) ||
                replies.DistinctBy(r => r.Intent).Count() != replies.Count ||
                action.Passage.IndexOf(op.Text!,StringComparison.Ordinal) != action.Passage.LastIndexOf(op.Text!,StringComparison.Ordinal)))
                throw new BookValidationException($"'{action.Id}' needs distinct, short replies and a single replaceable message.");
            if (op.Commitment is { } duty && (!Short(duty.Terms,200) || duty.WithinMinutes is < 1 or > 525600 ||
                !book.Facts.Any(f => f.Id == duty.ResultFact && f.Kind is "event" or "condition") ||
                op.Text?.Contains(duty.Terms,StringComparison.Ordinal) != true ||
                op.Replies?.Any(r => !r.Text.Contains(duty.Terms,StringComparison.Ordinal)) == true))
                throw new BookValidationException($"'{action.Id}' needs a dated undertaking quoted in each wording and a known outcome.");
            if (op.ValidForMinutes is int validity &&
                (book.FormatVersion < 18 || op.Kind is not ("send" or "answer") || validity is < 1 or > 5256000))
                throw new BookValidationException($"'{action.Id}' needs a dated transmission in format 18.");
            if (op.Id.Length > 100 || !outgoing && op.Kind is not ("draft" or "revise" or "abandon" or "read" or "understand" or "ignore") ||
                envelope != (op.RecipientId != null) || envelope != (op.Channel != null) ||
                envelope && (!cast.Contains(op.RecipientId!) || op.RecipientId == scene.ViewpointId ||
                    op.Channel is not ("letter" or "email" or "text" or "phone")) ||
                (book.FormatVersion < 20 || op.Kind != "revise") && (envelope && op.Kind != "forward") != (op.Topic != null) ||
                op.Topic != null && !Short(op.Topic, 80) ||
                related != (op.SourceId != null) || op.SourceId == op.Id ||
                op.Language != null && (!envelope || op.Kind == "forward" || !Short(op.Language, 60)) ||
                (op.Kind == "revise" || envelope && op.Kind != "forward") != (op.Text != null) ||
                op.Text != null && (!Short(op.Text, 600) || !action.Passage.Contains(op.Text, StringComparison.Ordinal)) ||
                op.Delay is < 0 or > 525600 || op.ReplyWithin is < 1 or > 525600 ||
                !outgoing && (op.Delay != 0 || op.ReadReceipt || op.ReplyWithin != null) ||
                !Short(op.Evidence, 500) || op.Evidence.Length < 3 ||
                !action.Passage.Contains(op.Evidence, StringComparison.Ordinal) &&
                !scene.Passage.Contains(op.Evidence, StringComparison.Ordinal) ||
                op.Kind == "understand" && action.To != null && action.To != scene.Id ||
                envelope && !owners.TryAdd(op.Id, (scene.ViewpointId, op)))
                throw new BookValidationException($"'{action.Id}' needs a unique message origin, legal stage, timing and local evidence.");
        }
        foreach (var (scene, action) in actions)
        {
            if (action.MessageRequires is { } requirement &&
                (string.IsNullOrWhiteSpace(requirement.Id) || !owners.TryGetValue(requirement.Id, out var owner) ||
                 requirement.Confidence is { } outcome && (book.FormatVersion<23 ||
                    owner.Origin.Kind!="send" || owner.Origin.Confidence==null ||
                    outcome is not ("pending" or "accepted" or "declined" or "honoured" or "exploited" or "betrayed") ||
                    owner.Sender==scene.ViewpointId && outcome=="honoured") ||
                 requirement.Acknowledgement is { } receipt && (book.FormatVersion<22 ||
                    owner.Sender!=scene.ViewpointId || receipt is not ("pending" or "accurate" or "misunderstood" or
                        "accepted" or "disputed" or "acted" or "clarified")) ||
                 requirement.Intent is { } intent && (book.FormatVersion < 20 || !ValidIntent(intent) ||
                    requirement.Status is not ("understood" or "answered" or "forwarded") ||
                    owner.Origin.RecipientId != scene.ViewpointId) ||
                 owner.Sender != scene.ViewpointId && owner.Origin.RecipientId != scene.ViewpointId ||
                 requirement.Status is not ("drafted" or "abandoned" or "sent" or "delivered" or "read" or "understood" or
                     "forwarded" or "answered" or "ignored" or "unanswered" or "missed")))
                throw new BookValidationException($"'{action.Id}' needs a message status observable to this actor.");
            if (action.Discretion is { } decision && (book.FormatVersion<23 ||
                string.IsNullOrWhiteSpace(decision.MessageId) || !owners.TryGetValue(decision.MessageId,out var offer) ||
                offer.Origin.Kind!="send" || offer.Origin.Confidence==null || decision.Kind is not ("decide" or "inspect") ||
                (decision.Kind=="decide" ? offer.Origin.RecipientId : offer.Sender)!=scene.ViewpointId ||
                !Short(decision.Honour,600) || !Short(decision.Exploit,600) || !Short(decision.Betray,600) ||
                decision.Honour==decision.Exploit || decision.Honour==decision.Betray || decision.Betray==decision.Exploit ||
                decision.Temptation is <0 or >10 || decision.Kind=="inspect" && decision.Temptation!=0 ||
                action.To!=null && action.To!=scene.Id || action.Message!=null || action.Inspection!=null ||
                action.Account!=null || action.Timing!=null || action.Speech.Count>0 || action.Carrier!=null ||
                action.Document!=null || action.Team!=null || action.WitnessSummary!=null))
                throw new BookValidationException($"'{action.Id}' needs a local decision or observable evidence of how a confidence was handled.");
            if (action.Message is not { } op) continue;
            if (!owners.TryGetValue(op.Id, out var source) ||
                (op.Kind is "ignore" or "read" or "understand" ? source.Origin.RecipientId : source.Sender) != scene.ViewpointId ||
                (op.Kind is "revise" or "abandon" || op.Kind == "send" && op.Text == null) && source.Origin.Kind != "draft" ||
                op.SourceId != null && (!owners.TryGetValue(op.SourceId, out var parent) ||
                    parent.Origin.RecipientId != scene.ViewpointId || op.Kind == "answer" && op.RecipientId != parent.Sender))
                throw new BookValidationException($"'{action.Id}' needs the correct sender, recipient and message in this edition.");
            int depth = 0;
            if (op.SourceId is { } subject && owners.TryGetValue(subject,out var request))
            {
                bool protectedSource=request.Origin.Kind=="send" && request.Origin.Confidence!=null;
                if (protectedSource!=(op.Confidence!=null) || protectedSource && op.Kind=="forward" &&
                    (op.RecipientId==request.Sender || op.Confidence=="anonymous" && request.Origin.Confidence!="anonymous"))
                    throw new BookValidationException($"'{action.Id}' needs a valid confidence agreement with the original correspondent.");
            }
            if (op.Acknowledgement is { } acknowledgement &&
                (!owners.TryGetValue(op.SourceId!,out var sent) || sent.Origin.Topic!=op.Topic ||
                 sent.Origin.Commitment!=null || sent.Origin.Text==null ||
                 (sent.Origin.Intent ?? IntentOf(sent.Origin.Text))!="information" ||
                 (acknowledgement=="clarify")!=(sent.Origin.Acknowledgement=="repeat") ||
                 sent.Origin.Acknowledgement is "accept" or "dispute" or "acted"))
                throw new BookValidationException($"'{action.Id}' must acknowledge a statement or clarify a read-back on the same topic.");
            if (op.Corrects is { } older && (!owners.TryGetValue(older,out var previous) || previous.Sender != scene.ViewpointId ||
                previous.Origin.Topic != op.Topic || previous.Origin.RecipientId != op.RecipientId ||
                previous.Origin.Commitment != null || previous.Origin.Text == null ||
                (previous.Origin.Intent ?? IntentOf(previous.Origin.Text)) != "information"))
                throw new BookValidationException($"'{action.Id}' must correct a statement to the same recipient on the same topic.");
            while ((source.Origin.Corrects ?? source.Origin.SourceId) is { } ancestor)
            {
                if (++depth > 16 || !owners.TryGetValue(ancestor, out source))
                    throw new BookValidationException("Message replies and forwards need an acyclic chain of up to sixteen links.");
            }
        }
    }
}
