using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.BookStudio;

internal sealed record ProfileMention(string Text, int[] Chapters);
internal sealed record ProfileDisclosure(string Observer, string? Recipient, int Chapter);

// Linked descriptions can name different people even within one chapter.
// Keep them separate from aliases approved for the full book.
internal sealed record ProfileIdentity(string[] EditorialAliases, ProfileMention[] Mentions,
    ProfileDisclosure[] Disclosures, int? CardChapter)
{
    internal static ProfileIdentity? FromRegister(JsonElement person, IReadOnlyDictionary<int, string> chapters)
    {
        var mentions = new List<ProfileMention>();
        if (person.TryGetProperty("mentions", out var references))
            foreach (var mention in references.EnumerateArray())
                if (mention.TryGetProperty("kind", out var kind) && kind.GetString() == "linked" &&
                    mention.TryGetProperty("text", out var label) && mention.TryGetProperty("chapters", out var dates))
                    mentions.Add(new(label.GetString() ?? "", dates.EnumerateArray().Select(ReadChapter).Distinct().Order().ToArray()));

        string[] aliases = [];
        int? card = null;
        var disclosures = new List<ProfileDisclosure>();
        if (person.TryGetProperty("identityDisclosure", out var disclosure))
        {
            foreach (var field in disclosure.EnumerateObject())
            {
                if (field.Name == "editorialAliases")
                    aliases = field.Value.EnumerateArray().Select(alias => alias.GetString() ?? "").ToArray();
                else if (field.Name == "cardChapter") card = ReadChapter(field.Value);
                else if (field.Name.EndsWith("Chapter", StringComparison.Ordinal))
                {
                    var key = field.Name[..^"Chapter".Length];
                    const string recognition = "RecognizesPrivately", acknowledgement = "AcknowledgesTo";
                    if (key.EndsWith(recognition, StringComparison.Ordinal))
                        disclosures.Add(new(Words(key[..^recognition.Length]), null, ReadChapter(field.Value)));
                    else if (key.IndexOf(acknowledgement, StringComparison.Ordinal) is var split && split > 0)
                        disclosures.Add(new(Words(key[..split]), Words(key[(split + acknowledgement.Length)..]), ReadChapter(field.Value)));
                }
            }
        }
        return aliases.Length == 0 && mentions.Count == 0 && disclosures.Count == 0 && card == null
            ? null : new(aliases, [..mentions], [..disclosures], card);

        int ReadChapter(JsonElement field) => field.TryGetInt32(out var n) && chapters.ContainsKey(n)
            ? n : throw new InvalidDataException("A cast identity refers to an unknown chapter.");
        static string Words(string value) => Regex.Replace(value, @"(?<=[a-z])(?=[A-Z])", " ");
    }

    internal void Validate()
    {
        static bool Invalid(string name) => !StudioSource.Short(name, 120) || name.Any(char.IsControl) ||
            StudioSource.Key(name).Length == 0;
        if (EditorialAliases.Length > 64 || EditorialAliases.Any(Invalid) || CardChapter is < 1 or > 5000 ||
            Mentions.Length > 256 || Mentions.Any(m => m == null || Invalid(m.Text) || m.Chapters.Length is 0 or > 5000 ||
                m.Chapters.Any(n => n is < 1 or > 5000)) ||
            Disclosures.Length > 128 || Disclosures.Any(d => d == null || Invalid(d.Observer) ||
                d.Recipient != null && Invalid(d.Recipient) || d.Chapter is < 1 or > 5000))
            throw new InvalidDataException("Check the names and chapter ranges in the private identity register.");
    }
}
