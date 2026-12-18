using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

// Keep editorial notes, names, aliases and character identifiers out of playback
// requests. The same role gets the same key across saves and viewpoint changes.
internal sealed partial class ReadingCast
{
    private static readonly JsonSerializerOptions PerformanceJson = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly IReadOnlyDictionary<string,string>? pronunciations;
    private static readonly ConditionalWeakTable<BookEdition, ReadingCast> Casts = new();
    private static readonly Lazy<Dictionary<string, string>> Languages = new(LanguageNames);
    private readonly string bookId;
    private readonly string language;
    private readonly IReadOnlyDictionary<string, StoryCharacter> characters;
    public string Narrator { get; }

    private ReadingCast(BookEdition book)
    {
        bookId = book.Id;
        pronunciations = book.Pronunciations;
        var source = book.NarrativeStyle?.Voice?.Language.Trim();
        language = string.IsNullOrEmpty(source) ? "en" : Languages.Value.GetValueOrDefault(source) ??
            source.ToLowerInvariant() switch
            {
                "british english" or "english (uk)" => "en-GB",
                "american english" or "english (us)" => "en-US",
                _ => Languages.Value.GetValueOrDefault(source.Split([' ', ',', '('], 2)[0]) ?? "en"
            };
        Narrator = JsonSerializer.Serialize(new { locale = language });
        characters = book.Characters.ToDictionary(c => c.Id, StringComparer.Ordinal);
    }

    private static Dictionary<string, string> LanguageNames()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures | CultureTypes.SpecificCultures))
        {
            if (culture.Name.Length == 0 || !new ReadingVoice { Locale = culture.Name }.IsValid) continue;
            result[culture.Name] = culture.Name;
            result.TryAdd(culture.EnglishName, culture.Name);
            result.TryAdd(culture.NativeName, culture.Name);
        }
        return result;
    }

    public static ReadingCast For(BookEdition book) => Casts.GetValue(book, b => new(b));

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Words();

    public IReadOnlyDictionary<string,string>? ForText(string text) => ForText(text,pronunciations);

    internal static IReadOnlyDictionary<string,string>? ForText(string text, IReadOnlyDictionary<string,string>? entries)
    {
        if (entries is not { Count: > 0 }) return null;
        Dictionary<string,string>? matches = null;
        foreach (var hit in Words().EnumerateMatches(text))
        {
            if (hit.Length > 48) continue;
            var word = text.Substring(hit.Index, hit.Length);
            if (entries.TryGetValue(word, out var value)) (matches ??= [])[word] = value;
        }
        return matches;
    }

    public string Dialogue(string id,string? delivery,int chapter = 1,int? take = null)
    {
        var role = characters.GetValueOrDefault(id);
        var voice = role?.ReadingVoice ?? ReadingVoice.Infer(role?.PublicDescription ?? "");
        var castKey = voice.Casting is int number ? FormattableString.Invariant($"cast:{number}") : id;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{bookId}\0{castKey}"));
        return JsonSerializer.Serialize(new
        {
            key = Convert.ToHexStringLower(hash.AsSpan(0, 12)),
            locale = voice.Locale is { } accent &&
                accent.Split('-')[0].Equals(language.Split('-')[0], StringComparison.OrdinalIgnoreCase)
                    ? accent : language,
            range = voice.Range, age = voice.Age, delivery = delivery ?? voice.Delivery,
            register = voice.RegisterAt(chapter), take
        }, PerformanceJson);
    }
}
