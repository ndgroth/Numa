using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace Numa.BookStudio;

public sealed record StudioRequest(string Title, string Author, string PeriodGuidance, IReadOnlyList<string> Viewpoints, bool KeyScenesOnly = false)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Numa.Core.AuthorPolicy? AuthorPolicy { get; init; }
    public Numa.Core.ManuscriptVoice? Voice { get; init; }
    public List<ManuscriptThread>? Threads { get; init; }
    // The Studio pipeline first reconciles the verified cast and authored roles.
    internal bool DeferParticipation { get; init; }
}
public sealed record StudioProgress(string Stage, int Completed, int Total, string Detail);

internal sealed record SourceSlice(string Id, string Text);
internal sealed record ReadingWindow(int Chapter, string Heading, List<SourceSlice> Paragraphs);
internal sealed record PersonSignal(string Name, List<string> Aliases, string PublicDescription, string Psychology, StudioEvidence Evidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] System.Text.Json.JsonElement? ReadingVoice = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] System.Text.Json.JsonElement? CharacterDetails = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] System.Text.Json.JsonElement? Communication = null);
internal sealed record SettingSignal(string Observation, StudioEvidence Evidence);
internal sealed record BeatSignal(string Title, string Summary, string Location, List<string> Viewpoints, List<StudioEvidence> Evidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<string>? Present = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Significance = null);
internal sealed record WindowNotes(List<PersonSignal> People, List<SettingSignal> Setting, List<BeatSignal> Beats);
internal sealed record TracedBeat(int Order, int WindowIndex, ReadingWindow Window, BeatSignal Beat, List<string> Cast, List<string> Witnesses);
internal sealed record CastHistory(int Order, PersonSignal Signal);

internal static class StudioSource
{
    // Keep references to the original paragraph even when an exceptionally long paragraph spans requests.
    public static IEnumerable<ReadingWindow> Windows(ImportedBook source)
    {
        const int maxChars = 8000;
        foreach (var chapter in source.Chapters)
        {
            var slices = new List<SourceSlice>();
            var length = 0;
            foreach (var paragraph in chapter.Paragraphs)
            {
                var remaining = paragraph.Text.AsMemory();
                while (!remaining.IsEmpty)
                {
                    if (length >= maxChars - 200 || slices.Count == 80)
                    {
                        yield return new(chapter.Number, chapter.Title, slices);
                        slices = [];
                        length = 0;
                    }
                    var take = Math.Min(remaining.Length, maxChars - length);
                    if (take < remaining.Length && remaining.Length <= maxChars && length != 0)
                    {
                        yield return new(chapter.Number, chapter.Title, slices);
                        slices = [];
                        length = 0;
                        continue;
                    }
                    if (take < remaining.Length)
                    {
                        var space = remaining.Span[..take].LastIndexOf(' ');
                        if (space > take / 2) take = space + 1;
                        if (char.IsHighSurrogate(remaining.Span[take - 1])) take--;
                    }
                    var part = remaining[..take].ToString();
                    slices.Add(new(paragraph.Id, part));
                    length += take;
                    remaining = remaining[take..];
                }
            }
            if (slices.Count > 0) yield return new(chapter.Number, chapter.Title, slices);
        }
    }

    public static string Key(string value)
    {
        var plain = string.Concat(value.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
        return Regex.Replace(plain.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", " ").Trim();
    }

    public static bool Short(string? value, int max = 500) => !string.IsNullOrWhiteSpace(value) && value.Length <= max;

    // Escaped control characters can survive JSON parsing in place of punctuation.
    public static bool Prose(string? value, int max) => Short(value, max) &&
        !value!.Any(c => c == '\uFFFD' || char.IsControl(c) && c is not ('\r' or '\n' or '\t'));

    public static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    public static T[] Sample<T>(IReadOnlyList<T> items, int max)
    {
        if (items.Count <= max) return items.ToArray();
        return Enumerable.Range(0, max).Select(i => items[(int)((long)i * (items.Count - 1) / (max - 1))]).ToArray();
    }
}

internal sealed class StudioPerson(string name, int? localIdentity = null)
{
    public string Id { get; } = MakeId(localIdentity.HasValue ? $"{name} {localIdentity}" : name);
    public string Name { get; private set; } = name;
    public HashSet<string> Aliases { get; } = new(StringComparer.OrdinalIgnoreCase) { name };
    public List<CastHistory> History { get; } = [];
    public CitedReadingVoice? ReadingVoice { get; private set; }
    public CastEvidence Evidence { get; } = new();
    public int Appearances { get; set; }

    // Ranks and forms of address occur repeatedly with unrelated people. A shared surname alone
    // cannot identify two explicitly named people from the same family.
    private static readonly HashSet<string> Titles = new("a an the de of mr mrs ms miss sir madam lady lord doctor dr professor prince princess count countess duke duchess king queen emperor empress earl baron baroness knight saint general major captain colonel lieutenant sergeant officer father mother brother sister monsieur madame mademoiselle monsieur le la comte comtesse docteur grand".Split(' '), StringComparer.Ordinal);
    private static string PersonalName(string value) => string.Join(' ', StudioSource.Key(value).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => !Titles.Contains(word)));

    public static StudioPerson Resolve(PersonSignal incoming, List<StudioPerson> people, ICollection<StudioPerson> alreadyAssigned, int windowIndex)
    {
        var known = people.Where(p => !alreadyAssigned.Contains(p)).ToArray();
        var incomingKey = PersonalName(incoming.Name);
        var exact = known.Where(p => incomingKey.Length > 0 && StudioSource.Key(p.Name) == StudioSource.Key(incoming.Name)).ToArray();
        if (exact.Length == 1) return exact[0];
        var aliases = incoming.Aliases.Append(incoming.Name).Select(PersonalName).Where(key => key.Length > 0).ToHashSet(StringComparer.Ordinal);
        var matches = known.Where(p =>
        {
            var shared = p.Aliases.Select(PersonalName).Where(aliases.Contains);
            if (PersonalName(p.Name).Contains(' ') && incomingKey.Contains(' '))
                return shared.Any(s => s.Contains(' '));
            return shared.Any();
        }).ToArray();
        if (matches.Length == 1) return matches[0];
        // A broad honorific used as a person's only label is local to this source window.
        var person = new StudioPerson(incoming.Name, incomingKey.Length == 0 ? windowIndex : null);
        if (people.Any(p => p.Id == person.Id)) person = new StudioPerson(incoming.Name, windowIndex);
        people.Add(person);
        return person;
    }

    public void Observe(PersonSignal signal, int order)
    {
        // A later revelation must not change how a person sounds on first introduction.
        // Keep optional casting directions out of subsequent writing prompts and cache keys.
        if (History.Count == 0) ReadingVoice = StudioCasting.FromProposal(signal.ReadingVoice, signal.Evidence);
        Evidence.Add(signal.CharacterDetails, signal.Communication, [signal.Evidence], signal.Aliases.Append(signal.Name));
        History.Add(new(order, signal with { ReadingVoice = null, CharacterDetails = null, Communication = null }));
        Aliases.UnionWith(signal.Aliases.Append(signal.Name));
        if (signal.Name.Split(' ').Length > Name.Split(' ').Length) Name = signal.Name;
    }

    private static string MakeId(string name)
    {
        var key = StudioSource.Key(name);
        var slug = Regex.Replace(key, "[^a-z0-9]+", "-").Trim('-');
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..12].ToLowerInvariant();
        return (slug.Length > 0 ? slug[..Math.Min(40, slug.Length)] : "character") + "-" + hash;
    }
}
