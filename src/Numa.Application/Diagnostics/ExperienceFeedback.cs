using System.Globalization;
using System.Net.Mail;

namespace Numa.Web.Services;

public enum FeedbackCategory { Feedback, Complaint, Question }

// Only an explicitly chosen category contributes to import priorities.
// No free text, account, book, edition or reading identifier is an analysis input.
public static class ImportFeedback
{
    public static bool Valid(string? topic) => topic is "choices" or "continuity" or "characters" or "world" or "voice";
}

public sealed record ExperienceFeedback(Guid Id, FeedbackCategory Category, int? Rating, string Message, string? ReplyEmail)
{
    public string? ImportTopic { get; init; }
    public bool RequiresEmail => Category is FeedbackCategory.Complaint or FeedbackCategory.Question;

    public static ExperienceFeedback? Parse(string id, string category, string rating, string message, string replyEmail,
        string? importTopic = null)
    {
        FeedbackCategory? kind = category switch
        {
            "feedback" => FeedbackCategory.Feedback,
            "complaint" => FeedbackCategory.Complaint,
            "question" => FeedbackCategory.Question,
            _ => null
        };
        if (kind is null || !Guid.TryParseExact(id, "N", out var key) || key == Guid.Empty) return null;

        int? stars = null;
        if (rating.Length != 0)
        {
            if (!int.TryParse(rating, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value is < 1 or > 5)
                return null;
            stars = value;
        }

        message = message.Trim();
        replyEmail = replyEmail.Trim();
        if (message.Length > 4000 || message.Contains('\0') || (message.Length == 0 && (kind != FeedbackCategory.Feedback || stars is null))) return null;
        if (replyEmail.Length != 0 && (kind == FeedbackCategory.Feedback || replyEmail.Length > 254 ||
            !MailAddress.TryCreate(replyEmail, out var address) || !string.Equals(address.Address, replyEmail, StringComparison.OrdinalIgnoreCase)))
            return null;

        if (!string.IsNullOrEmpty(importTopic) && !ImportFeedback.Valid(importTopic)) return null;
        return new(key, kind.Value, stars, message, replyEmail.Length == 0 ? null : replyEmail)
        {
            ImportTopic = string.IsNullOrEmpty(importTopic) ? null : importTopic
        };
    }
}

public sealed record FeedbackDelivery(ExperienceFeedback Feedback, int Attempt);
