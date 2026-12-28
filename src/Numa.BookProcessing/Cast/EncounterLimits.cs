using Numa.Web.Services;

namespace Numa.BookStudio;

// A local outcome can end an encounter without leaving the scene. The
// register describes that outcome only, never a permanent change of cast.
public static class EncounterLimits
{
    public const string FileName = "numa-contact-limits.json";
    public const int MaximumBytes = 1024 * 1024;
    private sealed record Register(int Version, string BookId, string Edition, string Digest, Stop[] Stops);
    private sealed record Stop(string SceneId, string ActionId, string Sha256, string[] Departures);

    // Load after reviewed contacts so that each named departure corresponds
    // to an actual participant, including anyone present only as a listener.
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> Read(
        PublishedBook edition, ReadOnlyMemory<byte> utf8, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var register = EncounterCoverage.Parse<Register>(utf8, MaximumBytes);
        var book = edition.Book;
        if (register is not { Version: 1, Stops.Length: <= 4096 } || register.BookId != book.Id ||
            register.Edition != book.Edition || register.Digest != edition.Digest || string.IsNullOrWhiteSpace(register.Digest))
            throw new InvalidDataException("The contact limits must match this publication.");

        var result = new Dictionary<string, Dictionary<string, IReadOnlyList<string>>>(StringComparer.Ordinal);
        foreach (var stop in register.Stops)
        {
            token.ThrowIfCancellationRequested();
            if (stop is not { SceneId.Length: > 0, ActionId.Length: > 0, Sha256.Length: 64, Departures.Length: >= 1 and <= 20 } ||
                book.FindScene(stop.SceneId) is not { } scene || !EncounterCoverage.Role(book, scene) ||
                scene.Actions.Find(a => a.Id == stop.ActionId) is not { To: null, Inspection: null, Discretion: null } action ||
                string.IsNullOrWhiteSpace(action.Passage) || !EncounterCoverage.MatchesHash(action.Passage, stop.Sha256))
                throw new InvalidDataException("A contact limit must cite the exact outcome of a local action.");
            if (!result.TryGetValue(scene.Id, out var actions)) result[scene.Id] = actions = new(StringComparer.Ordinal);
            if (stop.Departures.Any(id => string.IsNullOrWhiteSpace(id) || id == scene.ViewpointId ||
                    !scene.People.Any(p => p.Id == id && (p.CanConverse || p.HearsSpeech))) ||
                stop.Departures.Distinct(StringComparer.Ordinal).Count() != stop.Departures.Length ||
                !actions.TryAdd(action.Id, stop.Departures))
                throw new InvalidDataException("Each departure must identify a distinct current contact and outcome.");
        }
        return result.ToDictionary(p => p.Key, p => (IReadOnlyDictionary<string, IReadOnlyList<string>>)p.Value,
            StringComparer.Ordinal);
    }
}
