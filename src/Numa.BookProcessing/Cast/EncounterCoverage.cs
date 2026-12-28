using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record EncounterSite(string SceneId, int Chapter, string ViewpointId, bool ScriptedSpeech,
    bool PreparedContact, bool LinkedOpening);

// Scripted lines identify places for an editor to inspect. The fact that
// someone speaks in a possible outcome never makes them present beforehand.
public static class EncounterCoverage
{
    public const string FileName = "numa-encounters.json";
    public const int MaximumBytes = 2 * 1024 * 1024;
    private sealed record Register(int Version, string BookId, string Edition, string Digest, Entry[] Scenes);
    private sealed record Entry(string SceneId, int Chapter, string ViewpointId, Citation Evidence, Contact[] Contacts,
        Citation? LinkedEnd = null, Citation? SourceContext = null);
    private sealed record Citation(int Start, int Length, string Sha256);
    private sealed record Contact(string PersonId, string Name, string SubjectName, string Mode, bool ObservesActions);
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 8
    };

    public static IReadOnlyList<EncounterSite> Audit(BookEdition book, CancellationToken token = default)
    {
        var sites = new List<EncounterSite>();
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (!Role(book, scene)) continue;
            sites.Add(new(scene.Id, scene.Chapter, scene.ViewpointId, scene.Actions.Any(a => a.Speech.Count > 0),
                scene.People.Any(p => p.CanConverse), PovChoices.ChapterOpening(book, scene) != null));
        }
        return sites;
    }

    internal static bool Role(BookEdition book, Scene scene) => !scene.Ending && scene.Actions.Count != 0 &&
        scene.ViewpointId != FullBookCompiler.BaselineId && !PovChoices.IsPicker(book, scene);

    internal static T? Parse<T>(ReadOnlyMemory<byte> utf8, int maximumBytes) where T : class
    {
        if (utf8.Length < 2 || utf8.Length > maximumBytes)
            throw new InvalidDataException("Invalid encounter register size.");
        try { return JsonSerializer.Deserialize<T>(utf8.Span, Format); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid encounter register.", ex); }
    }

    public static IReadOnlyDictionary<string, IReadOnlyList<ScenePerson>> Read(PublishedBook edition,
        ReadOnlyMemory<byte> utf8, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var register = Parse<Register>(utf8, MaximumBytes);
        var book = edition.Book;
        if (register is not { Version: 1, Scenes.Length: <= 4096 } || register.BookId != book.Id ||
            register.Edition != book.Edition || register.Digest != edition.Digest || string.IsNullOrWhiteSpace(register.Digest))
            throw new InvalidDataException("The encounter register must match this publication.");

        var roles = book.Characters.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var names = roles.Values.SelectMany(p => p.Aliases.Prepend(p.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var originals = book.Scenes.Where(s => !s.Ending && s.ViewpointId == FullBookCompiler.BaselineId)
            .ToLookup(s => s.Chapter);
        var result = new Dictionary<string, IReadOnlyList<ScenePerson>>(StringComparer.Ordinal);
        foreach (var entry in register.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (entry is not { SceneId.Length: > 0, Contacts.Length: >= 1 and <= 20 } ||
                book.FindScene(entry.SceneId) is not { } scene || result.ContainsKey(scene.Id) ||
                !Role(book, scene) || scene.Interventions.Count != 0 || scene.HistoryScope != null || scene.ReplyReturn != null ||
                scene.Chapter != entry.Chapter || scene.ViewpointId != entry.ViewpointId ||
                !roles.ContainsKey(scene.ViewpointId) || !Cites(entry.Evidence, scene.Passage, scene.Passage.Length))
                throw new InvalidDataException($"Each reviewed encounter must cite a distinct current decision. Check chapter {entry?.Chapter}.");

            // A linked reader opening can continue past a short role passage.
            // Only approve the last shared moment, with a second citation for
            // any short continuation. A later scene requires its own review.
            var linked = PovChoices.ChapterOpening(book, scene);
            if (linked is { } source)
            {
                var anchor = scene.SourceEntryOffset ?? source.Chapter.Passage.IndexOf(scene.Passage, StringComparison.Ordinal);
                var end = anchor + scene.Passage.Length;
                if (end < source.End && (entry.LinkedEnd == null || entry.LinkedEnd.Start >= end ||
                    !Cites(entry.LinkedEnd, source.Chapter.Passage, source.End)) ||
                    end == source.End && entry.LinkedEnd != null)
                    throw new InvalidDataException($"Verify who remains at the end of the linked opening in chapter {scene.Chapter}.");
            }
            else if (entry.LinkedEnd != null) throw new InvalidDataException($"Unexpected linked encounter citation in chapter {scene.Chapter}.");
            // A short adaptation may say only "she" or "him". The preceding
            // chapter context is an editor's identity check, never text or
            // additional knowledge for the player.
            if (entry.SourceContext is { } context &&
                (scene.SourceEntryOffset is not int at || originals[scene.Chapter].Take(2).ToArray() is not [var original] ||
                 !Cites(context, original.Passage, at)))
                throw new InvalidDataException($"The preceding encounter context has changed in chapter {scene.Chapter}.");

            var roster = new List<ScenePerson>(entry.Contacts.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var person in entry.Contacts)
            {
                if (person is not { PersonId.Length: > 0, Mode: "conversation" or "audience" } ||
                    !roles.ContainsKey(person.PersonId) || person.PersonId == scene.ViewpointId ||
                    person.PersonId == FullBookCompiler.BaselineId || !seen.Add(person.PersonId) ||
                    !Address(person.Name) || !Address(person.SubjectName) || !labels.Add(person.Name) ||
                    scene.People.Any(p => p.Id != person.PersonId && (p.Name.Equals(person.Name, StringComparison.OrdinalIgnoreCase) ||
                        p.Aliases.Contains(person.Name, StringComparer.OrdinalIgnoreCase))) ||
                    !Supports(scene, person))
                    throw new InvalidDataException($"A reviewed contact in chapter {scene.Chapter} conflicts with the scene, identity or communication channel.");
                roster.Add(new()
                {
                    Id = person.PersonId, Name = person.Name, SubjectName = person.SubjectName,
                    CanConverse = person.Mode == "conversation", HearsSpeech = true, ObservesActions = person.ObservesActions
                });
            }
            if (scene.People.Select(p => p.Id).Union(seen).Count() > 20 || roster.All(p => !p.CanConverse))
                throw new InvalidDataException("An encounter needs at least one conversation partner and at most twenty people.");
            result.Add(scene.Id, roster.ToArray());

            bool Address(string value) => value is { Length: > 0 and <= 120 } && !value.Any(char.IsControl) &&
                value.Trim() == value && (names.Contains(value) || scene.Passage.AsSpan(entry.Evidence.Start,
                    entry.Evidence.Length).Contains(value, StringComparison.OrdinalIgnoreCase));
        }
        return result;
    }

    private static bool Cites(Citation citation, string text, int end) =>
        citation is { Start: >= 0, Length: >= 8 and <= 600, Sha256.Length: 64 } &&
        citation.Start == end - citation.Length && end <= text.Length &&
        !char.IsLowSurrogate(text[citation.Start]) &&
        MatchesHash(text[citation.Start..end], citation.Sha256);

    internal static bool MatchesHash(string text, string digest) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).Equals(digest, StringComparison.OrdinalIgnoreCase);

    private static bool Supports(Scene scene, Contact person)
    {
        var id = person.PersonId;
        var actor = scene.ViewpointId;
        var local = scene.People.Find(p => p.Id == id);
        if (local?.CanConverse == true || local?.HearsSpeech == true && person.Mode == "audience" ||
            scene.Speakers.Any(s => (s.Id == id) != s.Name.Equals(person.Name, StringComparison.OrdinalIgnoreCase)) ||
            scene.World?.Reality?.Identities.Any(r => r.SubjectId == id || r.ObserverId == id) == true ||
            scene.World?.Reality?.Encounters.Any(r => r.ActorId == id || r.ActorId == actor) == true ||
            scene.World?.Social?.Attention?.Any(r => (r.ObserverId == actor || r.ObserverId == id) &&
                (r.Barrier != null || r.Distracted || r.Distance == "far" || r.Noise.Count > 0)) == true ||
            !CharacterDialogue.CanConvey(scene, actor, id) ||
            person.Mode == "conversation" && !CharacterDialogue.CanConvey(scene, id, actor)) return false;
        return !person.ObservesActions || WorldRules.Watches(scene, new() { Id = id, ObservesActions = true });
    }
}
