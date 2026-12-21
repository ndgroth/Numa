using Numa.Web.Services;

namespace Numa.Checks;

internal static class ExperienceFeedbackChecks
{
    internal static void Run()
    {
        var id = Guid.NewGuid().ToString("N");
        Check.That(ExperienceFeedback.Parse(id, "feedback", "5", "", "") is { Rating: 5, RequiresEmail: false } &&
            ExperienceFeedback.Parse(id, "feedback", "", "Helpful reader controls", "") is { RequiresEmail: false },
            "a rating or general comment is saved without an email delivery");
        Check.That(ExperienceFeedback.Parse(id, "question", "", "Can I continue on another browser?", "reader@example.com") is
            { Category: FeedbackCategory.Question, RequiresEmail: true, ReplyEmail: "reader@example.com" } &&
            ExperienceFeedback.Parse(id, "complaint", "2", "The reader stopped making progress", "") is
            { Category: FeedbackCategory.Complaint, RequiresEmail: true, ReplyEmail: null },
            "questions and complaints are forwarded with an optional reply address");
        Check.That(ExperienceFeedback.Parse(id, "complaint", "3", "  ", "") is null &&
            ExperienceFeedback.Parse(id, "feedback", "6", "Message", "") is null &&
            ExperienceFeedback.Parse(id, "question", "", "Question", "<reader@example.com>") is null &&
            ExperienceFeedback.Parse(id, "question", "", "Question", "reader@example.com\r\nBcc: other@example.com") is null,
            "invalid support requests, ratings and mail addresses are rejected before storage");
        Console.WriteLine("Passed Numa experience feedback validation and email routing rules.");
    }
}
