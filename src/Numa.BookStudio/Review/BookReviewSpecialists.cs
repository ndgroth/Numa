using System.Globalization;

namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    private static IEnumerable<ReviewEntry> SpecialistEntries(StudioDraft current, EditorialRouting report)
    {
        // A small reservation can be less than a cent. Keep its precision
        // so that a paid request never appears to have been free.
        static string Usd(decimal value) => "USD " + value.ToString("0.00##########################", CultureInfo.InvariantCulture);

        yield return new("Specialist review", "Private manuscript review",
            Summary: report.UsageUnavailable ?
                "The spending record could not be verified. No further specialist requests are allowed until it is available." :
                $"{report.Calls} of {report.CallLimit} requests · {Usd(report.ReservedUsd)} reserved. " +
                "The reservation covers the maximum cost of these extra requests. Actual charges may be lower. Standard import costs are excluded.")
        {
            Fields = [F("Manuscript complexity", report.Complexity),
                F("Specialist spending limit", Usd(report.MaximumUsd)),
                F("Review decisions", report.Interventions.Count.ToString("N0"))]
        };
        foreach (var review in report.Interventions)
        {
            var name = current.Cast.Find(c => c.Id == review.Viewpoint)?.Name ?? "Character";
            yield return new(name, $"Specialist review · {review.Stage}", Summary: review.Outcome)
            {
                Chapters = [review.Chapter],
                Fields = [F("Reason for review", review.Reason),
                    F("Confirmed findings", review.Confirmed > 0 ? review.Confirmed.ToString("N0") : null)]
            };
        }
    }
}
