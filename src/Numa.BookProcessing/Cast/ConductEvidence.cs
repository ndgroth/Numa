using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Only source coordinates travel in the register. Core binds the reviewed
// excerpt to the action and checks each observer when the decision is taken.
public static class ConductEvidence
{
    public const string FileName = "numa-visible-actions.json";
    public const int MaximumBytes = 1024 * 1024;
    private sealed record Register(int Version, string BookId, string Edition, string Digest, Entry[] Actions);
    private sealed record Entry(string SceneId, string ActionId, Citation Evidence, string? TargetId = null);
    private sealed record Citation(int Start, int Length, string Sha256);

    public static IReadOnlyList<VisibleAction> Read(PublishedBook edition, ReadOnlyMemory<byte> data,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var source = EncounterCoverage.Parse<Register>(data, MaximumBytes);
        var book = edition.Book;
        if (source is not { Version: 1, Actions.Length: >= 1 and <= 2048 } ||
            source.BookId != book.Id || source.Edition != book.Edition ||
            string.IsNullOrWhiteSpace(source.Digest) || source.Digest != edition.Digest)
            throw new InvalidDataException("Visible actions must match the current publication.");

        var actions = new List<VisibleAction>(source.Actions.Length);
        var keys = new HashSet<(string, string)>();
        foreach (var entry in source.Actions)
        {
            token.ThrowIfCancellationRequested();
            if (entry is not { SceneId.Length: > 0, ActionId.Length: > 0,
                    Evidence: { Start: >= 0, Length: >= 8 and <= 240, Sha256.Length: 64 } cite } ||
                !keys.Add((entry.SceneId, entry.ActionId)) ||
                book.FindScene(entry.SceneId)?.Actions.Find(a => a.Id == entry.ActionId) is not { } action ||
                cite.Start > action.Passage.Length - cite.Length)
                throw new InvalidDataException("Each visible action needs one citation in an authored outcome.");

            var text = action.Passage;
            int end = cite.Start + cite.Length;
            if (char.IsLowSurrogate(text[cite.Start]) || char.IsHighSurrogate(text[end - 1]) ||
                action.Speech.Any(s => s.Start < end && s.Start + s.Length > cite.Start) ||
                SpeechAttribution.QuotationRanges(text).Any(q => q.Start.Value < end && q.End.Value > cite.Start))
                throw new InvalidDataException("A visible gesture must be outside any dialogue.");
            var excerpt = text[cite.Start..end];
            if (excerpt.Trim() != excerpt || excerpt.Any(char.IsControl) || !excerpt.Any(char.IsLetterOrDigit) ||
                !EncounterCoverage.MatchesHash(excerpt, cite.Sha256))
                throw new InvalidDataException("The visible action must cite a single intact line of the outcome.");
            actions.Add(new(entry.SceneId, entry.ActionId, excerpt, entry.TargetId));
        }
        return actions.AsReadOnly();
    }
}
