using Numa.BookStudio;
using Numa.Core;

namespace Numa.Web.Services;

// Bring analyses made before a title had a linked author file into that
// project. The import reads only validated edition evidence, never readings.
internal static class ProfileEstimateImport
{
    internal static async Task SaveAsync(PublishedBook edition, IProfileEstimateStore database,
        IProfileEstimateStore source, OllamaProfileReader local, CancellationToken token)
    {
        var current = await database.LoadEstimatesAsync(edition, local.Version, token);
        var prior = await database.LoadEstimatesAsync(edition, local.Version.Replace("profile-v2-", "profile-v1-"), token);
        var scopes = current.Concat(prior).GroupBy(b => (b.ActorId, b.TargetId, b.Chapter));
        var existing = (await source.LoadEstimatesAsync(edition, local.Version, token))
            .Select(b => (b.ActorId, b.TargetId, b.Chapter)).ToHashSet();
        foreach (var group in scopes)
        {
            token.ThrowIfCancellationRequested();
            if (existing.Contains(group.Key)) continue;
            var (actor, target, chapter) = group.Key;
            // Existing numeric points keep their original interpretation,
            // citation and minute. Only missing traits may be supplemented.
            var retained = group.SelectMany(b => b.Points)
                .Where(p => ProfileCharacteristic.Find(p.Trait)?.Directed == (target != null))
                .DistinctBy(p => (p.Trait, p.Minute)).ToArray();
            var missing = OllamaProfileReader.Candidates(target).Except(retained.Select(p => p.Trait))
                .Take(Math.Max(0, ProfilePointValidator.EstimateLimit - retained.Length)).ToArray();
            var recent = current.Contains(group.First()) || missing.Length == 0 ? null :
                await local.EstimateAsync(edition.Book, actor, target, chapter, missing, token);
            var points = retained.Concat(recent?.Points ?? []).ToArray();
            if (points.Length == 0) continue;
            var approved = await source.StoreEstimatesAsync(edition, local.Version,
                new(actor, target, chapter, points), token);
            if (!points.SequenceEqual(approved.Points))
                throw new InvalidOperationException("Profile settings changed during import. Existing author decisions were kept.");
        }
        var saved = await source.LoadEstimatesAsync(edition, local.Version, token);
        if (scopes.Any(g => g.Any(b => b.Points.Count != 0) &&
            !saved.Any(s => (s.ActorId, s.TargetId, s.Chapter) == g.Key)))
            throw new InvalidDataException("A linked profile assessment could not be verified.");
        Console.WriteLine($"{edition.Book.Title} {edition.Book.Edition} · {saved.Sum(b => b.Points.Count)} approved estimates across {saved.Count} profiles.");
    }
}
