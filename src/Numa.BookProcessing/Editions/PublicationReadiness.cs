using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record BuildReview(string Build, string Fingerprint, string ReportHash);

// A read-only check on one compiled folder. No database or publication privileges.
public static class PublicationReadiness
{
    internal sealed record Summary(int Priority, int UnresolvedArtwork)
    {
        public bool HasFindings => Priority > 0 || UnresolvedArtwork > 0;
    }

    // Project pages read the saved report. The action rechecks all
    // package bytes, catalogue metadata and openings under the project gate.
    internal static Summary? Summarize(StudioProject project, EditionPlaytestReport? report)
    {
        if (project.Build == null || project.Review?.Build != project.Build ||
            report is not { Quality.PriorityCount: >= 0, CheckedBookDigest: not null, CheckedWorldDigest: not null } ||
            report.BookId != project.BookId || report.Edition != project.Edition ||
            project.HasApprovedArtwork && report.Artwork is not { Count: > 0 })
            return null;
        return new(report.Quality.PriorityCount, Unresolved(report.Artwork));
    }

    private static int Unresolved(IReadOnlyList<ArtworkPlacement>? placements) =>
        placements?.Count(a => a.Scene == null || a.Reason != null) ?? 0;

    public sealed record Result(int Version, string BookId, string Edition, string ReadingDigest,
        string Fingerprint, int OpeningsChecked, int SharedStories, int Images, int Sounds,
        string ReviewEvidence, int? PriorityFindings, int? UnresolvedArtwork)
    {
        public EditionBehavior? Behavior { get; init; }
        public GeographyCoverage? Geography { get; init; }
        public bool ReviewClear => ReviewEvidence == "current" && PriorityFindings == 0 && UnresolvedArtwork == 0;
    }

    private sealed record Quality(int? PriorityCount);
    private sealed record Evidence(string BookId, string Edition, string? CheckedBookDigest, string? CheckedWorldDigest,
        int RoutesCompleted, Quality? Quality, IReadOnlyList<ArtworkPlacement>? Artwork);

    internal static string HashReport(Stream stream)
    {
        if (stream.Length > 32 * 1024 * 1024) throw new InvalidDataException("Playtest report exceeds 32 MiB.");
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        return hash;
    }

    internal static BuildReview VerifyReviewedBuild(string directory, StudioProject project)
    {
        if (project.Review is not { } review || review.Build != project.Build)
            throw new InvalidDataException("Rebuild the saved draft to review this edition before publishing.");
        var result = Inspect(directory, review.Fingerprint, review.ReportHash, project.HasApprovedArtwork);
        if (result.BookId != project.BookId || result.Edition != project.Edition || result.ReviewEvidence != "current")
            throw new InvalidDataException("The saved review does not match this edition. Rebuild the saved draft.");
        return review;
    }

    public static Result Inspect(string directory, string? expectedFingerprint = null) =>
        Inspect(directory, expectedFingerprint, null);

    private static Result Inspect(string directory, string? expectedFingerprint, string? expectedReport, bool requireArtwork = false)
    {
        var (edition, package) = BookCatalog.LoadEditionFolder(directory);
        var book = edition.Book;
        var stamp = edition.PublicationFingerprint();
        if (expectedFingerprint != null && !stamp.Equals(expectedFingerprint, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("This edition, its assets or its catalogue changed since the recorded check.");

        var start = edition.StartReading(null);
        var opening = edition.Scene(start.SceneId);
        var count = 0;
        if (PovChoices.IsPicker(book, opening))
        {
            foreach (var (person, action) in PovChoices.ForOpening(book, opening))
            {
                var reading = StoryEngine.Apply(book, start, action.Id);
                if (edition.Scene(reading.SceneId).ViewpointId != person.Id)
                    throw new InvalidDataException($"The opening for {person.Id} starts another viewpoint.");
                CheckOpening(reading);
            }
            if (count == 0) throw new InvalidDataException("The opening has no playable viewpoints.");
        }
        else CheckOpening(start);

        // Keep private editorial text out of the result. Unbound reports from
        // older builds cannot clear this version's editorial checks.
        var path = Path.Combine(directory, "authoring", EditionPlaytest.FileName);
        var status = "missing";
        int? priority = null, unresolved = null;
        if (File.Exists(path))
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 32 * 1024 * 1024) throw new InvalidDataException("Playtest report exceeds 32 MiB.");
            if (expectedReport != null && HashReport(stream) != expectedReport)
                throw new InvalidDataException("The saved playtest changed. Rebuild the saved draft before publishing.");
            var report = JsonSerializer.Deserialize<Evidence>(stream, JsonSerializerOptions.Web);
            status = "unverified";
            if (report is { Quality.PriorityCount: >= 0 } && (!requireArtwork || report.Artwork is { Count: > 0 }) &&
                report.BookId == book.Id && report.Edition == book.Edition &&
                report.RoutesCompleted >= count && report.CheckedBookDigest == Convert.ToHexString(package.BookDigest.Span) &&
                report.CheckedWorldDigest == Convert.ToHexString(package.WorldDigest.Span))
            {
                status = "current";
                priority = report.Quality.PriorityCount;
                unresolved = Unresolved(report.Artwork);
            }
        }
        var sounds = book.SoundFiles?.Count ?? 0;
        return new(1, book.Id, book.Edition, edition.Digest, stamp, count, edition.SharedStories.Count,
            edition.Assets.Count - sounds, sounds, status, priority, unresolved)
        {
            Behavior=EditionBehavior.Inspect(book),
            Geography=GeographyCoverage.Measure(book,edition.Geography)
        };

        void CheckOpening(Reading reading)
        {
            var available = StoryEngine.Available(book, reading);
            var choices = StoryEngine.Suggest(book, reading);
            if (edition.Scene(reading.SceneId).Ending || available.Count == 0 ||
                choices.Count > StoryEngine.MaximumSuggestions || choices.DistinctBy(a => a.Id).Count() != choices.Count ||
                choices.Any(a => ReadingControls.Utility(a) || !available.Any(b => b.Id == a.Id)))
                throw new InvalidDataException($"Unplayable opening or invalid suggestions at {reading.SceneId}.");
            count++;
        }
    }
}
