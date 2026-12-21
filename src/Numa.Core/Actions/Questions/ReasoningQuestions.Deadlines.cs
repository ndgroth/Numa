using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class ReasoningQuestions
{
    private enum DeadlineFilter { Now, Upcoming, Next, Undated, Unconfirmed }

    // Keep the original punctuation for intervals. Normalising a signed
    // quantity or a fraction into separate words could change its meaning.
    [GeneratedRegex(@"^(?:(?:what(?: is|['’]s)|which commitments are) due in the next (?<amount>[0-9]{1,6}) minutes?|" +
        @"(?<fr>quels engagements (?:arrivent|viennent) à échéance|quelles sont les échéances) dans les " +
        @"(?<amount>[0-9]{1,6}) prochaines minutes) *[?.]?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex DeadlineWindow();

    private readonly record struct DeadlineQuestion(DeadlineFilter Filter, bool French, int Minutes = 0)
    {
        internal static DeadlineQuestion? Parse(string text, string request)
        {
            switch (text)
            {
                case "what is due now" or "what s due now" or "which commitments are due now":
                    return new(DeadlineFilter.Now, false);
                case "qu est ce qui est dû maintenant" or "qu est ce qui arrive à échéance maintenant" or
                    "quels engagements arrivent à échéance maintenant":
                    return new(DeadlineFilter.Now, true);
                case "which commitments are due next" or "which deadlines come next":
                    return new(DeadlineFilter.Next, false);
                case "quels engagements arrivent à échéance en premier" or "quelles sont les prochaines échéances":
                    return new(DeadlineFilter.Next, true);
                case "which promises have no deadline" or "what promises have no deadline":
                    return new(DeadlineFilter.Undated, false);
                case "quelles promesses n ont pas d échéance" or "quelles promesses sont sans échéance":
                    return new(DeadlineFilter.Undated, true);
                case "which outcomes are still unconfirmed after the deadline" or "which overdue promises need confirmation":
                    return new(DeadlineFilter.Unconfirmed, false);
                case "quels résultats restent à confirmer après l échéance" or "quels engagements en retard restent à confirmer":
                    return new(DeadlineFilter.Unconfirmed, true);
            }
            if (!text.Contains("minute", StringComparison.Ordinal)) return null;
            var window = DeadlineWindow().Match(request.Trim().Replace('\u00a0', ' ').Replace('\u202f', ' '));
            return window.Success
                ? new(DeadlineFilter.Upcoming, window.Groups["fr"].Success, int.Parse(window.Groups["amount"].Value))
                : null;
        }
    }

    private sealed partial class Review
    {
        public Answer DeadlineAnswer(DeadlineQuestion question)
        {
            if (question.Filter == DeadlineFilter.Upcoming && question.Minutes is < 1 or > 1440)
                return new(question.French ? "Choisissez une durée de 1 à 1 440 minutes." :
                    "Choose an interval of 1 to 1,440 minutes.");

            var visible = ReadingReview.Commitments(book, scene, state, question.French);
            // The review already orders these by story minute. Include all
            // ties at the next deadline, even when it is this very minute.
            int? next = null;
            var matching = question.Filter switch
            {
                DeadlineFilter.Now => visible.Where(c => c.Deadline == state.Minute),
                DeadlineFilter.Upcoming => visible.Where(c => c.Deadline > state.Minute &&
                    c.Deadline <= (long)state.Minute + question.Minutes),
                DeadlineFilter.Next => visible.Where(c => c.Deadline >= state.Minute)
                    .TakeWhile(c => c.Deadline == (next ??= c.Deadline)),
                DeadlineFilter.Undated => visible.Where(c => c.Deadline == null && c.Kind != CommitmentKind.Offer),
                DeadlineFilter.Unconfirmed => visible.Where(c => c.PastDue && c.Kind == CommitmentKind.Unconfirmed),
                _ => throw new ArgumentOutOfRangeException(nameof(question))
            };
            return new(Join(matching.Select(c => c.Text), question.French ?
                "Je ne connais aucun engagement correspondant." : "I know of no matching commitment."));
        }
    }
}
